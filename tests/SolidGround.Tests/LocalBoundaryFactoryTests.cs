using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using SolidGround.Core.Aois;
using SolidGround.Core.Clipping;
using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace SolidGround.Tests;

/// <summary>
/// Direct tests for <see cref="LocalBoundaryFactory"/>: projecting a <see cref="PolygonalRegion"/> or an
/// <see cref="ElevationGrid"/>'s corner envelope into a <see cref="LocalBoundary"/>, and the tolerance-aware
/// <see cref="LocalBoundaryFactory.ContainsWithTolerance"/> query.
/// </summary>
public sealed class LocalBoundaryFactoryTests
{
    [Fact]
    public void DiagonalCutDropsOnlyTheUnsampledSliverAndPreservesASeparateSampledIsland()
    {
        double?[,] values = BuildGrid(new Coordinate2D(0, 0), 1, 5, 8).ToArray();
        values[3, 1] = values[2, 2] = null;
        ElevationGrid grid = new(ProjectedReference(), VerticalReference(), new Coordinate2D(0, 0), 1, 1,
            GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, values);
        var legal = RegionFromWkt("MULTIPOLYGON (((0 0,5 0,5 5,4.7 5,0 0.3,0 0)),((6 0,7 0,7 1,6 1,6 0)))");
        var clip = GridClipper.Clip(grid, ClipRegion.FromRegion(legal, LinearDistance.Zero));
        var result = LocalBoundaryFactory.FromTerrain(grid, clip, IdentityFrame());
        Assert.Equal(2, result.Polygons.Count);
        Assert.False(result.ContainsWithTolerance(new LocalCoordinate2D(1.9, 2.1), 0));
        Assert.True(result.ContainsWithTolerance(new LocalCoordinate2D(6.5, 0.5), 0));
        Assert.True(result.ContainsWithTolerance(new LocalCoordinate2D(2.5, 1.5), 0));
    }

    [Theory]
    [InlineData(GridRowOrder.NorthToSouth, 3.5)]
    [InlineData(GridRowOrder.SouthToNorth, 1.5)]
    public void TerrainOmitsMissingCellsIncludingAnEdgeWithoutChangingLegalRings(GridRowOrder order, double y)
    {
        double?[,] values = BuildGrid(new Coordinate2D(0, 0), 1, 5, 6).ToArray();
        values[1, 2] = values[1, 3] = values[2, 2] = values[1, 0] = null;
        ElevationGrid grid = new(ProjectedReference(), VerticalReference(), new Coordinate2D(0, 0), 1, 1,
            GridAnchorConvention.LowerLeftCorner, order, values);
        PolygonalRegion legal = RegionFromWkt("POLYGON ((0 0, 5.2 0, 5.2 5, 0 5, 0 0))");
        GridClipResult clip = GridClipper.Clip(grid, ClipRegion.FromRegion(legal, new LinearDistance(0, LengthUnit.Meter)),
            new GridClipOptions { CropToRegionEnvelope = false });
        foreach (GridClipResult? mask in new GridClipResult?[] { null, clip })
        {
            LocalBoundary terrain = LocalBoundaryFactory.FromTerrain(grid, mask, IdentityFrame());
            Assert.Single(Assert.Single(terrain.Polygons).Holes);
            Assert.False(terrain.ContainsWithTolerance(new LocalCoordinate2D(0.5, y), 0));
            Assert.False(terrain.ContainsWithTolerance(new LocalCoordinate2D(3.5, y), 0));
            Assert.True(terrain.ContainsWithTolerance(new LocalCoordinate2D(3.5, 2.5), 0));
            Assert.True(terrain.ContainsWithTolerance(new LocalCoordinate2D(5.1, y), 0));
            Assert.Equal(mask is null, terrain.ContainsWithTolerance(new LocalCoordinate2D(5.3, y), 0));
        }
        Assert.Equal(0, legal.HoleCount);
        Assert.Equal(26, legal.Area);
    }

    [Fact]
    public void FromPolygonalRegionProducesOneLocalBoundaryPolygonPerSourcePolygon()
    {
        PolygonalRegion region = RegionFromWkt(
            "MULTIPOLYGON (((0 0, 4 0, 4 4, 0 4, 0 0)), ((100 100, 104 100, 104 104, 100 104, 100 100)))");

        LocalBoundary boundary = LocalBoundaryFactory.FromPolygonalRegion(region, IdentityFrame());

        Assert.Equal(2, boundary.Polygons.Count);
        Assert.All(boundary.Polygons, p => Assert.Empty(p.Holes));
    }

    [Fact]
    public void FromPolygonalRegionAppliesTheLocalFrameToEveryVertex()
    {
        PolygonalRegion region = RegionFromWkt("POLYGON ((10 20, 14 20, 14 24, 10 24, 10 20))");
        LocalCoordinateFrame frame = new(new Coordinate3D(10d, 20d, 0d), ProjectedReference(), VerticalReference(), LengthUnit.Meter);

        LocalBoundary boundary = LocalBoundaryFactory.FromPolygonalRegion(region, frame);

        LocalBoundaryPolygon polygon = Assert.Single(boundary.Polygons);
        // The WKT's own ring repeats (10, 20) as its trailing closing coordinate; FromPolygonalRegion strips
        // it, so exactly 4 vertices (not 5) survive, each shifted by the frame's origin.
        Assert.Equal(4, polygon.Shell.Vertices.Count);
        Assert.Equal(
            [new LocalCoordinate2D(0, 0), new LocalCoordinate2D(4, 0), new LocalCoordinate2D(4, 4), new LocalCoordinate2D(0, 4)],
            polygon.Shell.Vertices);
    }

