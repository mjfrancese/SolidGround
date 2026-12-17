using System.Text.Json;
using NetTopologySuite.Geometries;
using NetTopologySuite.Triangulate;
using SolidGround.Core.Accuracy;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Simplification;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

// Hill-climb harness: score each simplification variant on the same national windows,
// against the full grid (every cell) and at the survey coordinate.
internal static class MethodStudy
{
    internal static async Task Run(string[] variants, int[] budgets)
    {
        const string root = "artifacts/ground/";
        var template = File.ReadAllText("tests/SolidGround.Tests/Fixtures/example-site-synthetic.prj");
        var output = new System.Collections.Concurrent.ConcurrentBag<Dictionary<string, object>>();
        await Parallel.ForEachAsync(Directory.GetFiles(root + "national", "*.json").Order(),
            new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (file, token) =>
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var p = doc.RootElement;
            if (!p.TryGetProperty("values", out var data)) return;
            int zone = p.GetProperty("epsg").GetInt32() - 26900;
            string wkt = template.Replace("15N", $"{zone}N", StringComparison.Ordinal)
                .Replace("26915", $"{26900 + zone}", StringComparison.Ordinal)
                .Replace("-93.0", $"{zone * 6 - 183}.0", StringComparison.Ordinal);
            var horizontal = ProjNetHorizontalCoordinateTransformFactory.Create(
                ProjNetHorizontalCoordinateTransformFactory.Wgs84WellKnownText, wkt).Definition.TargetReference;
            double x = p.GetProperty("x").GetDouble(), y = 65 - p.GetProperty("y").GetDouble();
            double?[,] z = new double?[65, 65];
            int i = 0;
            foreach (var v in data.EnumerateArray()) { z[i / 65, i % 65] = v.GetDouble(); i++; }
            var grid = new ElevationGrid(horizontal, new VerticalReference("NAVD88", LengthUnit.Meter),
                new Coordinate2D(0, 0), 1, 1, GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, z);
            var row = new Dictionary<string, object> { ["id"] = p.GetProperty("id").GetInt32() };
            foreach (int budget in budgets)
            foreach (string variant in variants)
            {
                IReadOnlyList<TerrainSample> samples = variant switch
                {
                    "uniform" => (await new GridTerrainSimplifier().SimplifyAsync(grid, new SimplificationRequest(budget, SimplificationMethod.UniformSampler), token)).RetainedSamples,
                    "curvature" => (await new GridTerrainSimplifier().SimplifyAsync(grid, new SimplificationRequest(budget, SimplificationMethod.CurvatureAware), token)).RetainedSamples,
                    _ => Proto(grid, budget, variant),
                };
                var report = TerrainErrorAnalyzer.Analyze(grid, samples, LengthUnit.Meter);
                row[$"{variant}@{budget}"] = new
                {
                    n = samples.Count,
                    max = report.MaximumAbsoluteResidual,
                    rms = report.RootMeanSquareResidual,
                    p95 = report.AbsoluteP95,
                    gap = report.UncoveredCellCount,
                    at = SurfaceAt(samples, x, y),
                };
            }
            output.Add(row);
        });
        File.WriteAllText(root + "method-scores.json", JsonSerializer.Serialize(output.OrderBy(r => (int)r["id"])));
        Console.WriteLine($"{output.Count} windows scored.");
    }

    // Variants: "greedy-rim-F" seeds every edge cell, "greedy-corner-F" seeds the four corners.
    // F is the fraction of per-triangle candidates inserted per round.
    private static List<TerrainSample> Proto(ElevationGrid grid, int budget, string variant)
    {
        var parts = variant.Split('-');
        double fraction = double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
        int rows = grid.RowCount, cols = grid.ColumnCount;
        var seed = new List<(int R, int C)>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                bool edge = r == 0 || c == 0 || r == rows - 1 || c == cols - 1;
                bool corner = (r == 0 || r == rows - 1) && (c == 0 || c == cols - 1);
                if (parts[1] == "rim" ? edge : corner) seed.Add((r, c));
            }
        if (parts[0] == "hybrid")
        {
            // Hybrid: also seed the sharpest interior cells by |cxx| + |cyy|.
            int k = budget * int.Parse(parts[1][1..], System.Globalization.CultureInfo.InvariantCulture) / 100;
            seed.AddRange(Enumerable.Range(0, rows * cols).Select(i => (R: i / cols, C: i % cols))
                .Where(t => t.R > 0 && t.C > 0 && t.R < rows - 1 && t.C < cols - 1)
                .OrderByDescending(t => Curvature(grid, t.R, t.C)).ThenBy(t => t).Take(k));
        }
        var picked = GreedyTin.Select(grid, seed, budget, fraction);
        return [.. picked.Select(p => new TerrainSample(new Coordinate3D(
            grid.GetCellCenter(p.R, p.C).X, grid.GetCellCenter(p.R, p.C).Y, grid.GetElevation(p.R, p.C)!.Value)))];
    }

    private static double Curvature(ElevationGrid g, int r, int c)
    {
        double z = g.GetElevation(r, c)!.Value;
        return Math.Abs(g.GetElevation(r, c - 1)!.Value + g.GetElevation(r, c + 1)!.Value - 2 * z)
            + Math.Abs(g.GetElevation(r - 1, c)!.Value + g.GetElevation(r + 1, c)!.Value - 2 * z);
    }

    private static double? SurfaceAt(IReadOnlyList<TerrainSample> samples, double x, double y)
    {
        var builder = new DelaunayTriangulationBuilder();
        builder.SetSites(samples.Select(s => new Coordinate(s.Position.X, s.Position.Y)).ToArray());
        var lookup = samples.ToDictionary(s => (s.Position.X, s.Position.Y), s => s.Position.Elevation);
        var check = new Point(x, y);
        foreach (Polygon face in builder.GetTriangles(new GeometryFactory()).Geometries)
        {
            if (!face.EnvelopeInternal.Contains(check.Coordinate) || !face.Covers(check)) continue;
            var v = face.Coordinates;
            double[] V(Coordinate a) => [a.X, a.Y, lookup[(a.X, a.Y)]];
            var a = V(v[0]); var b = V(v[1]); var c = V(v[2]);
            double A(double u, double w, double[] m, double[] n) => (m[0] - u) * (n[1] - w) - (n[0] - u) * (m[1] - w);
            return (a[2] * A(x, y, b, c) + b[2] * A(x, y, c, a) + c[2] * A(x, y, a, b)) / A(a[0], a[1], b, c);
        }
        return null;
    }
}

