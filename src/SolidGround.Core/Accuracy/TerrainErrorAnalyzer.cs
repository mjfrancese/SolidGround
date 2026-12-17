using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Union;
using NetTopologySuite.Triangulate;
using System.Collections.ObjectModel;
using SolidGround.Core.Clipping;
using SolidGround.Core.Geometry;
using SolidGround.Core.Terrain;
using SolidGround.Core.Units;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace SolidGround.Core.Accuracy;

public sealed record TerrainErrorReport(
    double MaximumAbsoluteResidual,
    double RootMeanSquareResidual,
    int ComparedCellCount,
    int UncoveredCellCount,
    IReadOnlyDictionary<TerrainCoverageGapReason, int> UncoveredByReason,
    LengthUnit Unit)
{
    /// <summary>Measured cells only, in grid order. Positive values put the surface above the source.</summary>
    public IReadOnlyList<CellResidual> Measurements { get; init; } = [];
    public CellResidual? WorstCell { get; init; }
    public double? AbsoluteP95 { get; init; }
    public double? MeanSignedResidual { get; init; }
}

public readonly record struct CellResidual(int Row, int Column, double SignedResidual);

public enum TerrainCoverageGapReason
{
    NoEligibleTriangle,
    OutsideRetainedDomain,
    CrossesDisconnectedSupport,
}

public static class TerrainErrorAnalyzer
{
    /// <summary>
    /// Measures an exact-sample retained surface against every valid cell of <paramref name="grid"/>. A
    /// triangle is eligible only when its complete area is covered by the union of valid cell footprints and
    /// all three vertices are in one connected valid-cell component. This deliberately rejects the convex
    /// hull that NTS's Delaunay builder otherwise supplies across concavities, NODATA holes, and islands.
    /// </summary>
    public static TerrainErrorReport Analyze(ElevationGrid grid, IEnumerable<TerrainSample> retainedSamples, LengthUnit reportUnit)
    {
        ArgumentNullException.ThrowIfNull(grid);
        GridCellStatus[,] statuses = new GridCellStatus[grid.RowCount, grid.ColumnCount];
        for (int row = 0; row < grid.RowCount; row++)
        {
            for (int column = 0; column < grid.ColumnCount; column++)
            {
                statuses[row, column] = grid.GetElevation(row, column) is null
                    ? GridCellStatus.SourceNoData
                    : GridCellStatus.Retained;
            }
        }

        return AnalyzeCore(grid, statuses, retainedSamples, reportUnit, requireExactElevation: true);
    }

    /// <summary>Measures only the valid cells retained by an explicit clip result, preserving its NODATA and region masks.</summary>
    public static TerrainErrorReport Analyze(GridClipResult clippedGrid, IEnumerable<TerrainSample> retainedSamples, LengthUnit reportUnit)
    {
        ArgumentNullException.ThrowIfNull(clippedGrid);
        return AnalyzeCore(clippedGrid.Grid, clippedGrid.GetCellStatuses(), retainedSamples, reportUnit, requireExactElevation: true);
    }

    /// <summary>
    /// Scores an independently supplied surface against a reference grid. Vertices may occur anywhere within
    /// a valid connected support footprint; the complete triangle must still be covered by that single
    /// component, so an arbitrary external mesh cannot bridge a hole, concavity, or disconnected island.
    /// </summary>
    public static TerrainErrorReport AnalyzeSurface(ElevationGrid referenceGrid, IEnumerable<TerrainSample> surfaceSamples, LengthUnit reportUnit)
    {
        ArgumentNullException.ThrowIfNull(referenceGrid);
        GridCellStatus[,] statuses = new GridCellStatus[referenceGrid.RowCount, referenceGrid.ColumnCount];
        for (int row = 0; row < referenceGrid.RowCount; row++)
        {
            for (int column = 0; column < referenceGrid.ColumnCount; column++)
            {
                statuses[row, column] = referenceGrid.GetElevation(row, column) is null ? GridCellStatus.SourceNoData : GridCellStatus.Retained;
            }
        }
        return AnalyzeCore(referenceGrid, statuses, surfaceSamples, reportUnit, requireExactElevation: false);
    }

