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
        double east = 0, north = 0;
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            if (grid.GetElevation(row + y, col + x) is not double z) return null;
            double h = LengthConverter.Convert(z, grid.VerticalReference.Unit, horizontal);
            east += x * (y == 0 ? 2 : 1) * h;
            north += y * (x == 0 ? 2 : 1) * h;
        }
        east /= 8 * grid.CellSizeX;
        north /= 8 * grid.CellSizeY;
        if (grid.RowOrder == GridRowOrder.NorthToSouth) north = -north;
        return (100 * Math.Sqrt(east * east + north * north), Math.Atan2(-north, -east));
    }

    public static SlopeMap Calculate(ElevationGrid grid, Shape lot, Coordinate origin, LengthUnit feet)
    {
        var factory = lot.Factory;
        var arrows = new List<Downhill>();
        double factor = LengthConverter.Convert(1, grid.HorizontalReference.Unit.LinearUnit!.Value, feet);
        double dx = grid.CellSizeX * factor, dy = grid.CellSizeY * factor;
        var runs = Enumerable.Range(0, 5).Select(_ => new List<Shape>()).ToArray();
        int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(grid.RowCount, grid.ColumnCount) / 7d));
        for (int row = 0; row < grid.RowCount; row++)
        {
            var start = grid.GetCellCenter(row, 0);
            double left = (start.X - origin.X) * factor - dx / 2, y = (start.Y - origin.Y) * factor;
            int first = 0, previous = -1;
            for (int col = 0; col <= grid.ColumnCount; col++)
            {
                var gradient = Gradient(grid, row, col);
                int band = gradient?.Grade switch { null => -1, < 5 => 0, < 10 => 1, < 20 => 2, < 35 => 3, _ => 4 };
                if (band > 0 && col % stride == stride / 2 && row % stride == stride / 2)
                {
                    var point = new Coordinate(left + (col + .5) * dx, y);
                    if (lot.Contains(factory.CreatePoint(point))) arrows.Add(new(point, gradient!.Value.Angle));
                }
                if (previous == band) continue;
                if (previous >= 0)
                {
                    double low = (start.Y - origin.Y - grid.CellSizeY / 2) * factor;
                    double high = (start.Y - origin.Y + grid.CellSizeY / 2) * factor;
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
