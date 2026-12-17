using SolidGround.Core.Geometry;
using SolidGround.Core.Terrain;
using SolidGround.Core.Units;

namespace SolidGround.Core.Accuracy;

/// <summary>A measured triangle in the source grid's projected coordinates and vertical units.</summary>
public readonly record struct SurfaceFacet(Coordinate3D A, Coordinate3D B, Coordinate3D C);

/// <summary>Vertical residuals in meters. Missing samples cannot contribute to error statistics.</summary>
public sealed record SurfaceMeshComparison(
    int Measured, int Gaps, int OutsideSupport, CellResidual? Worst, double? RmsMeters)
{
    /// <summary>Intersect the supplied mesh with vertical lines at grid centers. Use the highest
    /// hit so a solid's underside cannot overwrite its top. Never retriangulate the host mesh.</summary>
    public static SurfaceMeshComparison Measure(ElevationGrid grid, IEnumerable<SurfaceFacet> facets)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(facets);
        var first = grid.GetCellCenter(0, 0);
        double dy = grid.RowOrder == GridRowOrder.NorthToSouth ? -grid.CellSizeY : grid.CellSizeY;
        Coordinate3D Index(Coordinate3D p) => new((p.X - first.X) / grid.CellSizeX, (p.Y - first.Y) / dy, p.Elevation);
        double?[,] heights = new double?[grid.RowCount, grid.ColumnCount];
        const double epsilon = 1e-8;
        foreach (var facet in facets)
        {
            var a = Index(facet.A);
            var b = Index(facet.B);
            var c = Index(facet.C);
            double determinant = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (Math.Abs(determinant) < 1e-12) continue;
            int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.X, Math.Min(b.X, c.X)) - epsilon));
            int x1 = Math.Min(grid.ColumnCount - 1, (int)Math.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) + epsilon));
            int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - epsilon));
            int y1 = Math.Min(grid.RowCount - 1, (int)Math.Floor(Math.Max(a.Y, Math.Max(b.Y, c.Y)) + epsilon));
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    double u = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / determinant;
                    double v = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / determinant;
                    double w = 1 - u - v;
                    if (u < -epsilon || v < -epsilon || w < -epsilon) continue;
                    double z = u * a.Elevation + v * b.Elevation + w * c.Elevation;
                    if (heights[y, x] is not double previous || z > previous) heights[y, x] = z;
                }
            }
        }

        int measured = 0, gaps = 0, outside = 0;
        CellResidual? worst = null;
        double squares = 0;
        for (int y = 0; y < grid.RowCount; y++)
        {
            for (int x = 0; x < grid.ColumnCount; x++)
            {
                if (grid.GetElevation(y, x) is not double source)
                {
                    if (heights[y, x].HasValue) outside++;
                    continue;
                }
                if (heights[y, x] is not double actual)
                {
                    gaps++;
                    continue;
                }
                double delta = LengthConverter.Convert(actual - source, grid.VerticalReference.Unit, LengthUnit.Meter);
                if (worst is null || Math.Abs(delta) > Math.Abs(worst.Value.SignedResidual))
                    worst = new CellResidual(y, x, delta);
                measured++;
                squares += delta * delta;
            }
        }
        return new(measured, gaps, outside, worst, measured == 0 ? null : Math.Sqrt(squares / measured));
    }
}