    private static TerrainErrorReport AnalyzeCore(
        ElevationGrid grid,
        GridCellStatus[,] statuses,
        IEnumerable<TerrainSample> retainedSamples,
        LengthUnit reportUnit,
        bool requireExactElevation)
    {
        ArgumentNullException.ThrowIfNull(retainedSamples);
        _ = LengthConverter.MetersPerUnit(reportUnit);
        TerrainSample[] retained = retainedSamples.ToArray();
        if (retained.Any(sample => sample is null))
        {
            throw new ArgumentException("Retained samples cannot contain null values.", nameof(retainedSamples));
        }

        Dictionary<CoordinateKey, Cell> cellsByCoordinate = BuildCells(grid, statuses, out SupportDomain support);
        if (support.ComponentDomains.Count == 0)
        {
            return new TerrainErrorReport(0d, 0d, 0, 0, Freeze(EmptyGaps()), reportUnit);
        }

        List<Coordinate> sites = new(retained.Length);
        HashSet<CoordinateKey> seen = [];
        Dictionary<CoordinateKey, double> elevationsByCoordinate = [];
        foreach (TerrainSample sample in retained)
        {
            Coordinate normalized = requireExactElevation
                ? new Coordinate(sample.Position.X, sample.Position.Y)
                : NormalizeExternalVertex(new Coordinate(sample.Position.X, sample.Position.Y), support, grid);
            CoordinateKey key = new(normalized.X, normalized.Y);
            if (!seen.Add(key))
            {
                throw new ArgumentException("Retained samples must have unique horizontal coordinates.", nameof(retainedSamples));
            }

            bool validExactSample = cellsByCoordinate.TryGetValue(key, out Cell? cell) && cell.Status == GridCellStatus.Retained;
            if ((requireExactElevation && (!validExactSample || BitConverter.DoubleToInt64Bits(cell!.Elevation) != BitConverter.DoubleToInt64Bits(sample.Position.Elevation)))
                || (!requireExactElevation && !support.ComponentDomains.Values.Any(domain => domain.Covers(support.Factory.CreatePoint(normalized)))))
            {
                throw new ArgumentException(
                    requireExactElevation
                        ? "Every retained sample must be an exact, valid sample from the full-resolution clipped grid."
                        : "Every surface sample must lie within a valid reference-grid support footprint.", nameof(retainedSamples));
            }

            sites.Add(normalized);
            elevationsByCoordinate.Add(key, sample.Position.Elevation);
        }

        if (sites.Count < 3)
        {
            return AllValidCellsUncovered(grid, statuses, reportUnit, TerrainCoverageGapReason.NoEligibleTriangle);
        }

        List<Triangle> triangles = BuildTriangles(sites, elevationsByCoordinate, cellsByCoordinate, support, requireExactElevation);
        STRtree<Triangle> triangleIndex = new();
        foreach (Triangle triangle in triangles)
        {
            triangleIndex.Insert(triangle.Geometry.EnvelopeInternal, triangle);
        }
        triangleIndex.Build();

        List<CellResidual> measurements = [];
        CellResidual? worst = null;
        double sum = 0d;
        int uncovered = 0;
        double maxResidual = 0d;
        double sumSquares = 0d;
        Dictionary<TerrainCoverageGapReason, int> gaps = EmptyGaps();
        for (int row = 0; row < grid.RowCount; row++)
        {
            for (int column = 0; column < grid.ColumnCount; column++)
            {
                if (statuses[row, column] != GridCellStatus.Retained)
                {
                    continue;
                }

                Coordinate2D center = grid.GetCellCenter(row, column);
                Point point = support.Factory.CreatePoint(new Coordinate(center.X, center.Y));
                List<Triangle> candidates = triangleIndex.Query(point.EnvelopeInternal).OrderBy(t => t.Id).ToList();
                Triangle? triangle = candidates.FirstOrDefault(candidate => candidate.Eligible && candidate.Geometry.Covers(point));
                if (triangle is null)
                {
                    uncovered++;
                    TerrainCoverageGapReason reason = ClassifyGap(candidates, point);
                    gaps[reason]++;
                    continue;
                }

                double actual = grid.GetElevation(row, column)!.Value;
                double interpolated = BarycentricElevation(triangle, center.X, center.Y);
                double signed = LengthConverter.Convert(interpolated - actual, grid.VerticalReference.Unit, reportUnit);
                CellResidual cell = new(row, column, signed);
                measurements.Add(cell);
                sum += signed;
                double residual = Math.Abs(signed);
                if (worst is null || residual > maxResidual) worst = cell;
                maxResidual = Math.Max(maxResidual, residual);
                sumSquares += residual * residual;
            }
        }

        int compared = measurements.Count;
        double[] absolute = [.. measurements.Select(m => Math.Abs(m.SignedResidual)).Order()];
        return new TerrainErrorReport(
            maxResidual,
            compared == 0 ? 0d : Math.Sqrt(sumSquares / compared),
            compared,
            uncovered,
            Freeze(gaps),
            reportUnit)
        {
            Measurements = measurements.AsReadOnly(),
            WorstCell = worst,
            AbsoluteP95 = compared == 0 ? null : absolute[(int)Math.Ceiling(0.95d * compared) - 1],
            MeanSignedResidual = compared == 0 ? null : sum / compared,
        };
    }

