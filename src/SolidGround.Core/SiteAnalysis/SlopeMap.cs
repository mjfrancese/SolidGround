using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using SolidGround.Core.Terrain;
using SolidGround.Core.Units;
using Shape = NetTopologySuite.Geometries.Geometry;

namespace SolidGround.Core.SiteAnalysis;

public sealed record Downhill(Coordinate Point, double Angle);
public sealed record SlopeMap(Shape[] Bands, IReadOnlyList<Downhill> Arrows, double PitchX, double PitchY)
{
    public static (double Grade, double Angle)? Gradient(ElevationGrid grid, int row, int col)
    {
        if (row < 1 || col < 1 || row >= grid.RowCount - 1 || col >= grid.ColumnCount - 1) return null;
        var horizontal = grid.HorizontalReference.Unit.LinearUnit!.Value;
        return Gradient(grid.CellSizeX, grid.CellSizeY, grid.RowOrder, (y, x) =>
            grid.GetElevation(row + y, col + x) is double z
                ? LengthConverter.Convert(z, grid.VerticalReference.Unit, horizontal) : null);
    }

    internal static (double Grade, double Angle)? Gradient(double dx, double dy, GridRowOrder order,
        Func<int, int, double?> sample)
    {
        double east = 0, north = 0;
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            if (sample(y, x) is not double h) return null;
            east += x * (y == 0 ? 2 : 1) * h;
            north += y * (x == 0 ? 2 : 1) * h;
        }
        east /= 8 * dx;
        north /= 8 * dy;
        if (order == GridRowOrder.NorthToSouth) north = -north;
        return (100 * Math.Sqrt(east * east + north * north), Math.Atan2(-north, -east));
    }

    public static SlopeMap Calculate(ElevationGrid grid, Shape lot, Coordinate origin, LengthUnit feet)
    {

        double factor = LengthConverter.Convert(1, grid.HorizontalReference.Unit.LinearUnit!.Value, feet);
        double dx = grid.CellSizeX * factor, dy = grid.CellSizeY * factor;
        var start = grid.GetCellCenter(0, 0);
        return Classify(lot, dx, dy, (start.X - origin.X) * factor - dx / 2, (start.Y - origin.Y) * factor,
            grid.RowOrder == GridRowOrder.NorthToSouth ? -dy : dy, grid.RowCount, grid.ColumnCount, (r,c) => Gradient(grid,r,c));
    }

    // Sample the edited top faces at cell centers. Outside the mesh stays unsupported.
    public static SlopeMap FromSurface(Shape lot, double dx, double dy,
        IEnumerable<(CoordinateZ A, CoordinateZ B, CoordinateZ C)> triangles)
    {
        var box = lot.EnvelopeInternal;
        int rows = (int)Math.Ceiling(box.Height / dy), cols = (int)Math.Ceiling(box.Width / dx);
        double x0 = box.MinX + dx / 2, y0 = box.MinY + dy / 2;
        var field = new (double Grade, double Angle)?[rows, cols];
        SampleFaces(triangles, x0, y0, dx, dy, rows, cols, (r, k, _, east, north) =>
            field[r,k] = (100 * Math.Sqrt(east * east + north * north), Math.Atan2(-north,-east)));
        return Classify(lot, dx, dy, box.MinX, y0, dy, rows, cols, (r,c) => field[r,c]);
    }

    internal static void SampleFaces(IEnumerable<(CoordinateZ A, CoordinateZ B, CoordinateZ C)> triangles,
        double x0, double y0, double dx, double dy, int rows, int cols, Action<int,int,double,double,double> accept)
    {
        foreach (var (a,b,c) in triangles)
        {
            double u = b.X - a.X, v = b.Y - a.Y, w = c.X - a.X, t = c.Y - a.Y;
            double det = u * t - v * w;
            if (det == 0) continue;
            double east = ((b.Z - a.Z) * t - (c.Z - a.Z) * v) / det;
            double north = ((c.Z - a.Z) * u - (b.Z - a.Z) * w) / det;
            var bounds = new Envelope(a,b);
            bounds.ExpandToInclude(c);
            int lastRow = Math.Min(rows - 1, (int)Math.Floor((bounds.MaxY - y0) / dy));
            int lastCol = Math.Min(cols - 1, (int)Math.Floor((bounds.MaxX - x0) / dx));
            for (int r = Math.Max(0, (int)Math.Ceiling((bounds.MinY - y0) / dy)); r <= lastRow; r++)
            for (int k = Math.Max(0, (int)Math.Ceiling((bounds.MinX - x0) / dx)); k <= lastCol; k++)
            {
                double x = x0 + k * dx - a.X, y = y0 + r * dy - a.Y;
                double i = (x * t - y * w) / det, j = (u * y - v * x) / det;
                if (i >= -1e-10 && j >= -1e-10 && i + j <= 1 + 1e-10)
                    accept(r, k, a.Z + x * east + y * north, east, north);
            }
        }
    }

    internal static SlopeMap Classify(Shape lot, double dx, double dy, double left, double y0, double step,
        int rows, int columns, Func<int,int,(double Grade, double Angle)?> sample)
    {
        var factory = lot.Factory;
        var arrows = new List<Downhill>();
        var runs = Enumerable.Range(0, 5).Select(_ => new List<Shape>()).ToArray();
        int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(rows, columns) / 7d));
        for (int row = 0; row < rows; row++)
        {
            double y = y0 + row * step;
            int first = 0, previous = -1;
            for (int col = 0; col <= columns; col++)
            {
                var gradient = col == columns ? null : sample(row, col);
                int band = gradient?.Grade switch { null => -1, < 5 => 0, < 10 => 1, < 20 => 2, < 35 => 3, _ => 4 };
                if (band > 0 && col % stride == stride / 2 && row % stride == stride / 2)
                {
                    var point = new Coordinate(left + (col + .5) * dx, y);
                    if (lot.Contains(factory.CreatePoint(point))) arrows.Add(new(point, gradient!.Value.Angle));
                }
                if (previous == band) continue;
                if (previous >= 0)
                {
                    double low = y0 + (row - .5) * step, high = y0 + (row + .5) * step;
                    runs[previous].Add(factory.ToGeometry(new Envelope(left + first * dx, left + col * dx, low, high)));
                }
                previous = band;
                first = col;
            }
        }
        var bands = runs.Select(rows => rows.Count == 0 ? factory.CreatePolygon() : UnaryUnionOp.Union(rows).Intersection(lot)).ToList();
        bands.Add(lot.Difference(UnaryUnionOp.Union(bands)));
        return new(bands.ToArray(), arrows, dx, dy);
    }
}
