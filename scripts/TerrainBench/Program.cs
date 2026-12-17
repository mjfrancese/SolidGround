using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetTopologySuite.Geometries;
using SolidGround.Core.Accuracy;
using SolidGround.Core.Aois;
using SolidGround.Core.Clipping;
using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Provenance;
using SolidGround.Core.Rasters;
using SolidGround.Core.Simplification;
using SolidGround.Core.Sources;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["national"])
{
    await NationalStudy.Run();
    return;
}
if (args is ["methods", var variantList, var budgetList])
{
    await MethodStudy.Run(variantList.Split(','), [.. budgetList.Split(',').Select(b => int.Parse(b, CultureInfo.InvariantCulture))]);
    return;
}
if (args is ["timing", var size, var cap])
{
    await TimingStudy.Run(int.Parse(size, CultureInfo.InvariantCulture), int.Parse(cap, CultureInfo.InvariantCulture));
    return;
}
if (args is ["ambiguity", var siteDir, var resultDir])
{
    AmbiguityStudy.Run(siteDir, resultDir);
    return;
}
if (args is ["survey"] or ["candidates"])
{
    SurveyArchive.Run(args[0] == "candidates");
    return;
}
if (args is ["aoi", var aoiFirst, var aoiLast])
{
    await AoiStudy.Run(int.Parse(aoiFirst, CultureInfo.InvariantCulture), int.Parse(aoiLast, CultureInfo.InvariantCulture));
    return;
}
if (args is ["cut", var cutSite, var cutResults, var cutInput, var cutOutput])
{
    CutStudy.Run(cutSite, cutResults, cutInput, cutOutput);
    return;
}
if (args is ["field", var first, var last])
{
    await FieldStudy.Run(int.Parse(first, CultureInfo.InvariantCulture), int.Parse(last, CultureInfo.InvariantCulture));
    return;
}

string folder = "artifacts/lab";
Directory.CreateDirectory(folder);
string run = args.Length > 0 ? args[0] : "current";
if (run is not ("baseline" or "current")) throw new ArgumentException("Choose baseline or current.");
File.Copy("scripts/TerrainBench/dashboard.html", Path.Combine(folder, "dashboard.html"), true);
string output = Path.Combine(folder, run);
Directory.CreateDirectory(output);
string template = File.ReadAllText("tests/SolidGround.Tests/Fixtures/example-site-synthetic.prj");
List<object> results = [];
string[] names = ["Plane", "Rolling slope", "Ridge", "Swale", "Saddle", "Missing data", "Concave", "Islands"];
foreach (string name in names)
{
    double?[,] z = new double?[63, 64];
    for (int y = 0; y < 63; y++)
    {
        for (int x = 0; x < 64; x++)
        {
            double plane = 183 + 0.06 * x - 0.035 * y;
            double peak = 2 * Math.Exp(-Math.Pow((x - 32) / 1.7, 2));
            z[y, x] = name switch
            {
                "Plane" => 180 + x / 8d - y / 16d,
                "Ridge" => plane + peak,
                "Swale" => plane - peak,
                "Saddle" => 183 + ((x - 32) * (x - 32) - (y - 31) * (y - 31)) / 256d,
                "Missing data" when x is >= 24 and < 39 && y is >= 21 and < 36 => null,
                _ => Math.Round(plane + 1.3 * Math.Sin(x / 8d) * Math.Cos(y / 12d), 3),
            };
        }
    }
    string? mask = name switch
    {
        "Concave" => "POLYGON ((0 0,64 0,64 42,45 42,45 63,0 63,0 0))",
        "Islands" => "MULTIPOLYGON (((0 0,29 0,29 63,0 63,0 0)),((35 0,64 0,64 63,35 63,35 0)))",
        _ => null,
    };
    var shape = mask == null ? null : new NetTopologySuite.IO.WKTReader().Read(mask);
    if (shape != null)
    {
        shape = NetTopologySuite.Geometries.Utilities.AffineTransformation.TranslationInstance(449674, 4604563).Transform(shape);
    }
    await Measure(name, "Synthetic", z, 449674, 4604563, 15, shape);
}
if (args.Length > 1)
{
    string dir = args[1];
    using var reader = File.OpenText(Path.Combine(dir, "reference.asc"));
    var reference = WellKnownTextReferenceParser.Parse(File.ReadAllText(Path.Combine(dir, "reference.prj")));
    var grid = AaiGridParser.Parse(reader, reference.Horizontal, new VerticalReference("NAVD88", LengthUnit.Meter));
    double?[,] values = new double?[grid.RowCount, grid.ColumnCount];
    for (int r = 0; r < grid.RowCount; r++)
        for (int c = 0; c < grid.ColumnCount; c++) values[r, c] = grid.GetElevation(r, c);
    var corner = grid.GetCellCenter(grid.RowCount - 1, 0);
    await Measure("Public reference", "Reference", values, corner.X - 0.5, corner.Y - 0.5, 15, null);
}
foreach (string file in Directory.GetFiles(folder, "tract-*.json").Order(StringComparer.Ordinal))
{
    using var document = JsonDocument.Parse(File.ReadAllBytes(file));
    var j = document.RootElement;
    int w = j.GetProperty("w").GetInt32(), h = j.GetProperty("h").GetInt32();
    var z = new double?[h, w];
    int index = 0;
    foreach (var value in j.GetProperty("z").EnumerateArray())
    {
        z[index / w, index % w] = value.ValueKind == JsonValueKind.Null ? null : value.GetDouble();
        index++;
    }
    Coordinate[] ring = [.. j.GetProperty("ring").EnumerateArray().Select(pt => new Coordinate(pt[0].GetDouble(), pt[1].GetDouble()))];
    await Measure(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(j.GetProperty("state").GetString()!.ToLowerInvariant()),
        "NPS tract", z, j.GetProperty("x").GetDouble(), j.GetProperty("y").GetDouble(),
        j.GetProperty("epsg").GetInt32() - 26900, new GeometryFactory().CreatePolygon(ring), j.GetProperty("source").GetProperty("LowPS").GetDouble());
}

