using System.Collections.Concurrent;
using System.Text.Json;
using NetTopologySuite.Geometries;
using NetTopologySuite.Triangulate;
using SolidGround.Core.Accuracy;
using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Processing;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

/// <summary>Scores each site bundle the way the live probe builds it in Revit (retained points plus the
/// terrain-cut outline stations) and sets it beside that probe's own <c>.comparison</c> of the Revit mesh.
/// <c>cut site results input out.json</c>; ids without a suffix are the 1,600-point runs, <c>s</c> the
/// 15,000-point runs.</summary>
internal static class CutStudy
{
    // Revit 2027 Application.VertexTolerance and ShortCurveTolerance in decimal feet
    // (revit-property-line-and-shared-coordinates.md); the add-in and the probe clean with these.
    private const double VertexToleranceFeet = 0.0005233832795;
    private const double ShortCurveToleranceFeet = 0.0025602645572916664;

    /// <summary>The outline as the add-in and the probe clean it before building the sketch.</summary>
    internal static LocalBoundary Outline(LocalBoundary boundary, LocalCoordinateFrame frame)
    {
        double Tolerance(double feet) => LengthConverter.Convert(feet, LengthUnit.InternationalFoot, frame.OutputUnit);
        double vertex = Tolerance(VertexToleranceFeet);
        return LocalBoundaryCleaner.Clean(boundary, vertex, vertex, Tolerance(ShortCurveToleranceFeet) * 2);
    }

    /// <summary>The stations Revit's <c>TerrainCut</c> places, divided in Revit's internal foot.</summary>
    internal static IReadOnlyList<TerrainCutStation> Stations(LocalBoundary outline, ElevationGrid source, LocalCoordinateFrame frame) =>
        TerrainCutStations.Generate(outline, source, frame, LengthUnit.InternationalFoot);

    internal static void Run(string site, string results, string input, string output)
    {
        var rows = new ConcurrentBag<Dictionary<string, object?>>();
        var ids = Directory.GetFiles(results, "*.comparison").Select(f => Path.GetFileNameWithoutExtension(f)!).Order().ToArray();
        Parallel.ForEach(ids, new ParallelOptions { MaxDegreeOfParallelism = 6 }, id =>
        {
            try { rows.Add(Score(site, results, input, id)); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                rows.Add(new() { ["id"] = id, ["error"] = error.Message });
            }
        });
        var sorted = rows.OrderBy(r => (string)r["id"]!, StringComparer.Ordinal).ToList();
        File.WriteAllText(output, JsonSerializer.Serialize(sorted));
        foreach (string budget in new[] { "1600", "15000" })
        {
            var set = sorted.Where(r => !r.ContainsKey("error") && ((string)r["id"]!).EndsWith('s') == (budget == "15000")).ToList();
            foreach (string model in new[] { "cut", "points" })
            {
                var d = set.Select(r => Math.Abs((double)r[model + "Max"]! - (double)r["liveMax"]!)).Order().ToArray();
                if (d.Length == 0) continue;
                Console.WriteLine($"{budget} {model}: {d.Length} runs, |offline max - live max| median {d[d.Length / 2] * 100:F3} cm, " +
                    $"max {d[^1] * 100:F3} cm, over 1 cm {d.Count(v => v > 0.01)}, same coverage " +
                    $"{set.Count(r => (int)r[model + "Measured"]! == (int)r["liveMeasured"]!)}");
            }
            foreach (var r in set.Where(r => Math.Abs((double)r["cutMax"]! - (double)r["liveMax"]!) > 0.01))
                Console.WriteLine($"  {r["id"]}: offline {(double)r["cutMax"]! * 100:F2} cm, live {(double)r["liveMax"]! * 100:F2} cm, " +
                    $"tie bound {(double)r["tieBound"]! * 100:F2} cm, live worst in a tie group {r["worstInTie"]}, " +
                    $"measured {r["cutMeasured"]}/{r["liveMeasured"]}, unsampled stations {r["unsampled"]}");
            var off = set.Where(r => Math.Abs((double)r["cutMax"]! - (double)r["liveMax"]!) > 0.01).ToList();
            Console.WriteLine($"{budget}: {off.Count} over 1 cm; live within [offline, tie bound] (0.5 mm) " +
                $"{off.Count(r => (double)r["liveMax"]! >= (double)r["cutMax"]! - 5e-4 && (double)r["liveMax"]! <= (double)r["tieBound"]! + 5e-4)}, " +
                $"live worst cell inside a tie group {off.Count(r => (bool)r["worstInTie"]!)}");
        }
        Console.WriteLine($"{sorted.Count(r => r.ContainsKey("error"))} declined");
    }