internal static class GreedyTin
{
    // Batch greedy insertion: each round triangulates the retained cells, finds the worst
    // valid cell inside every triangle, and inserts the worst `fraction` of those.
    internal static List<(int R, int C)> Select(ElevationGrid grid, List<(int R, int C)> seed, int budget, double fraction)
    {
        int rows = grid.RowCount, cols = grid.ColumnCount;
        var taken = new bool[rows, cols];
        var points = new List<(int R, int C)>();
        foreach (var s in seed) if (!taken[s.R, s.C] && grid.GetElevation(s.R, s.C) is not null) { taken[s.R, s.C] = true; points.Add(s); }
        var factory = new GeometryFactory();
        while (points.Count < budget)
        {
            var builder = new DelaunayTriangulationBuilder();
            builder.SetSites(points.Select(p => new Coordinate(p.C, p.R)).ToArray());
            var best = new Dictionary<(int, int), double>();
            foreach (Polygon face in builder.GetTriangles(factory).Geometries)
            {
                var v = face.Coordinates;
                (int R, int C) a = ((int)v[0].Y, (int)v[0].X), b = ((int)v[1].Y, (int)v[1].X), c = ((int)v[2].Y, (int)v[2].X);
                double za = grid.GetElevation(a.R, a.C)!.Value, zb = grid.GetElevation(b.R, b.C)!.Value, zc = grid.GetElevation(c.R, c.C)!.Value;
                double det = (b.C - a.C) * (c.R - a.R) - (c.C - a.C) * (b.R - a.R);
                if (det == 0) continue;
                int r0 = Math.Min(a.R, Math.Min(b.R, c.R)), r1 = Math.Max(a.R, Math.Max(b.R, c.R));
                int c0 = Math.Min(a.C, Math.Min(b.C, c.C)), c1 = Math.Max(a.C, Math.Max(b.C, c.C));
                double worst = 0; (int, int) at = (-1, -1);
                for (int r = r0; r <= r1; r++)
                    for (int col = c0; col <= c1; col++)
                    {
                        if (taken[r, col] || grid.GetElevation(r, col) is not double zv) continue;
                        double wb = ((col - a.C) * (c.R - a.R) - (c.C - a.C) * (r - a.R)) / det;
                        double wc = ((b.C - a.C) * (r - a.R) - (col - a.C) * (b.R - a.R)) / det;
                        double wa = 1 - wb - wc;
                        if (wa < -1e-12 || wb < -1e-12 || wc < -1e-12) continue;
                        double e = Math.Abs(zv - (wa * za + wb * zb + wc * zc));
                        if (e > worst) { worst = e; at = (r, col); }
                    }
                if (worst > 0 && (!best.TryGetValue(at, out double prior) || prior < worst)) best[at] = worst;
            }
            if (best.Count == 0) break;
            int take = Math.Min(budget - points.Count, Math.Max(1, (int)Math.Ceiling(best.Count * fraction)));
            foreach (var kv in best.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(take))
            {
                taken[kv.Key.Item1, kv.Key.Item2] = true;
                points.Add(kv.Key);
            }
        }
        return points;
    }
}

internal static class TimingStudy
{
    // Synthetic rolling terrain with a ditch, a berm and millimeter noise, n x n one-meter cells.
    internal static async Task Run(int n, int budget)
    {
        var random = new Random(7);
        var z = new double?[n, n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                z[r, c] = 300 + 4 * Math.Sin(r / 37.0) * Math.Cos(c / 23.0) + 0.02 * r
                    - (Math.Abs(c - n / 3) < 3 ? 1.2 * (3 - Math.Abs(c - n / 3)) / 3 : 0)
                    + (Math.Abs(r - c) < 4 ? 0.8 : 0) + random.Next(-20, 21) / 1000.0;
        var h = new HorizontalReference("EPSG:26915", "NAD83(2011)", HorizontalReferenceKind.Projected,
            HorizontalUnit.Linear(LengthUnit.Meter), HorizontalAxisOrder.EastingNorthing);
        var grid = new ElevationGrid(h, new VerticalReference("NAVD88", LengthUnit.Meter), new Coordinate2D(0, 0), 1, 1,
            GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, z);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await new GridTerrainSimplifier().SimplifyAsync(grid, new SimplificationRequest(budget));
        double seconds = watch.Elapsed.TotalSeconds;
        var report = TerrainErrorAnalyzer.Analyze(grid, result.RetainedSamples, LengthUnit.Meter);
        Console.WriteLine($"{n}x{n} budget {budget}: {seconds:F1} s, max {report.MaximumAbsoluteResidual * 100:F2} cm, " +
            $"rms {report.RootMeanSquareResidual * 100:F3} cm, gaps {report.UncoveredCellCount}, " +
            $"structural {result.Diagnostics!.StructuralPointCount}/{result.Diagnostics.StructuralCandidateCount}");
    }
}