    [Fact]
    public void FromPolygonalRegionThrowsOnHorizontalReferenceMismatch()
    {
        PolygonalRegion region = RegionFromWkt("POLYGON ((0 0, 1 0, 1 1, 0 1, 0 0))", ProjectedReference("EPSG:26915"));
        LocalCoordinateFrame frame = new(new Coordinate3D(0d, 0d, 0d), ProjectedReference("EPSG:26916"), VerticalReference(), LengthUnit.Meter);

        Assert.Throws<ArgumentException>(() => LocalBoundaryFactory.FromPolygonalRegion(region, frame));
    }

    [Fact]
    public void FromGridEnvelopeProducesAClosedFourCornerRectangle()
    {
        ElevationGrid grid = BuildGrid(new Coordinate2D(0d, 0d), cellSize: 2d, rowCount: 3, columnCount: 5);
        LocalCoordinateFrame frame = new(new Coordinate3D(0d, 0d, 0d), ProjectedReference(), VerticalReference(), LengthUnit.Meter);

        LocalBoundary boundary = LocalBoundaryFactory.FromGridEnvelope(grid, frame);

        LocalBoundaryPolygon polygon = Assert.Single(boundary.Polygons);
        Assert.Empty(polygon.Holes);
        // Exactly one vertex per corner -- no repeated closing vertex -- and the ring is nonetheless a
        // well-formed closed loop once LocalBoundaryValidator interprets it cyclically.
        Assert.Equal(4, polygon.Shell.Vertices.Count);
        Assert.Equal(
            [new LocalCoordinate2D(0, 0), new LocalCoordinate2D(10, 0), new LocalCoordinate2D(10, 6), new LocalCoordinate2D(0, 6)],
            polygon.Shell.Vertices);
        // Three valid interior samples so the retained count also satisfies MinimumRetainedSampleCount.
        LocalTerrainSample[] samples =
        [
            new(new LocalCoordinate(2, 2, 0)),
            new(new LocalCoordinate(5, 3, 0)),
            new(new LocalCoordinate(8, 4, 0)),
        ];
        Assert.True(LocalBoundaryValidator.Validate(boundary, samples, pointBudget: 3).IsValid);
    }

    [Fact]
    public void ContainsWithToleranceAcceptsAPointOnTheBoundary()
    {
        LocalBoundary boundary = SquareBoundary();

        bool contained = boundary.ContainsWithTolerance(new LocalCoordinate2D(0d, 5d), tolerance: 0.001);

        Assert.True(contained);
    }

    [Fact]
    public void ContainsWithToleranceRejectsAPointOutsideByMoreThanTolerance()
    {
        LocalBoundary boundary = SquareBoundary();

        bool contained = boundary.ContainsWithTolerance(new LocalCoordinate2D(-1d, 5d), tolerance: 0.5);

        Assert.False(contained);
    }

    [Fact]
    public void ContainsWithToleranceExcludesPointsInsideAHole()
    {
        LocalBoundaryRing shell = Ring((0, 0), (10, 0), (10, 10), (0, 10));
        LocalBoundaryRing hole = Ring((4, 4), (6, 4), (6, 6), (4, 6));
        LocalBoundary boundary = new([new LocalBoundaryPolygon(shell, [hole])]);

        // The hole's own center: well inside it, far (2 units) from the hole's own edge -- outside any
        // reasonable containment tolerance.
        bool contained = boundary.ContainsWithTolerance(new LocalCoordinate2D(5d, 5d), tolerance: 0.01);

        Assert.False(contained);
    }

    private static LocalBoundary SquareBoundary()
    {
        LocalBoundaryRing shell = Ring((0, 0), (10, 0), (10, 10), (0, 10));
        return new LocalBoundary([new LocalBoundaryPolygon(shell, [])]);
    }

    private static LocalBoundaryRing Ring(params (double X, double Y)[] vertices) =>
        new([.. vertices.Select(v => new LocalCoordinate2D(v.X, v.Y))]);

    private static ElevationGrid BuildGrid(Coordinate2D anchor, double cellSize, int rowCount, int columnCount)
    {
        double?[,] values = new double?[rowCount, columnCount];
        for (int row = 0; row < rowCount; row++)
        {
            for (int column = 0; column < columnCount; column++)
            {
                values[row, column] = 1d;
            }
        }

        return new ElevationGrid(
            ProjectedReference(), VerticalReference(), anchor, cellSize, cellSize,
            GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, values);
    }

    private static LocalCoordinateFrame IdentityFrame() =>
        new(new Coordinate3D(0d, 0d, 0d), ProjectedReference(), VerticalReference(), LengthUnit.Meter);

    private static PolygonalRegion RegionFromWkt(string wkt, HorizontalReference? reference = null)
    {
        NtsGeometry geometry = ReadWkt(wkt);
        return PolygonalRegion.FromGeometry(geometry, reference ?? ProjectedReference());
    }

    private static NtsGeometry ReadWkt(string wkt)
    {
        NtsGeometryServices services = new(new PrecisionModel(PrecisionModels.Floating), 0);
        WKTReader reader = new(services);
        return reader.Read(wkt);
    }

    private static HorizontalReference ProjectedReference(string crs = "EPSG:26915") => new(
        crs, "NAD83(2011)", HorizontalReferenceKind.Projected, HorizontalUnit.Linear(LengthUnit.Meter), HorizontalAxisOrder.EastingNorthing);

    private static VerticalReference VerticalReference() => new("NAVD88", LengthUnit.Meter, "Geoid12B");
}