    private static Dictionary<CoordinateKey, Cell> BuildCells(ElevationGrid grid, GridCellStatus[,] statuses, out SupportDomain support)
    {
        Dictionary<int, List<Polygon>> footprintsByComponent = [];
        Dictionary<CoordinateKey, Cell> cells = [];
        int component = 0;
        int[,] components = new int[grid.RowCount, grid.ColumnCount];
        for (int row = 0; row < grid.RowCount; row++)
        {
            for (int column = 0; column < grid.ColumnCount; column++)
            {
                if (statuses[row, column] == GridCellStatus.Retained && components[row, column] == 0)
                {
                    FloodComponent(statuses, components, row, column, ++component);
                }
            }
        }

        GeometryFactory factory = new();
        for (int row = 0; row < grid.RowCount; row++)
        {
            for (int column = 0; column < grid.ColumnCount; column++)
            {
                Coordinate2D center = grid.GetCellCenter(row, column);
                double elevation = grid.GetElevation(row, column) ?? 0d;
                if (statuses[row, column] == GridCellStatus.Retained)
                {
                    // Union a contiguous strip once rather than overlaying every shared cell edge.
                    if (column == 0 || statuses[row, column - 1] != GridCellStatus.Retained)
                    {
                        int last = column;
                        while (last + 1 < grid.ColumnCount && statuses[row, last + 1] == GridCellStatus.Retained) last++;
                        Coordinate2D end = grid.GetCellCenter(row, last);
                        if (!footprintsByComponent.TryGetValue(components[row, column], out List<Polygon>? componentFootprints))
                        {
                            componentFootprints = [];
                            footprintsByComponent.Add(components[row, column], componentFootprints);
                        }
                        componentFootprints.Add(CellFootprint(factory, center, end, grid.CellSizeX, grid.CellSizeY));
                    }
                }
                Cell cell = new(statuses[row, column], elevation, components[row, column]);
                cells.Add(new CoordinateKey(center.X, center.Y), cell);
            }
        }
        Dictionary<int, NtsGeometry> componentDomains = footprintsByComponent.ToDictionary(
            pair => pair.Key,
            pair => (NtsGeometry)UnaryUnionOp.Union(pair.Value));
        support = new SupportDomain(factory, componentDomains);
        return cells;
    }

    private static void FloodComponent(GridCellStatus[,] statuses, int[,] components, int startRow, int startColumn, int component)
    {
        Queue<(int Row, int Column)> pending = new();
        pending.Enqueue((startRow, startColumn));
        components[startRow, startColumn] = component;
        while (pending.Count > 0)
        {
            (int row, int column) = pending.Dequeue();
            for (int rowDelta = -1; rowDelta <= 1; rowDelta++)
            {
                for (int columnDelta = -1; columnDelta <= 1; columnDelta++)
                {
                    int nextRow = row + rowDelta;
                    int nextColumn = column + columnDelta;
                    if ((rowDelta == 0 && columnDelta == 0) || nextRow < 0 || nextColumn < 0
                        || nextRow >= statuses.GetLength(0) || nextColumn >= statuses.GetLength(1)
                        || components[nextRow, nextColumn] != 0 || statuses[nextRow, nextColumn] != GridCellStatus.Retained)
                    {
                        continue;
                    }
                    components[nextRow, nextColumn] = component;
                    pending.Enqueue((nextRow, nextColumn));
                }
            }
        }
    }

