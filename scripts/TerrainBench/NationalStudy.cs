using System.Text.Json;
using NetTopologySuite.Geometries;
using NetTopologySuite.Triangulate;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Simplification;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

internal static class NationalStudy
{
    internal static async Task Run()
    {
        const string root = "artifacts/ground/";
        var template = File.ReadAllText("tests/SolidGround.Tests/Fixtures/example-site-synthetic.prj");
        var output = new List<object>();
        foreach (var file in Directory.GetFiles(root + "national", "*.json").Order())
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var p = doc.RootElement;
            if (!p.TryGetProperty("values", out var data)) continue;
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
            async Task<object> Score(int cap, SimplificationMethod method)
            {
                var result = await new GridTerrainSimplifier().SimplifyAsync(grid, new SimplificationRequest(cap, method));
                var builder = new DelaunayTriangulationBuilder();
                builder.SetSites(result.RetainedSamples.Select(s => new Coordinate(s.Position.X, s.Position.Y)).ToArray());
                var faces = builder.GetTriangles(new GeometryFactory());
                var check = new Point(x, y);
                foreach (Polygon face in faces.Geometries)
                {
                    if (!face.EnvelopeInternal.Contains(check.Coordinate) || !face.Covers(check)) continue;
                    var v = face.Coordinates;
                    double[] Vertex(Coordinate a) => [a.X, a.Y, z[64 - (int)a.Y, (int)a.X]!.Value];
                    var a = Vertex(v[0]); var b = Vertex(v[1]); var c = Vertex(v[2]);
                    double Area(double u, double v, double[] m, double[] n) =>
                        (m[0] - u) * (n[1] - v) - (n[0] - u) * (m[1] - v);
                    double elevation = (a[2] * Area(x, y, b, c) + b[2] * Area(x, y, c, a) +
                        c[2] * Area(x, y, a, b)) / Area(a[0], a[1], b, c);
                    return new { elevation, triangle = new[] { a, b, c }, count = result.RetainedSamples.Count };
                }
                throw new InvalidDataException("Uncovered survey coordinate.");
            }
            output.Add(new { id = p.GetProperty("id").GetInt32(),
                uniform = await Score(1600, SimplificationMethod.UniformSampler),
                reduced = await Score(1600, SimplificationMethod.CurvatureAware),
                full = await Score(15000, SimplificationMethod.CurvatureAware) });
        }
        File.WriteAllText(root + "national-scores.json", JsonSerializer.Serialize(output));
        Console.WriteLine($"{output.Count} windows scored.");
    }
}
