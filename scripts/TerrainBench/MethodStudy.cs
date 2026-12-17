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
                    tie = TieAware(grid, samples, report),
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

    // Independent of Core: raise each measured cell to the worse diagonal of every cocircular quad.
    // Window cells are one meter with the grid origin at (0, 0) and rows running north to south.
    internal static object TieAware(ElevationGrid grid, IReadOnlyList<TerrainSample> samples, TerrainErrorReport report)
    {
        int rows = grid.RowCount;
        var cells = samples.Select(s => (R: rows - 1 - (int)Math.Floor(s.Position.Y), C: (int)Math.Floor(s.Position.X))).ToList();
        var builder = new DelaunayTriangulationBuilder();
        builder.SetSites([.. cells.Select(k => new Coordinate(k.C, k.R))]);
        var subdivision = builder.GetSubdivision();
        var raised = new double[rows, grid.ColumnCount];
        int ties = 0;
        foreach (NetTopologySuite.Triangulate.QuadEdge.QuadEdge e in subdivision.GetPrimaryEdges(false))
        {
            var p = e.LNext.Dest; var q = e.Sym.LNext.Dest;
            if (subdivision.IsFrameVertex(e.Orig) || subdivision.IsFrameVertex(e.Dest) || subdivision.IsFrameVertex(p) || subdivision.IsFrameVertex(q)) continue;
            (int R, int C) a = ((int)e.Orig.Y, (int)e.Orig.X), b = ((int)e.Dest.Y, (int)e.Dest.X), c = ((int)p.Y, (int)p.X), d = ((int)q.Y, (int)q.X);
            double ax = a.C - d.C, ay = a.R - d.R, bx = b.C - d.C, by = b.R - d.R, cx = c.C - d.C, cy = c.R - d.R;
            if ((ax * ax + ay * ay) * (bx * cy - cx * by) - (bx * bx + by * by) * (ax * cy - cx * ay) + (cx * cx + cy * cy) * (ax * by - bx * ay) != 0) continue;
            double sa = (double)(d.C - c.C) * (a.R - c.R) - (double)(d.R - c.R) * (a.C - c.C);
            double sb = (double)(d.C - c.C) * (b.R - c.R) - (double)(d.R - c.R) * (b.C - c.C);
            if (sa * sb >= 0) continue;
            ties++;
            foreach (var (u, v, w) in new[] { (c, d, a), (c, d, b) })
            {
                double det = (double)(v.C - u.C) * (w.R - u.R) - (double)(w.C - u.C) * (v.R - u.R);
                for (int r = Math.Min(u.R, Math.Min(v.R, w.R)); r <= Math.Max(u.R, Math.Max(v.R, w.R)); r++)
                    for (int col = Math.Min(u.C, Math.Min(v.C, w.C)); col <= Math.Max(u.C, Math.Max(v.C, w.C)); col++)
                    {
                        double wv = ((col - u.C) * (double)(w.R - u.R) - (w.C - u.C) * (double)(r - u.R)) / det;
                        double ww = ((v.C - u.C) * (double)(r - u.R) - (col - u.C) * (double)(v.R - u.R)) / det;
                        double wu = 1 - wv - ww;
                        if (wu < -1e-12 || wv < -1e-12 || ww < -1e-12) continue;
                        double z = wu * grid.GetElevation(u.R, u.C)!.Value + wv * grid.GetElevation(v.R, v.C)!.Value + ww * grid.GetElevation(w.R, w.C)!.Value;
                        raised[r, col] = Math.Max(raised[r, col], Math.Abs(z - grid.GetElevation(r, col)!.Value));
                    }
            }
        }
        double max = 0, squares = 0;
        foreach (var m in report.Measurements)
        {
            double e = Math.Max(Math.Abs(m.SignedResidual), raised[m.Row, m.Column]);
            max = Math.Max(max, e); squares += e * e;
        }
        return new { max, rms = Math.Sqrt(squares / Math.Max(1, report.Measurements.Count)), ties };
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

internal static class AmbiguityStudy
{
    // Does Revit's surface differ from the offline Delaunay surface where the triangulation is ambiguous
    // (four cocircular retained points)? For each property compare offline, pessimistic (worse of the two
    // diagonals in every cocircular quad) and Revit-native maximum errors over valid cells, in meters.
    internal static void Run(string siteDir, string resultDir)
    {
        var output = new List<object>();
        foreach (var file in Directory.GetFiles(siteDir, "???.json").Order())
        {
            string code = Path.GetFileName(file)[..3];
            using var site = JsonDocument.Parse(File.ReadAllBytes(file));
            if (site.RootElement.TryGetProperty("error", out _)) continue;
            string native = Path.Combine(resultDir, code + ".json");
            if (!File.Exists(native)) continue;
            int w = site.RootElement.GetProperty("w").GetInt32(), h = site.RootElement.GetProperty("h").GetInt32();
            double?[] source = [.. site.RootElement.GetProperty("source").EnumerateArray()
                .Select(v => v.ValueKind == JsonValueKind.Null ? (double?)null : v.GetDouble())];
            using var nativeDoc = JsonDocument.Parse(File.ReadAllBytes(native));
            double?[] heights = [.. nativeDoc.RootElement.GetProperty("heights").EnumerateArray()
                .Select(v => v.ValueKind == JsonValueKind.Null ? (double?)null : v.GetDouble())];
            using var profile = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(siteDir, code + ".profile")));
            double originZ = profile.RootElement.GetProperty("Z").GetDouble();
            var z = new Dictionary<(int C, int R), double>();
            foreach (var line in File.ReadLines(Path.Combine(siteDir, code + ".points.csv")))
            {
                var parts = line.Split(',');
                double px = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                double py = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                // Cell (column c, row r) has local center (c + 0.5, h - r - 0.5).
                z[((int)Math.Floor(px), h - 1 - (int)Math.Floor(py))] = double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) + originZ;
            }
            var builder = new DelaunayTriangulationBuilder();
            builder.SetSites([.. z.Keys.Select(k => new Coordinate(k.C, k.R))]);
            var subdivision = builder.GetSubdivision();
            var offline = new double[w * h];
            var pessimistic = new double[w * h];
            Array.Fill(offline, double.NaN);
            Array.Fill(pessimistic, double.NaN);
            void Raster((int C, int R) a, (int C, int R) b, (int C, int R) d, double[] into)
            {
                double det = (double)(b.C - a.C) * (d.R - a.R) - (double)(d.C - a.C) * (b.R - a.R);
                if (det == 0) return;
                for (int r = Math.Min(a.R, Math.Min(b.R, d.R)); r <= Math.Max(a.R, Math.Max(b.R, d.R)); r++)
                    for (int c = Math.Min(a.C, Math.Min(b.C, d.C)); c <= Math.Max(a.C, Math.Max(b.C, d.C)); c++)
                    {
                        if (source[r * w + c] is not double s) continue;
                        double wb = ((c - a.C) * (double)(d.R - a.R) - (d.C - a.C) * (double)(r - a.R)) / det;
                        double wd = ((b.C - a.C) * (double)(r - a.R) - (c - a.C) * (double)(b.R - a.R)) / det;
                        double wa = 1 - wb - wd;
                        if (wa < -1e-12 || wb < -1e-12 || wd < -1e-12) continue;
                        double e = Math.Abs(wa * z[a] + wb * z[b] + wd * z[d] - s);
                        int i = r * w + c;
                        if (double.IsNaN(into[i]) || e > into[i]) into[i] = e;
                    }
            }
            (int C, int R) Key(NetTopologySuite.Triangulate.QuadEdge.Vertex v) => ((int)v.X, (int)v.Y);
            foreach (var t in subdivision.GetTriangleVertices(false))
            {
                Raster(Key(t[0]), Key(t[1]), Key(t[2]), offline);
                Raster(Key(t[0]), Key(t[1]), Key(t[2]), pessimistic);
            }
            int ambiguous = 0;
            foreach (NetTopologySuite.Triangulate.QuadEdge.QuadEdge e in subdivision.GetPrimaryEdges(false))
            {
                if (subdivision.IsFrameEdge(e)) continue;
                var p = e.LNext.Dest; var q = e.Sym.LNext.Dest;
                if (subdivision.IsFrameVertex(p) || subdivision.IsFrameVertex(q)) continue;
                var a = Key(e.Orig); var b = Key(e.Dest); var c = Key(p); var d = Key(q);
                // In-circle determinant of d against triangle (a, b, c); exact for these small integers.
                double ax = a.C - d.C, ay = a.R - d.R, bx = b.C - d.C, by = b.R - d.R, cx = c.C - d.C, cy = c.R - d.R;
                double incircle = (ax * ax + ay * ay) * (bx * cy - cx * by) - (bx * bx + by * by) * (ax * cy - cx * ay)
                    + (cx * cx + cy * cy) * (ax * by - bx * ay);
                if (incircle != 0) continue;
                // The flipped diagonal c-d must form a convex quad to be a valid alternative.
                double s1 = (double)(d.C - c.C) * (a.R - c.R) - (double)(d.R - c.R) * (a.C - c.C);
                double s2 = (double)(d.C - c.C) * (b.R - c.R) - (double)(d.R - c.R) * (b.C - c.C);
                if (s1 * s2 >= 0) continue;
                ambiguous++;
                Raster(c, d, a, pessimistic);
                Raster(c, d, b, pessimistic);
            }
            double Max(double[] v) => v.Where(x => !double.IsNaN(x)).DefaultIfEmpty(0).Max();
            double nativeMax = 0; int nativeWorst = -1;
            for (int i = 0; i < source.Length; i++)
                if (source[i] is double s && heights[i] is double n && Math.Abs(n - s) > nativeMax) { nativeMax = Math.Abs(n - s); nativeWorst = i; }
            bool worstExplained = nativeWorst >= 0 && pessimistic[nativeWorst] >= nativeMax - 0.0005;
            output.Add(new { code, ambiguous, edges = subdivision.GetPrimaryEdges(false).Count, offline = Max(offline),
                pessimistic = Max(pessimistic), native = nativeMax, worstExplained,
                nativeAtWorst = nativeWorst >= 0 ? (double?)offline[nativeWorst] : null });
        }
        File.WriteAllText("artifacts/field/ambiguity.json", JsonSerializer.Serialize(output));
        Console.WriteLine($"{output.Count} properties.");
    }
}