    private static Polygon CellFootprint(GeometryFactory factory, Coordinate2D center, Coordinate2D end, double sizeX, double sizeY)
    {
        double halfX = sizeX / 2d;
        double halfY = sizeY / 2d;
        return factory.CreatePolygon([
            new Coordinate(center.X - halfX, center.Y - halfY), new Coordinate(end.X + halfX, center.Y - halfY),
            new Coordinate(end.X + halfX, center.Y + halfY), new Coordinate(center.X - halfX, center.Y + halfY),
            new Coordinate(center.X - halfX, center.Y - halfY),
        ]);
    }

    private static List<Triangle> BuildTriangles(
        IReadOnlyList<Coordinate> sites,
        IReadOnlyDictionary<CoordinateKey, double> elevations,
        IReadOnlyDictionary<CoordinateKey, Cell> cells,
        SupportDomain support,
        bool requireExactElevation)
    {
        DelaunayTriangulationBuilder builder = new();
        builder.SetSites(support.Factory.CreateMultiPointFromCoords([.. sites]));
        NtsGeometry trianglesGeometry = builder.GetTriangles(support.Factory);
        var prepared = support.ComponentDomains.ToDictionary(pair => pair.Key, pair => PreparedGeometryFactory.Prepare(pair.Value));
        List<Triangle> triangles = [];
        for (int index = 0; index < trianglesGeometry.NumGeometries; index++)
        {
            Polygon polygon = (Polygon)trianglesGeometry.GetGeometryN(index);
            Coordinate[] coordinates = polygon.Coordinates;
            if (coordinates.Length != 4)
            {
                continue;
            }
            Coordinate a = coordinates[0];
            Coordinate b = coordinates[1];
            Coordinate c = coordinates[2];
            int? firstComponent = ResolveComponent(a, cells, support, requireExactElevation);
            int? secondComponent = ResolveComponent(b, cells, support, requireExactElevation);
            int? thirdComponent = ResolveComponent(c, cells, support, requireExactElevation);
            bool sameComponent = firstComponent is int component && secondComponent == component && thirdComponent == component;
            bool eligible = sameComponent && prepared[firstComponent!.Value].Covers(polygon);
            double Elevation(Coordinate coordinate) => elevations[new CoordinateKey(coordinate.X, coordinate.Y)];
            triangles.Add(new Triangle(
                index,
                polygon,
                new Vertex(a.X, a.Y, Elevation(a)),
                new Vertex(b.X, b.Y, Elevation(b)),
                new Vertex(c.X, c.Y, Elevation(c)),
                eligible,
                sameComponent));
        }
        return triangles;
    }

    private static Coordinate NormalizeExternalVertex(Coordinate input, SupportDomain support, ElevationGrid grid)
    {
        Point point = support.Factory.CreatePoint(input);
        if (support.ComponentDomains.Values.Any(domain => domain.Covers(point))) return input;
        double epsilon = Math.Max(grid.CellSizeX, grid.CellSizeY) * 1e-9d;
        List<(int Component, Coordinate Snapped)> candidates = [];
        foreach ((int component, NtsGeometry domain) in support.ComponentDomains)
        {
            Envelope envelope = domain.EnvelopeInternal;
            bool onOuterEdge = Math.Abs(input.X - envelope.MinX) <= epsilon || Math.Abs(input.X - envelope.MaxX) <= epsilon
                || Math.Abs(input.Y - envelope.MinY) <= epsilon || Math.Abs(input.Y - envelope.MaxY) <= epsilon;
            if (!onOuterEdge) continue;
            Coordinate snapped = new(
                Math.Abs(input.X - envelope.MinX) <= epsilon ? envelope.MinX : Math.Abs(input.X - envelope.MaxX) <= epsilon ? envelope.MaxX : input.X,
                Math.Abs(input.Y - envelope.MinY) <= epsilon ? envelope.MinY : Math.Abs(input.Y - envelope.MaxY) <= epsilon ? envelope.MaxY : input.Y);
            if (domain.Covers(domain.Factory.CreatePoint(snapped))) candidates.Add((component, snapped));
        }
        return candidates.Count == 1 ? candidates[0].Snapped : input;
    }