async Task Measure(string name, string group, double?[,] values, double x, double y, int zone, Geometry? shape, double? lowPs = null)
{
    string wkt = template.Replace("15N", $"{zone}N", StringComparison.Ordinal)
        .Replace("26915", $"{26900 + zone}", StringComparison.Ordinal)
        .Replace("-93.0", $"{zone * 6 - 183}.0", StringComparison.Ordinal);
    var transform = ProjNetHorizontalCoordinateTransformFactory.Create(ProjNetHorizontalCoordinateTransformFactory.Wgs84WellKnownText, wkt);
    var horizontal = transform.Definition.TargetReference;
    var vertical = new VerticalReference("NAVD88", LengthUnit.Meter);
    ElevationGrid grid = new(horizontal, vertical, new Coordinate2D(x, y), 1, 1, GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, values);
    var clip = shape == null ? null : GridClipper.Clip(grid,
        ClipRegion.FromRegion(PolygonalRegion.FromGeometry(shape, horizontal), LinearDistance.Zero), new GridClipOptions { CropToRegionEnvelope = false });
    grid = clip?.Grid ?? grid;
    int valid = ElevationStatistics.CountValidCells(grid);
    int excluded = clip?.ExcludedCellCount ?? 0;
    int missing = values.Length - valid - excluded;
    int w = grid.ColumnCount, h = grid.RowCount;
    bool Valid(int r, int c) => r >= 0 && r < h && c >= 0 && c < w && grid.GetElevation(r, c) != null;
    bool Edge(int r, int c) => !Valid(r - 1, c) || !Valid(r + 1, c) || !Valid(r, c - 1) || !Valid(r, c + 1);
    double?[] source = new double?[w * h];
    int edgeCount = 0;
    for (int r = 0; r < h; r++)
        for (int c = 0; c < w; c++)
        {
            source[r * w + c] = grid.GetElevation(r, c);
            if (Valid(r, c) && Edge(r, c)) edgeCount++;
        }
    string key = name.Replace(" ", "", StringComparison.Ordinal);
    var outlines = shape == null ? null : Enumerable.Range(0, shape.NumGeometries)
        .Select(part => shape.GetGeometryN(part).Coordinates.Select(p => new[] { p.X - x, h - (p.Y - y) }));
    Save(key, new { w, h, source, outlines });
    int[] budgets = group switch
    {
        "Reference" => [4000, 8000, 15000],
        "NPS tract" => [1600],
        _ => [800, 1600, 2400, 3200],
    };
    foreach (int budget in budgets.Append(valid).Distinct())
    {
        foreach (var method in new[] { SimplificationMethod.CurvatureAware, SimplificationMethod.UniformSampler })
        {
            if (budget == valid && method == SimplificationMethod.UniformSampler && name != "Rolling slope") continue;
            var request = new SimplificationRequest(budget, method);
            var clock = Stopwatch.StartNew();
            var simplified = await new GridTerrainSimplifier().SimplifyAsync(grid, request);
            clock.Stop();
            var unit = budget switch { 800 => LengthUnit.InternationalFoot, 1600 => LengthUnit.UsSurveyFoot, _ => LengthUnit.Meter };
            var frame = new LocalCoordinateFrame(new Coordinate3D(x, y, 100), horizontal, vertical, unit);
            TerrainExportBundle Export(SimplificationResult result) => TerrainExportBundleRenderer.Render(
                TerrainExportPayloadAssembler.Assemble(new ElevationSourceMetadata(group == "NPS tract" ? "USGS 3DEP / NPS Land Resources Division" : group, key),
                    transform.Definition, vertical, new ReferenceOrigins(ReferenceOrigin.Operator, ReferenceOrigin.Operator), frame, grid, result), key);
            var bundle = Export(simplified);
            var read = TerrainExportBundleReader.Read(bundle.DocumentBytes.Span, bundle.PointsBytes.Span);
            var origin = read.Provenance.LocalFrame.Origin;
            double scale = read.Provenance.LocalFrame.OutputUnit switch { LengthUnit.InternationalFoot => 0.3048, LengthUnit.UsSurveyFoot => 1200d / 3937, _ => 1 };
            int i = 0;
            foreach (string line in Encoding.UTF8.GetString(bundle.PointsBytes.Span).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = simplified.RetainedSamples[i++].Position;
                string[] a = line.Split(',');
                if (Math.Abs(double.Parse(a[0], CultureInfo.InvariantCulture) * scale + origin.X - p.X) > 1e-8 ||
                    Math.Abs(double.Parse(a[1], CultureInfo.InvariantCulture) * scale + origin.Y - p.Y) > 1e-8 ||
                    Math.Abs(double.Parse(a[2], CultureInfo.InvariantCulture) * scale + origin.Elevation - p.Elevation) > 1e-8)
                    throw new InvalidDataException("Export round trip failed.");
            }
            if (i != Math.Min(valid, budget)) throw new InvalidDataException("Point count mismatch.");
            var repeat = Export(await new GridTerrainSimplifier().SimplifyAsync(grid, request));
            if (!bundle.DocumentBytes.Span.SequenceEqual(repeat.DocumentBytes.Span) || !bundle.PointsBytes.Span.SequenceEqual(repeat.PointsBytes.Span))
                throw new InvalidDataException("Repeated output differed.");
            var report = TerrainErrorAnalyzer.Analyze(grid, simplified.RetainedSamples, LengthUnit.Meter);
            if (report.ComparedCellCount + report.UncoveredCellCount != valid) throw new InvalidDataException("Unaccounted cells.");
            var errors = new double?[w * h];
            foreach (var m in report.Measurements) errors[m.Row * w + m.Column] = m.SignedResidual;
            var edge = report.Measurements.Where(m => Edge(m.Row, m.Column)).ToArray();
            var inner = report.Measurements.Where(m => !Edge(m.Row, m.Column)).ToArray();
            string mode = budget == valid && method == SimplificationMethod.CurvatureAware ? "Control" :
                method == SimplificationMethod.CurvatureAware ? "Terrain" : "Uniform";
            string detail = key + mode + budget;
            Save(detail, new { errors });
            results.Add(new { name, group, key, mode, budget, detail, valid, excluded, missing, points = i,
                compared = report.ComparedCellCount, gaps = report.UncoveredCellCount,
                max = report.WorstCell is null ? (double?)null : report.MaximumAbsoluteResidual,
                rms = report.WorstCell is null ? (double?)null : report.RootMeanSquareResidual,
                p95 = report.AbsoluteP95, bias = report.MeanSignedResidual, worst = report.WorstCell,
                edgeMax = edge.Max(m => (double?)Math.Abs(m.SignedResidual)), innerMax = inner.Max(m => (double?)Math.Abs(m.SignedResidual)),
                edgeGaps = edgeCount - edge.Length, innerGaps = valid - edgeCount - inner.Length,
                center = errors[(h / 2) * w + w / 2], lowPs, ms = clock.Elapsed.TotalMilliseconds,
                digest = Convert.ToHexString(SHA256.HashData(bundle.PointsBytes.Span)) });
            Save("results", results);
            Console.WriteLine($"{name} {budget} {mode}: {report.UncoveredCellCount} gaps, {report.MaximumAbsoluteResidual * 100:F3} cm");
        }
    }
}

void Save(string key, object data)
{
    string path = Path.Combine(output, key + ".js");
    File.WriteAllText(path + ".tmp", $"receive('{run}','{key}',{JsonSerializer.Serialize(data)});");
    File.Move(path + ".tmp", path, true);
}