    private static Dictionary<string, object?> Score(string site, string results, string input, string id)
    {
        string code = id[..3];
        string entry = Path.Combine(site, id.Length > 3 ? code + ".standard" : code);
        var payload = TerrainExportBundleReader.Read(File.ReadAllBytes(entry + ".solidground.json"), File.ReadAllBytes(entry + ".points.csv"));
        var frame = payload.Provenance.LocalFrame;
        using var profile = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(site, code + ".profile")));
        int w = profile.RootElement.GetProperty("w").GetInt32(), h = profile.RootElement.GetProperty("h").GetInt32();
        var outline = Outline(ReadBoundary(profile.RootElement.GetProperty("boundary")), frame);
        ElevationGrid Grid(JsonElement values)
        {
            var z = new double?[h, w];
            int i = 0;
            foreach (var v in values.EnumerateArray()) { z[i / w, i % w] = v.ValueKind == JsonValueKind.Null ? null : v.GetDouble(); i++; }
            return new ElevationGrid(frame.ProjectedHorizontalReference, frame.VerticalReference, new Coordinate2D(frame.Origin.X, frame.Origin.Y),
                1, 1, GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, z);
        }
        using var raster = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(input, code + ".json")));
        using var measured = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(site, code + ".json")));
        var full = Grid(raster.RootElement.GetProperty("z"));
        var grid = Grid(measured.RootElement.GetProperty("source"));
        var stations = Stations(outline, full, frame);
        var retained = payload.Samples.Select(s => new TerrainSample(frame.ToSource(s.Position))).ToList();
        var cut = TerrainErrorAnalyzer.Analyze(grid, retained, outline, stations, frame, LengthUnit.Meter);
        var points = TerrainErrorAnalyzer.Analyze(grid, retained, LengthUnit.Meter);
        var live = JsonSerializer.Deserialize<SurfaceMeshComparison>(File.ReadAllText(Path.Combine(results, id + ".comparison")))!;
        var sites = retained.Select(t => t.Position).Concat(stations.Where(t => t.Elevation is not null)
            .Select(t => frame.ToSource(new LocalCoordinate(t.Position.X, t.Position.Y, t.Elevation!.Value))))
            .Select(p => (p.X, p.Y, p.Elevation));
        var (bound, worstInTie) = TieBound(grid, h, [.. sites], cut, live.Worst);
        return new()
        {
            ["id"] = id, ["stations"] = stations.Count, ["unsampled"] = stations.Count(s => s.Elevation is null),
            ["cutMax"] = cut.MaximumAbsoluteResidual, ["cutMeasured"] = cut.ComparedCellCount, ["cutWorst"] = cut.WorstCell,
            ["pointsMax"] = points.MaximumAbsoluteResidual, ["pointsMeasured"] = points.ComparedCellCount,
            ["tieBound"] = bound, ["worstInTie"] = worstInTie,
            ["liveMax"] = live.Worst is { } worst ? Math.Abs(worst.SignedResidual) : 0d, ["liveMeasured"] = live.Measured, ["liveWorst"] = live.Worst,
        };
    }

    // The highest error any tie choice could give over the measured cells: every triangulation of each cocircular
    // group of the offline triangulation (MethodStudy's AmbiguityStudy flips one diagonal; this adds stations and
    // groups of five or more cocircular points).
    // Source coordinates, as the analyzer triangulates them; the grid has 1 m cells.
    private static (double Bound, bool WorstInTie) TieBound(ElevationGrid grid, int h, (double X, double Y, double Z)[] input,
        TerrainErrorReport cut, CellResidual? liveWorst)
    {
        var error = cut.Measurements.ToDictionary(m => (m.Row, m.Column), m => Math.Abs(m.SignedResidual));
        var tie = new Dictionary<(int, int), double>();
        var z = new Dictionary<(double, double), double>();
        var occupied = new HashSet<(long, long)>();
        var coordinates = new List<Coordinate>();
        foreach (var (x, y, e) in input)
        {
            long cx = (long)Math.Floor(x / 1e-6), cy = (long)Math.Floor(y / 1e-6);
            bool near = false;
            for (long dx = -1; dx <= 1 && !near; dx++)
                for (long dy = -1; dy <= 1 && !near; dy++) near = occupied.Contains((cx + dx, cy + dy));
            if (near) continue;
            occupied.Add((cx, cy));
            coordinates.Add(new Coordinate(x, y));
            z[(x, y)] = e;
        }
        var builder = new DelaunayTriangulationBuilder();
        builder.SetSites(coordinates);
        var subdivision = builder.GetSubdivision();
        void Raster(Coordinate a, Coordinate b, Coordinate c)
        {
            double det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (Math.Abs(det) < 1e-12) return;
            var corner = grid.GetCellCenter(h - 1, 0);
            double x0 = corner.X - .5, y0 = corner.Y - .5;
            int c0 = (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) - x0 - .5), c1 = (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X)) - x0 - .5);
            int r0 = (int)Math.Floor(h - .5 - (Math.Max(a.Y, Math.Max(b.Y, c.Y)) - y0)), r1 = (int)Math.Ceiling(h - .5 - (Math.Min(a.Y, Math.Min(b.Y, c.Y)) - y0));
            for (int r = r0; r <= r1; r++)
                for (int col = c0; col <= c1; col++)
                {
                    if (!error.ContainsKey((r, col))) continue;
                    var center = grid.GetCellCenter(r, col);
                    double px = center.X, py = center.Y;
                    double wb = ((px - a.X) * (c.Y - a.Y) - (c.X - a.X) * (py - a.Y)) / det;
                    double wc = ((b.X - a.X) * (py - a.Y) - (px - a.X) * (b.Y - a.Y)) / det;
                    double wa = 1 - wb - wc;
                    if (wa < -1e-9 || wb < -1e-9 || wc < -1e-9) continue;
                    double e = Math.Abs(wa * z[(a.X, a.Y)] + wb * z[(b.X, b.Y)] + wc * z[(c.X, c.Y)] - grid.GetElevation(r, col)!.Value);
                    tie[(r, col)] = Math.Max(tie.GetValueOrDefault((r, col)), e);
                }
        }
        // Triangles that share a circumcircle form one cocircular, convex polygon; any triangulation of it is
        // equally Delaunay, so every triangle on three of its vertices is a choice Revit could make.
        var parent = new Dictionary<string, string>();
        var corners = new Dictionary<string, Coordinate[]>();
        string Find(string k) { while (parent[k] != k) k = parent[k] = parent[parent[k]]; return k; }
        string Key(params Coordinate[] t)
        {
            var sorted = t.OrderBy(v => v.X).ThenBy(v => v.Y).ToArray();
            string k = string.Join(";", sorted.Select(v => $"{v.X:R},{v.Y:R}"));
            if (parent.TryAdd(k, k)) corners[k] = sorted;
            return k;
        }
        foreach (NetTopologySuite.Triangulate.QuadEdge.QuadEdge e in subdivision.GetPrimaryEdges(false))
        {
            var p = e.LNext.Dest; var q = e.Sym.LNext.Dest;
            if (subdivision.IsFrameVertex(e.Orig) || subdivision.IsFrameVertex(e.Dest) || subdivision.IsFrameVertex(p) || subdivision.IsFrameVertex(q)) continue;
            Coordinate a = e.Orig.Coordinate, b = e.Dest.Coordinate, c = p.Coordinate, d = q.Coordinate;
            double ax = a.X - d.X, ay = a.Y - d.Y, bx = b.X - d.X, by = b.Y - d.Y, cx = c.X - d.X, cy = c.Y - d.Y;
            double incircle = (ax * ax + ay * ay) * (bx * cy - cx * by) - (bx * bx + by * by) * (ax * cy - cx * ay) + (cx * cx + cy * cy) * (ax * by - bx * ay);
            if (Math.Abs(incircle) > 1e-9) continue;
            string left = Find(Key(a, b, c)), right = Find(Key(a, b, d));
            if (left != right) parent[left] = right;
        }
        foreach (var group in parent.Keys.ToList().GroupBy(Find))
        {
            var vertices = group.SelectMany(k => corners[k]).DistinctBy(v => (v.X, v.Y)).ToArray();
            for (int i = 0; i < vertices.Length; i++)
                for (int j = i + 1; j < vertices.Length; j++)
                    for (int k = j + 1; k < vertices.Length; k++) Raster(vertices[i], vertices[j], vertices[k]);
        }
        double bound = error.Select(pair => Math.Max(pair.Value, tie.GetValueOrDefault(pair.Key))).DefaultIfEmpty(0).Max();
        bool inTie = liveWorst is { } worst && tie.GetValueOrDefault((worst.Row, worst.Column)) >= Math.Abs(worst.SignedResidual) - 5e-4;
        return (bound, inTie);
    }

    private static LocalBoundary ReadBoundary(JsonElement j)
    {
        LocalBoundaryRing Ring(JsonElement r) => new([.. r.GetProperty("Vertices").EnumerateArray()
            .Select(v => new LocalCoordinate2D(v.GetProperty("X").GetDouble(), v.GetProperty("Y").GetDouble()))]);
        return new LocalBoundary([.. j.GetProperty("Polygons").EnumerateArray()
            .Select(p => new LocalBoundaryPolygon(Ring(p.GetProperty("Shell")), [.. p.GetProperty("Holes").EnumerateArray().Select(Ring)]))]);
    }
}