    private static int? ResolveComponent(Coordinate coordinate, IReadOnlyDictionary<CoordinateKey, Cell> cells, SupportDomain support, bool requireExactElevation)
    {
        if (requireExactElevation && cells.TryGetValue(new CoordinateKey(coordinate.X, coordinate.Y), out Cell? exact))
        {
            return exact.Component;
        }
        Point point = support.Factory.CreatePoint(coordinate);
        int[] components = [.. support.ComponentDomains.Where(pair => pair.Value.Covers(point)).Select(pair => pair.Key).OrderBy(component => component)];
        return components.Length == 1 ? components[0] : null;
    }

    private static double BarycentricElevation(Triangle triangle, double x, double y)
    {
        double denominator = ((triangle.B.Y - triangle.C.Y) * (triangle.A.X - triangle.C.X))
            + ((triangle.C.X - triangle.B.X) * (triangle.A.Y - triangle.C.Y));
        if (denominator == 0d)
        {
            throw new InvalidOperationException("Delaunay triangulation returned a degenerate triangle.");
        }
        double aWeight = (((triangle.B.Y - triangle.C.Y) * (x - triangle.C.X)) + ((triangle.C.X - triangle.B.X) * (y - triangle.C.Y))) / denominator;
        double bWeight = (((triangle.C.Y - triangle.A.Y) * (x - triangle.C.X)) + ((triangle.A.X - triangle.C.X) * (y - triangle.C.Y))) / denominator;
        double cWeight = 1d - aWeight - bWeight;
        return (aWeight * triangle.A.Elevation) + (bWeight * triangle.B.Elevation) + (cWeight * triangle.C.Elevation);
    }

    private static TerrainCoverageGapReason ClassifyGap(IEnumerable<Triangle> candidates, Point point)
    {
        List<Triangle> containing = candidates.Where(candidate => candidate.Geometry.Covers(point)).ToList();
        if (containing.Any(candidate => !candidate.SameComponent))
        {
            return TerrainCoverageGapReason.CrossesDisconnectedSupport;
        }
        return containing.Count > 0 ? TerrainCoverageGapReason.OutsideRetainedDomain : TerrainCoverageGapReason.NoEligibleTriangle;
    }

    private static TerrainErrorReport AllValidCellsUncovered(ElevationGrid grid, GridCellStatus[,] statuses, LengthUnit reportUnit, TerrainCoverageGapReason reason)
    {
        int valid = 0;
        for (int row = 0; row < grid.RowCount; row++)
        {
            for (int column = 0; column < grid.ColumnCount; column++)
            {
                valid += statuses[row, column] == GridCellStatus.Retained ? 1 : 0;
            }
        }
        Dictionary<TerrainCoverageGapReason, int> gaps = EmptyGaps();
        gaps[reason] = valid;
        return new TerrainErrorReport(0d, 0d, 0, valid, Freeze(gaps), reportUnit);
    }

    private static Dictionary<TerrainCoverageGapReason, int> EmptyGaps() => Enum.GetValues<TerrainCoverageGapReason>().ToDictionary(reason => reason, _ => 0);
    private static ReadOnlyDictionary<TerrainCoverageGapReason, int> Freeze(Dictionary<TerrainCoverageGapReason, int> gaps) =>
        new ReadOnlyDictionary<TerrainCoverageGapReason, int>(new Dictionary<TerrainCoverageGapReason, int>(gaps));

    private readonly record struct CoordinateKey(long X, long Y)
    {
        public CoordinateKey(double x, double y) : this(BitConverter.DoubleToInt64Bits(x), BitConverter.DoubleToInt64Bits(y)) { }
    }

    private sealed record SupportDomain(GeometryFactory Factory, IReadOnlyDictionary<int, NtsGeometry> ComponentDomains);
    private sealed record Cell(GridCellStatus Status, double Elevation, int Component);
    private sealed record Vertex(double X, double Y, double Elevation);
    private sealed record Triangle(int Id, Polygon Geometry, Vertex A, Vertex B, Vertex C, bool Eligible, bool SameComponent);
}
