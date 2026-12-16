using Autodesk.Revit.DB;
using SolidGround.Core.Exports;
using SolidGround.Core.SiteAnalysis;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;
using System.Text.Json;
using Application = Autodesk.Revit.ApplicationServices.Application;
using N = NetTopologySuite.Geometries;

namespace SolidGround.Revit.Elements;

internal static partial class SiteDrawing
{
    private static string AnalysisFamily => Path.Combine(Path.GetDirectoryName(TemplatePath)!, "SolidGround - Analysis 17 x 11.rfa");

    internal static void EnsureAnalysisFamily(Application app)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AnalysisFamily)!);
        if (!File.Exists(AnalysisFamily)) BuildTitleBlock(app, AnalysisFamily, true);
    }

    private sealed record Analysis(N.Geometry Lot, SlopeMap Slope, FloodScreen? Flood, LengthUnit Unit,
        string Crs, int Scale, List<BoundaryRun> Runs);

    private static Analysis Analyze(LocalBoundary boundary, LocalCoordinateFrame frame, ElevationGrid grid, bool flood, string? directory)
    {
        var unit = frame.OutputUnit == LengthUnit.InternationalFoot ? frame.OutputUnit : LengthUnit.UsSurveyFoot;
        double local = LengthConverter.Convert(1, frame.OutputUnit, unit);
        double factor = LengthConverter.Convert(1, grid.HorizontalReference.Unit.LinearUnit!.Value, unit);
        var origin = new N.Coordinate(frame.Origin.X, frame.Origin.Y);
        var factory = new N.GeometryFactory();
        N.LinearRing Ring(LocalBoundaryRing ring) => factory.CreateLinearRing(ring.Vertices.Append(ring.Vertices[0])
            .Select(p => new N.Coordinate(p.X * local, p.Y * local)).ToArray());
        var lot = factory.CreateMultiPolygon(boundary.Polygons.Select(p =>
            factory.CreatePolygon(Ring(p.Shell), p.Holes.Select(Ring).ToArray())).ToArray());
        string crs = frame.ProjectedHorizontalReference.CoordinateReferenceSystem;
        var extent = lot.EnvelopeInternal;
        int scale = Fit(Math.Max(extent.Width / 8, extent.Height / 6.75) * 12) / 12;
        var runs = new List<BoundaryRun>();
        foreach (N.Polygon polygon in lot.Geometries)
        foreach (var ring in polygon.InteriorRings.Prepend(polygon.ExteriorRing))
        foreach (var run in BoundaryRuns.Describe(ring.Coordinates, scale))
            runs.Add(run with { Key = $"{run.Key[0]}{runs.Count(r => r.Key[0] == run.Key[0]) + 1}" });
        var slope = SlopeMap.Calculate(grid, lot, origin, unit);
        FloodScreen? screen = null;
        if (flood)
            screen = crs.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) && int.TryParse(crs[5..], out int epsg)
                ? FloodScreen.FetchAsync(lot, epsg, origin, factor).GetAwaiter().GetResult()
                : FloodScreen.Missing(lot, "EPSG code unavailable");
        if (directory != null)
        {
            var report = new
            {
                crs, unit = unit.ToString(), area = lot.Area,
                runs = runs.Select(r => new { r.Key, r.Length, r.Bearing, r.Chord, r.Radius, r.Sweep, r.Deviation, r.TangentError,
                    vertices = r.Points.Select(p => new[] { p.X, p.Y }) }),
                slopeAreas = slope.Bands.Select(g => g.Area), slope.PitchX, slope.PitchY,
                flood = screen == null ? null : new { FloodScreen.Source, FloodScreen.Service, screen.Status, screen.Checked,
                    screen.Panels, screen.Revisions, screen.Amendments, screen.Unmapped,
                    zones = screen.Zones.Select(z => new { z.Name, z.Area.Area }) }
            };
            File.WriteAllText(Path.Combine(directory, "Site.analysis.json"), JsonSerializer.Serialize(report));
        }
        return new(lot, slope, screen, unit, crs, scale, runs);
    }

    private static IEnumerable<N.Polygon> Parts(N.Geometry area)
    {
        if (area.IsEmpty) yield break;
        if (area is N.Polygon polygon) yield return polygon;
        else if (area is N.GeometryCollection collection)
            foreach (var item in collection.Geometries)
            foreach (var part in Parts(item)) yield return part;
    }

    private static string[] DrawAnalysis(Document doc, Analysis data, string number, string source)
    {
        if (!doc.LoadFamily(AnalysisFamily, out var family)) throw new InvalidOperationException("Analysis title block unavailable.");
        var symbol = family.GetFamilySymbolIds().Single();
        var drafting = Collect<ViewFamilyType>(doc).First(v => v.ViewFamily == ViewFamily.Drafting).Id;
        var styles = Collect<TextNoteType>(doc).ToDictionary(t => t.Name, t => t.Id);
        var normal = styles["SG - Note"]; var bold = styles["SG - Heading"]; var title = styles["SG - Title"];
        var white = styles["SG - White"];
        var notes = new List<string>();
        var lot = data.Lot;
        var center = lot.EnvelopeInternal.Centre;
        double scale = data.Scale;
        var fills = new Dictionary<string, ElementId>();
        var invisible = FilledRegion.GetValidLineStyleIdsForFilledRegion(doc).First(id =>
            doc.GetElement(id).Name.Contains("Invisible", StringComparison.OrdinalIgnoreCase));
        var solid = Collect<FillPatternElement>(doc).First(f => f.GetFillPattern().IsSolidFill).Id;
        Color[] palette = [new(172,211,199), new(206,222,179), new(239,223,159), new(234,176,116), new(200,105,70), new(210,210,210)];
        var inkColor = new Color(19,62,61);
        var orange = new Color(204,71,30);
        var precision = new N.PrecisionModel(100);
        XYZ Point(N.Coordinate p) => new(p.X - center.X, p.Y - center.Y, 0);
        var pages = data.Runs.Chunk(8).ToArray();
        for (int i = 0; i < pages.Length; i++)
            Page(i == 0 ? "D" : "D" + (i + 1), "Property dimensions", "ESTIMATED GRID DIMENSIONS", pages[i]);
        Page("S", "Slope analysis", "PERCENT GRADE", null);
        if (data.Flood != null) Page("F", "Flood zone screening", "EFFECTIVE FLOOD ZONES", null);
        return notes.ToArray();

        void Page(string suffix, string name, string heading, BoundaryRun[]? runs)
        {
            var sheet = ViewSheet.Create(doc, symbol);
            sheet.SheetNumber = number + "-" + suffix;
            sheet.Name = name;
            var view = ViewDrafting.Create(doc, drafting);
            view.Name = sheet.SheetNumber + " " + name;
            view.Scale = data.Scale * 12;
            var ink = new SheetInk(doc, sheet, normal);
            ink.Note(.64, 10.23, name, white);
            ink.Note(16.33, 10.23, sheet.SheetNumber, white, right: true);
            ink.Note(.64, 9.46, "01   |   " + heading, bold);
            ink.Note(11.1, 1.42, "GRID NORTH   |   " + data.Crs, bold, right: true);
            ink.Note(.65, .69, suffix == "F" ? $"{FloodScreen.Source}   |   {data.Flood!.Checked:MMM d, yyyy} UTC" :
                source.Length <= 85 ? source : "See embedded terrain provenance for source details.");
            ink.Note(11.77, 1.43, suffix == "S" ? "SLOPE   |   Source grid at creation" : "SOURCE   |   Original parcel at creation", bold);
            notes.Add(ink.Ids[^1]);
            ink.Rule(.75, 1.65, 1.75, 1.65, weight: 9);
            ink.Rule(1.75, 1.65, 2.75, 1.65, weight: 2);
            for (int i = 0; i <= 2; i++)
            {
                ink.Rule(.75 + i, 1.58, .75 + i, 1.73);
                ink.Note(.75 + i, 1.4, $"{i * scale:0}", normal, true);
            }
            ink.Note(3.1, 1.65, $"1 in = {scale:0} ft", bold);
            ink.Note(3.1, 1.4, data.Unit == LengthUnit.UsSurveyFoot ? "U.S. survey ft" : "International ft");

            void Stroke(XYZ a, XYZ b, Color color, int weight)
            {
                var curve = doc.Create.NewDetailCurve(view, Line.CreateBound(a, b));
                view.SetElementOverrides(curve.Id, new OverrideGraphicSettings().SetProjectionLineColor(color).SetProjectionLineWeight(weight));
            }
            void Swatch(double y, Color color)
            {
                ink.Rule(11.83, y, 11.98, y);
                var sample = doc.GetElement(ink.Ids[^1]);
                sheet.SetElementOverrides(sample.Id, new OverrideGraphicSettings().SetProjectionLineColor(color).SetProjectionLineWeight(12));
            }
            void Paint(N.Geometry area, Color color)
            {
                if (area.IsEmpty || area.Area == 0) return;
                string key = $"SG - Analysis {color.Red}-{color.Green}-{color.Blue}";
                if (!fills.TryGetValue(key, out var id))
                {
                    var type = (FilledRegionType)Collect<FilledRegionType>(doc).First().Duplicate(key);
                    type.ForegroundPatternId = solid;
                    type.ForegroundPatternColor = color;
                    type.BackgroundPatternId = ElementId.InvalidElementId;
                    fills[key] = id = type.Id;
                }
                // Snap only the display rings above Revit's short-curve tolerance.
                var display = NetTopologySuite.Precision.GeometryPrecisionReducer.Reduce(area, precision);
                foreach (var polygon in Parts(display)) Fill(polygon);
                void Fill(N.Polygon polygon)
                {
                    var loops = new List<CurveLoop>();
                    foreach (var ring in polygon.InteriorRings.Prepend(polygon.ExteriorRing))
                    {
                        var loop = new CurveLoop();
                        var pts = ring.Coordinates;
                        for (int i = 1; i < pts.Length; i++) loop.Append(Line.CreateBound(Point(pts[i - 1]), Point(pts[i])));
                        loops.Add(loop);
                    }
                    FilledRegion region;
                    try { region = FilledRegion.Create(doc, id, view.Id, loops); }
                    catch (Autodesk.Revit.Exceptions.ArgumentException) when (polygon.NumPoints > 4)
                    {
                        // Revit rejects a hole touching its shell at one grid corner.
                        var box = polygon.EnvelopeInternal;
                        double split = Math.Round(box.Centre.Y, 2);
                        if (split <= box.MinY || split >= box.MaxY) throw;
                        foreach (var range in new[] { (box.MinY, split), (split, box.MaxY) })
                        {
                            var clip = polygon.Factory.ToGeometry(new N.Envelope(box.MinX, box.MaxX, range.Item1, range.Item2));
                            var piece = NetTopologySuite.Precision.GeometryPrecisionReducer.Reduce(polygon.Intersection(clip), precision);
                            foreach (var part in Parts(piece)) Fill(part);
                        }
                        return;
                    }
                    region.SetLineStyleId(invisible);
                }
            }
            void Row(double y, string label, string value)
            {
                ink.Note(11.77, y, label, bold);
                ink.Note(16.32, y, value, bold, right: true);
            }
            if (runs != null)
            {
                Paint(lot, new Color(215,232,220));
                Row(9.46, "02   |   MAPPED RUNS", $"{data.Runs.Count} total");
                double y = 8.94;
                foreach (var run in runs)
                {
                    string kind = run.Key[0] switch { 'C' => "Estimated arc", 'R' => "Irregular", _ => run.Bearing };
                    Row(y, run.Key + "    " + kind, run.Length < 1 ? "<1 ft" : $"{run.Length:N0} ft");
                    y -= .34;
                    if (run.Key[0] == 'C')
                    {
                        ink.Note(11.77, y, $"Radius {run.Radius:N0} ft   |   Chord {run.Chord:N0} ft   {run.Bearing}");
                        y -= .34;
                    }
                }
                if (y > 4.9 && runs.FirstOrDefault(r => r.Key[0] == 'C') is { } arc)
                {
                    ink.Rule(11.77, 4.67, 16.32, 4.67);
                    ink.Note(11.77, 4.27, arc.Key + "   |   FITTED CURVE", bold);
                    ink.Note(11.77, 3.86, $"{Math.Abs(arc.Sweep):N0}°   |   {(arc.Sweep < 0 ? "Right" : "Left")}   |   Maximum gap {arc.Deviation:F2} ft");
                    ink.Note(11.77, 3.45, "Gap compares the curve with mapped chords.");
                }
                ink.Note(11.77, 2.6, "Irregular lengths follow mapped segments.");
                ink.Note(11.77, 2.27, "Fitted arcs are estimates. Verify with a survey.");
            }
            else if (suffix == "S")
            {
                string[] labels = ["Under 5%", "5 to <10%", "10 to <20%", "20 to <35%", "35% and up", "Missing support"];
                ink.Note(11.77, 9.46, "02   |   HORIZONTAL SITE AREA", bold);
                ink.Note(11.77, 8.95, $"{lot.Area:N0} sq ft", title);
                for (int i = 0; i < labels.Length; i++)
                {
                    var band = data.Slope.Bands[i];
                    Paint(band, palette[i]);
                    double y = 8.28 - i * .72;
                    Swatch(y, palette[i]);
                    ink.Note(12.15, y, labels[i], bold);
                    ink.Note(16.32, y, $"{band.Area:N0} sq ft   |   {band.Area / lot.Area:P1}", bold, right: true);
                }
                foreach (var arrow in data.Slope.Arrows)
                {
                    var p = Point(arrow.Point);
                    var d = new XYZ(Math.Cos(arrow.Angle), Math.Sin(arrow.Angle), 0);
                    var tip = p + d * (.12 * scale);
                    Stroke(p - d * (.12 * scale), tip, inkColor, 3);
                    foreach (int sign in new[] { -1, 1 })
                        Stroke(tip, tip - d * (.07 * scale) + new XYZ(-d.Y, d.X, 0) * (.05 * scale * sign), inkColor, 3);
                }
                ink.Note(11.77, 3.8, "Arrows indicate local downhill direction.", bold);
                ink.Note(11.77, 3.4, $"3 × 3 cells   |   {data.Slope.PitchX:F2} × {data.Slope.PitchY:F2} ft each");
                ink.Note(11.77, 3, "10% grade means 1 ft of rise over 10 ft of run.");
                ink.Note(11.77, 2.6, "Field-check drainage and critical grades.");
            }
            else if (data.Flood is { } flood)
            {
                ink.Note(11.77, 9.46, "02   |   MAPPED OVERLAP", bold);
                ink.Note(11.77, 8.97, $"{lot.Area:N0} sq ft", title);
                double y = 8.44;
                foreach (var zone in flood.Zones)
                {
                    var color = zone.Name.StartsWith('X') ? new Color(223,230,218) :
                        zone.Name.StartsWith('D') ? palette[5] : new Color(142,202,221);
                    Paint(zone.Area, color);
                    if (zone.Area.Area > 0 && (zone.Name.StartsWith('A') || zone.Name.StartsWith('V')))
                    {
                        var box = lot.EnvelopeInternal;
                        for (double x = box.MinX - box.Height; x < box.MaxX; x += .16 * scale)
                        {
                            var diagonal = lot.Factory.CreateLineString([new(x, box.MinY), new(x + box.Height, box.MaxY)]);
                            var clipped = zone.Area.Intersection(diagonal);
                            for (int j = 0; j < clipped.NumGeometries; j++)
                                if (clipped.GetGeometryN(j) is N.LineString part && part.Length > .01 * scale)
                                    Stroke(Point(part.StartPoint.Coordinate), Point(part.EndPoint.Coordinate), new Color(55,124,149), 1);
                        }
                    }
                    if (y < 5.8) continue;
                    Swatch(y, color);
                    ink.Note(12.15, y, "Zone " + zone.Name.Split(' ')[0], bold);
                    ink.Note(16.32, y, zone.Area.Area == 0 ? "Touch only" : $"{zone.Area.Area:N0} sq ft   |   {zone.Area.Area / lot.Area:P1}", bold, right: true);
                    y -= .48;
                }
                if (flood.Zones.Count == 0)
                {
                    ink.Note(11.77, 7.8, "Coverage unknown", title);
                    ink.Note(11.77, 7.32, "A blank map does not establish low risk.");
                }
                else if (flood.Zones.Count <= 3)
                {
                    ink.Note(11.77, 6.66, flood.Zones.Any(z => z.Name == "D") ?
                        "Zone D indicates undetermined flood hazard." : "Hatching shows mapped A and V zones.");
                    ink.Note(11.77, 6.29, flood.Zones.Any(z => z.Name.Contains("MINIMAL FLOOD HAZARD", StringComparison.Ordinal)) ?
                        "Minimal mapped hazard does not mean no risk." : "Verify the zone and subtype on the panel.");
                }
                ink.Note(11.77, 5.45, flood.Status, bold);
                Row(5.06, "Coverage unverified", $"{flood.Unmapped:N0} sq ft");
                ink.Note(11.77, 4.62, "03   |   EFFECTIVE PANELS", bold);
                ink.Note(11.77, 4.21, flood.Panels.Length == 0 ? "Panel not verified" : string.Join("\n", flood.Panels.Take(2)));
                if (flood.Zones.Count > 0) ink.Note(11.77, 3.36, $"Mapped revisions {flood.Revisions}   |   Amendment points {flood.Amendments}");
                ink.Note(11.77, 2.87, "Confirm revisions and local requirements.");
                ink.Note(11.77, 2.5, "No flood elevation inferred from terrain.");
                ink.Note(11.77, 2.13, "Preliminary screening only.", bold);
            }
            foreach (var polygon in Parts(lot))
            foreach (var ring in polygon.InteriorRings.Prepend(polygon.ExteriorRing))
            {
                var pts = ring.Coordinates;
                for (int i = 1; i < pts.Length; i++) Stroke(Point(pts[i - 1]), Point(pts[i]), orange, 8);
            }
            doc.Regenerate();
            var port = Viewport.Create(doc, sheet.Id, view.Id, Paper(5.94, 5.6));
            doc.GetElement(port.GetTypeId()).get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0);
            var keys = new List<(string Key, XYZ Anchor, int Side)>();
            if (runs != null)
            {
                foreach (var run in runs)
                {
                    var index = new NetTopologySuite.LinearReferencing.LengthIndexedLine(lot.Factory.CreateLineString(run.Points));
                    var p = index.ExtractPoint(index.EndIndex / 2);
                    double Crossing(int sign) => lot.Intersection(lot.Factory.CreateLineString(
                        [p, new N.Coordinate(p.X + sign * (lot.EnvelopeInternal.Width + 1), p.Y)])).Length;
                    keys.Add((run.Key, Point(p), Crossing(-1) <= Crossing(1) ? -1 : 1));
                }
            }
            else if (suffix == "F" && data.Flood != null)
            {
                foreach (var zone in data.Flood.Zones.Where(z => z.Area.Area > 0).Take(6))
                {
                    var p = Point(Parts(zone.Area).MaxBy(area => area.Area)!.InteriorPoint.Coordinate);
                    keys.Add(("Zone " + zone.Name.Split(' ')[0], p, p.X < 0 ? -1 : 1));
                }
            }
            foreach (var side in keys.GroupBy(k => k.Side))
            {
                double last = 2;
                int remaining = side.Count();
                foreach (var key in side.OrderBy(k => k.Anchor.Y))
                {
                    var p = key.Anchor;
                    double y = Math.Clamp(5.6 + p.Y / scale, last + .34, 8.95 - .34 * --remaining);
                    last = y;
                    double x = 5.94 + side.Key * Math.Min(4.67, lot.EnvelopeInternal.Width / (2 * scale) + 1.08);
                    ink.Rule(5.94 + p.X / scale, 5.6 + p.Y / scale, x - side.Key * (runs == null ? .44 : .24), y);
                    ink.Note(x, y, key.Key, bold, true);
                }
            }
        }
    }
}
