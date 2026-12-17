using NetTopologySuite.Geometries;
using SolidGround.Core.Terrain;
using SolidGround.Core.Units;
using Shape = NetTopologySuite.Geometries.Geometry;

namespace SolidGround.Core.SiteAnalysis;

/// <summary>Immutable source and first mesh, plus the last evaluated heights and gradients.
/// Source heights use the horizontal grid unit. Mesh coordinates use the drawing unit.</summary>
public sealed record SlopeGrid(double X, double Y, double CellX, double CellY, double Factor,
    int Rows, int Columns, GridRowOrder Order, double?[] Source, double?[] Baseline,
    double?[] Heights, SlopeSample?[] Samples)
{
    public static SlopeGrid Create(ElevationGrid grid, Coordinate origin, LengthUnit unit,
        IEnumerable<(CoordinateZ A, CoordinateZ B, CoordinateZ C)> faces)
    {
        var horizontal = grid.HorizontalReference.Unit.LinearUnit!.Value;
        double factor = LengthConverter.Convert(1, horizontal, unit);
        var start = grid.GetCellCenter(0, 0);
        int count = checked(grid.RowCount * grid.ColumnCount);
        var source = new double?[count];
        for (int i = 0; i < count; i++)
            if (grid.GetElevation(i / grid.ColumnCount, i % grid.ColumnCount) is double z)
                source[i] = LengthConverter.Convert(z, grid.VerticalReference.Unit, horizontal);
        var state = new SlopeGrid((start.X - origin.X) * factor, (start.Y - origin.Y) * factor,
            grid.CellSizeX, grid.CellSizeY, factor, grid.RowCount, grid.ColumnCount, grid.RowOrder,
            source, [], source, new SlopeSample?[count]);
        return state with { Baseline = state.Sample(faces), Samples = state.Calculate(source, null) };
    }

    private double?[] Sample(IEnumerable<(CoordinateZ A, CoordinateZ B, CoordinateZ C)> faces)
    {
        var mesh = new double?[Source.Length];
        bool northFirst = Order == GridRowOrder.NorthToSouth;
        double dy = CellY * Factor;
        SlopeMap.SampleFaces(faces, X, northFirst ? Y - (Rows - 1) * dy : Y,
            CellX * Factor, dy, Rows, Columns,
            (r, c, z, _, _) => mesh[(northFirst ? Rows - 1 - r : r) * Columns + c] = z);
        return mesh;
    }

    public SlopeGrid Update(IEnumerable<(CoordinateZ A, CoordinateZ B, CoordinateZ C)> faces, bool full = false)
    {
        var mesh = Sample(faces);
        var next = (double?[])Source.Clone();
        var dirty = new bool[next.Length];
        for (int i = 0; i < next.Length; i++)
        {
            // A source-only neighbor outside the original footprint still contributes to edge slopes.
            if (Baseline[i] is not double start) continue;
            if (mesh[i] is not double end) next[i] = null;
            else if (Math.Abs(end - start) > 1e-9) next[i] += (end - start) / Factor;
            if (next[i] == Heights[i]) continue;
            int row = i / Columns, col = i % Columns;
            for (int r = Math.Max(1, row - 1); r <= Math.Min(Rows - 2, row + 1); r++)
            for (int c = Math.Max(1, col - 1); c <= Math.Min(Columns - 2, col + 1); c++)
                dirty[r * Columns + c] = true;
        }
        return this with { Heights = next, Samples = Calculate(next, full ? null : dirty) };
    }

    private SlopeSample?[] Calculate(double?[] heights, bool[]? dirty)
    {
        var samples = (SlopeSample?[])Samples.Clone();
        for (int r = 1; r < Rows - 1; r++)
        for (int c = 1; c < Columns - 1; c++)
        {
            int i = r * Columns + c;
            if (dirty != null && !dirty[i]) continue;
            var g = SlopeMap.Gradient(CellX, CellY, Order, (y, x) => heights[i + y * Columns + x]);
            samples[i] = g is { } value ? new(value.Grade, value.Angle) : null;
        }
        return samples;
    }

    public SlopeMap Map(Shape lot)
    {
        double dx = CellX * Factor, dy = CellY * Factor;
        return SlopeMap.Classify(lot, dx, dy, X - dx / 2, Y,
            Order == GridRowOrder.NorthToSouth ? -dy : dy, Rows, Columns,
            (r, c) => Samples[r * Columns + c] is { } g ? (g.Grade, g.Angle) : null);
    }
}

public readonly record struct SlopeSample(double Grade, double Angle);
