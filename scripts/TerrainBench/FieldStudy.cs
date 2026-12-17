using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using NetTopologySuite.Geometries;
using SolidGround.Core.Accuracy;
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

internal static class FieldStudy
{
    private const string Root = "artifacts/field";

    internal static async Task Run(int first, int last)
    {
        Directory.CreateDirectory($"{Root}/site");
        for (int i = first; i <= last; i++)
        {
            string code = i.ToString("D3", CultureInfo.InvariantCulture);
            string path = $"{Root}/input/{code}.json";
            if (!File.Exists(path)) continue;
            string output = $"{Root}/site/{code}";
            try
            {
                await Measure(code, File.ReadAllBytes(path), output);
                Console.WriteLine($"{code} scored");
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                File.WriteAllText(output + ".json", JsonSerializer.Serialize(new { code, error = error.Message }));
                Console.WriteLine($"{code} declined: {error.Message}");
            }
        }
    }

    private static async Task Measure(string code, byte[] bytes, string output)
    {
        using var doc = JsonDocument.Parse(bytes);
        var j = doc.RootElement;
        int w = j.GetProperty("w").GetInt32(), h = j.GetProperty("h").GetInt32();
        int epsg = j.GetProperty("epsg").GetInt32(), zone = epsg - 26900;
        double x = j.GetProperty("x").GetDouble(), y = j.GetProperty("y").GetDouble();
        var z = j.GetProperty("z").EnumerateArray().Select(v => v.GetNullableDouble()).ToArray();
        if (z.Length != w * h || zone is < 1 or > 23) throw new InvalidDataException("Grid dimensions or zone mismatch.");
        var values = new double?[h, w];
        for (int i = 0; i < z.Length; i++) values[i / w, i % w] = z[i];
        string wkt = File.ReadAllText("tests/SolidGround.Tests/Fixtures/example-site-synthetic.prj")
            .Replace("15N", $"{zone}N", StringComparison.Ordinal)
            .Replace("26915", $"{epsg}", StringComparison.Ordinal)
            .Replace("-93.0", $"{zone * 6 - 183}.0", StringComparison.Ordinal);
        var transform = ProjNetHorizontalCoordinateTransformFactory.Create(ProjNetHorizontalCoordinateTransformFactory.Wgs84WellKnownText, wkt);
        var horizontal = transform.Definition.TargetReference;
        var vertical = new VerticalReference("NAVD88", LengthUnit.Meter);
        var grid = new ElevationGrid(horizontal, vertical, new Coordinate2D(x, y), 1, 1,
            GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, values);
        var factory = new GeometryFactory();
        LinearRing ReadRing(JsonElement vertices) => factory.CreateLinearRing(
            [.. vertices.EnumerateArray().Select(p => new Coordinate(p[0].GetDouble(), p[1].GetDouble()))]);
        var shell = ReadRing(j.GetProperty("ring"));
        LinearRing[] holes = j.TryGetProperty("holes", out var inner)
            ? inner.EnumerateArray().Select(ReadRing).ToArray() : [];
        var region = PolygonalRegion.FromGeometry(factory.CreatePolygon(shell, holes), horizontal);
        var extent = new ParcelExtentGeometry(region, LinearDistance.Zero);
        var origin = new LocalOriginRequest(LocalOriginKind.Explicit, x, y, Math.Floor(z.Min() ?? throw new InvalidDataException("Empty raster.")));
        var sw = Stopwatch.StartNew();
        async Task<TerrainProcessingOutcome> Process(int cap) => await TerrainProcessingPipeline.RunAsync(grid, transform, vertical,
            new ReferenceOrigins(ReferenceOrigin.Operator, ReferenceOrigin.Operator),
            new ElevationSourceMetadata("USGS 3DEP / National Park Service Land Resources Division", code),
            null, origin, LengthUnit.Meter, SimplificationMethod.CurvatureAware, cap,
            GridTerrainSimplifier.DefaultCoverageFloorFraction, CancellationToken.None, parcelExtentGeometry: extent);
        var run = await Process(1600);
        double ms = sw.Elapsed.TotalMilliseconds;
        var clip = run.ClipResult!;
        var frame = run.Payload.Provenance.LocalFrame;
        var boundary = LocalBoundaryFactory.FromTerrain(grid, clip, frame);
        var bundle = TerrainExportBundleRenderer.Render(run.Payload, code);
        var read = TerrainExportBundleReader.Read(bundle.DocumentBytes.Span, bundle.PointsBytes.Span);
        var retained = read.Samples.Select(a => new TerrainSample(read.Provenance.LocalFrame.ToSource(a.Position))).ToList();
        // Score the surface Revit builds: retained points plus the terrain-cut outline stations.
        var outline = CutStudy.Outline(boundary, frame);
        var stations = CutStudy.Stations(outline, grid, frame);
        var report = TerrainErrorAnalyzer.Analyze(clip, retained, outline, stations, frame, LengthUnit.Meter);
        if (report.ComparedCellCount + report.UncoveredCellCount != clip.RetainedElevationCount)
            throw new InvalidDataException("Unaccounted valid cells.");
        var map = new double?[w * h];
        var source = new double?[w * h];
        int Index(Coordinate2D point) => (h - 1 - (int)Math.Floor(point.Y - y)) * w + (int)Math.Floor(point.X - x);
        var cropped = clip.Grid;
        for (int r = 0; r < cropped.RowCount; r++)
            for (int c = 0; c < cropped.ColumnCount; c++)
                source[Index(cropped.GetCellCenter(r, c))] = cropped.GetElevation(r, c);
        foreach (var m in report.Measurements) map[Index(cropped.GetCellCenter(m.Row, m.Column))] = m.SignedResidual;
        var legal = run.TerrainExtentPlan!.LegalLocalBoundary;
        File.WriteAllBytes(output + ".solidground.json", bundle.DocumentBytes.Span);
        File.WriteAllBytes(output + ".points.csv", bundle.PointsBytes.Span);
        File.WriteAllText(output + ".profile", JsonSerializer.Serialize(new { boundary, legal, w, h, origin.Z }));
        object Stats(TerrainErrorReport a) => new { measured = a.ComparedCellCount, gaps = a.UncoveredCellCount,
            max = a.WorstCell is null ? (double?)null : a.MaximumAbsoluteResidual,
            rms = a.WorstCell is null ? (double?)null : a.RootMeanSquareResidual, p95 = a.AbsoluteP95, bias = a.MeanSignedResidual };
        var full = clip.RetainedElevationCount > 1600 ? await Process(15000) : run;
        var standardBundle = TerrainExportBundleRenderer.Render(full.Payload, code);
        File.WriteAllBytes(output + ".standard.solidground.json", standardBundle.DocumentBytes.Span);
        File.WriteAllBytes(output + ".standard.points.csv", standardBundle.PointsBytes.Span);
        var control = ReferenceEquals(full, run) ? report : TerrainErrorAnalyzer.Analyze(clip,
            full.Payload.Samples.Select(a => new TerrainSample(frame.ToSource(a.Position))), outline, stations, frame, LengthUnit.Meter);
        File.WriteAllText(output + ".json", JsonSerializer.Serialize(new {
            code, state = j.GetProperty("state").GetString(), w, h, source, map, epsg,
            outline = shell.Coordinates.Select(p => new[] { p.X - x, h - (p.Y - y) }),
            area = region.Area, perimeter = region.Geometry.Length, lowPs = j.GetProperty("source").GetProperty("LowPS").GetDouble(),
            valid = clip.RetainedElevationCount, missing = clip.NoDataCellsInsideRegion,
            excluded = w * h - clip.IncludedCellCount, points = retained.Count, ms,
            minimum = source.Min(), maximum = source.Max(), reduced = Stats(report), standard = Stats(control),
            standardPoints = full.Payload.Samples.Count, inputHash = Convert.ToHexString(SHA256.HashData(bytes)),
            digest = Convert.ToHexString(SHA256.HashData(bundle.PointsBytes.Span)) }));
    }

    private static double? GetNullableDouble(this JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetDouble();
}
