using System.Globalization;
using System.Text.Json;
using SolidGround.Core.Aois;
using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Processing;
using SolidGround.Core.Provenance;
using SolidGround.Core.Simplification;
using SolidGround.Core.Sources;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

/// <summary>Builds each field raster as a WGS 84 bounding-box run and a radius run, centered on the raster and
/// reaching 40% of its shorter side, for the live Revit probe (artifacts/fieldbox and artifacts/fieldradius).</summary>
internal static class AoiStudy
{
    internal static async Task Run(int first, int last)
    {
        foreach (string kind in new[] { "box", "radius" }) Directory.CreateDirectory($"artifacts/field{kind}/site");
        for (int i = first; i <= last; i++)
        {
            string code = i.ToString("D3", CultureInfo.InvariantCulture);
            string path = $"artifacts/field/input/{code}.json";
            if (!File.Exists(path)) continue;
            try
            {
                await Measure(code, File.ReadAllBytes(path));
                Console.WriteLine($"{code} built");
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                Console.WriteLine($"{code} declined: {error.Message}");
            }
        }
    }

    private static async Task Measure(string code, byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var j = doc.RootElement;
        int w = j.GetProperty("w").GetInt32(), h = j.GetProperty("h").GetInt32();
        int epsg = j.GetProperty("epsg").GetInt32(), zone = epsg - 26900;
        double x = j.GetProperty("x").GetDouble(), y = j.GetProperty("y").GetDouble();
        var z = j.GetProperty("z").EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? (double?)null : v.GetDouble()).ToArray();
        var values = new double?[h, w];
        for (int k = 0; k < z.Length; k++) values[k / w, k % w] = z[k];
        string wkt = File.ReadAllText("tests/SolidGround.Tests/Fixtures/example-site-synthetic.prj")
            .Replace("15N", $"{zone}N", StringComparison.Ordinal)
            .Replace("26915", $"{epsg}", StringComparison.Ordinal)
            .Replace("-93.0", $"{zone * 6 - 183}.0", StringComparison.Ordinal);
        var transform = ProjNetHorizontalCoordinateTransformFactory.Create(ProjNetHorizontalCoordinateTransformFactory.Wgs84WellKnownText, wkt);
        var horizontal = transform.Definition.TargetReference;
        var vertical = new VerticalReference("NAVD88", LengthUnit.Meter);
        var grid = new ElevationGrid(horizontal, vertical, new Coordinate2D(x, y), 1, 1,
            GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, values);
        double reach = 0.4 * Math.Min(w, h), cx = x + w / 2d, cy = y + h / 2d;
        Coordinate2D Geo(double px, double py) => transform.Inverse(new Coordinate2D(px, py));
        var corners = new[] { Geo(cx - reach, cy - reach), Geo(cx + reach, cy - reach), Geo(cx + reach, cy + reach), Geo(cx - reach, cy + reach) };
        var center = Geo(cx, cy);
        var origin = new LocalOriginRequest(LocalOriginKind.Explicit, x, y, Math.Floor(z.Min() ?? throw new InvalidDataException("Empty raster.")));
        foreach (var (kind, aoi) in new (string, AreaOfInterest)[] {
            ("box", new Wgs84BoundingBoxAoi(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y))),
            ("radius", new Wgs84RadiusAoi(center.Y, center.X, LinearDistance.Meters(reach))) })
        {
            var run = await TerrainProcessingPipeline.RunAsync(grid, transform, vertical,
                new ReferenceOrigins(ReferenceOrigin.Operator, ReferenceOrigin.Operator),
                new ElevationSourceMetadata("USGS 3DEP / National Park Service Land Resources Division", code),
                aoi, origin, LengthUnit.Meter, SimplificationMethod.CurvatureAware, 1600,
                GridTerrainSimplifier.DefaultCoverageFloorFraction, CancellationToken.None);
            var clip = run.ClipResult!;
            var frame = run.Payload.Provenance.LocalFrame;
            var boundary = LocalBoundaryFactory.FromTerrain(grid, clip, frame);
            var bundle = TerrainExportBundleRenderer.Render(run.Payload, code);
            var source = new double?[w * h];
            int Index(Coordinate2D point) => (h - 1 - (int)Math.Floor(point.Y - y)) * w + (int)Math.Floor(point.X - x);
            var cropped = clip.Grid;
            for (int r = 0; r < cropped.RowCount; r++)
                for (int c = 0; c < cropped.ColumnCount; c++)
                    source[Index(cropped.GetCellCenter(r, c))] = cropped.GetElevation(r, c);
            string output = $"artifacts/field{kind}/site/{code}";
            File.WriteAllBytes(output + ".solidground.json", bundle.DocumentBytes.Span);
            File.WriteAllBytes(output + ".points.csv", bundle.PointsBytes.Span);
            File.WriteAllText(output + ".profile", JsonSerializer.Serialize(new { boundary, legal = boundary, w, h, origin.Z }));
            File.WriteAllText(output + ".json", JsonSerializer.Serialize(new { code, w, h, source, points = run.Payload.Samples.Count }));
        }
    }
}
