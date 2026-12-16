using Autodesk.Revit.DB;
using SolidGround.Core.Exports;
using SolidGround.Core.Provenance;
using SolidGround.Core.Units;
using SolidGround.Revit.Geometry;
using SolidGround.Revit.Provenance;
using SolidGround.Revit.Transactions;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace SolidGround.Revit.Elements;

/// <summary>Creates a separate, local-coordinate site document. Never modifies the source project.</summary>
internal static class SiteDrawing
{
    internal sealed record Result(ViewSheet Sheet, Toposolid Terrain, PropertyLine Property, int Scale,
        int IsoScale, double Interval, int Labels, double Width, double Height, double IsoWidth, double IsoHeight,
        double ScaleError, IReadOnlyList<string> Warnings);

    private static double Feet(double meters) => RevitUnitConversion.ToInternal(meters, LengthUnit.Meter);
    private static XYZ Paper(double x, double y) => new(x / 12, y / 12, 0);

    private static readonly double[] Rises = [.24, .43, .65, .9, 1.2];
    private static readonly double[] Runs = [.83, 1.16, 1.55, 2.1, 2.8, 3.6, 4.7, 5.8];
    private static readonly int[] FeetPerInch = [5, 10, 15, 20, 25, 30, 40, 50, 60, 80, 100, 150, 200, 250, 300, 400, 500, 600, 800, 1000];
    private static int Fit(double ratio) => 12 * FeetPerInch.First(s => 12 * s >= ratio);


    internal static string TemplatePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SolidGround", "Revit", "SolidGround Site Plan.rte");

    private sealed record Layout(ViewPlan Plan, View3D Iso, ViewSheet Sheet,
        ElementId Regular, ElementId Bold, ElementId Title);

    private static IEnumerable<T> Collect<T>(Document doc) where T : Element =>
        new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<T>();

    private sealed class SheetInk(Document doc, ViewSheet sheet, ElementId regular)
    {
        internal void Note(double x, double y, string value, ElementId? style = null, bool center = false)
        {
            using var options = new TextNoteOptions(style ?? regular) { VerticalAlignment = VerticalTextAlignment.Middle };
            if (center) options.HorizontalAlignment = HorizontalTextAlignment.Center;
            TextNote.Create(doc, sheet.Id, Paper(x, y), value, options);
        }
        internal void Rule(double x, double y, double u, double v)
        {
            var line = Line.CreateBound(Paper(x, y), Paper(u, v));
            doc.Create.NewDetailCurve(sheet, line);
        }
    }

    private static Layout CreateLayout(Document doc, Level level, string number)
    {
        var major = new ElementId(BuiltInCategory.OST_ToposolidContours);
        var minor = new ElementId(BuiltInCategory.OST_ToposolidSecondaryContours);
        var views = Collect<ViewFamilyType>(doc).ToList();
        var plan = ViewPlan.Create(doc, views.First(t => t.ViewFamily == ViewFamily.FloorPlan).Id, level.Id);
        var iso = View3D.CreateIsometric(doc, views.First(t => t.ViewFamily == ViewFamily.ThreeDimensional).Id);
        plan.Name = "Site - Existing terrain";
        iso.Name = "Site - Landform";
        foreach (View view in new View[] { plan, iso })
        {
            view.ViewTemplateId = ElementId.InvalidElementId;
            foreach (var bic in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids,
                BuiltInCategory.OST_SectionBox, BuiltInCategory.OST_ProjectBasePoint, BuiltInCategory.OST_SharedBasePoint,
                BuiltInCategory.OST_Viewers, BuiltInCategory.OST_ElevationMarks, BuiltInCategory.OST_ToposolidFoldingLines,
                BuiltInCategory.OST_ToposolidSplitLines })
            {
                var id = new ElementId(bic);
                if (view.CanCategoryBeHidden(id)) view.SetCategoryHidden(id, true);
            }
        }
        plan.DisplayStyle = DisplayStyle.HLR;
        iso.DisplayStyle = DisplayStyle.Shading;
        static OverrideGraphicSettings Pen(byte gray, int weight) => new OverrideGraphicSettings()
            .SetProjectionLineColor(new Color(gray, gray, gray)).SetProjectionLineWeight(weight);
        plan.SetCategoryOverrides(major, Pen(60, 3));
        plan.SetCategoryOverrides(minor, Pen(142, 1));
        iso.SetCategoryOverrides(major, Pen(64, 2));
        iso.SetCategoryOverrides(minor, Pen(126, 1));
        var sheet = ViewSheet.Create(doc, ElementId.InvalidElementId);
        sheet.SheetNumber = number;
        sheet.Name = "Existing terrain";
        var baseText = (TextNoteType)doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType));
        ElementId Style(string name, double size, bool bold)
        {
            var style = baseText.Duplicate(name);
            style.get_Parameter(BuiltInParameter.TEXT_FONT).Set("Arial");
            style.get_Parameter(BuiltInParameter.TEXT_SIZE).Set(size / 12);
            style.get_Parameter(BuiltInParameter.TEXT_STYLE_BOLD).Set(bold ? 1 : 0);
            return style.Id;
        }
        var regular = Style("SG - Note", .09, false);
        var bold = Style("SG - Heading", .115, true);
        var title = Style("SG - Title", .20, true);
        var ink = new SheetInk(doc, sheet, regular);
        ink.Rule(.36, .36, 16.64, .36);
        ink.Rule(16.64, .36, 16.64, 10.64);
        ink.Rule(16.64, 10.64, .36, 10.64);
        ink.Rule(.36, 10.64, .36, .36);
        ink.Rule(.36, 1.32, 16.64, 1.32);
        ink.Rule(11.46, .36, 11.46, 10.64);
        ink.Rule(11.46, 6.28, 16.64, 6.28);
        ink.Rule(11.46, 3.92, 16.64, 3.92);
        ink.Note(.61, 10.35, "01    /    TERRAIN PLAN", bold);
        ink.Note(11.74, 10.35, "02    /    LANDFORM", bold);
        ink.Note(11.74, 5.98, "SITE DATA", bold);
        ink.Note(11.74, 3.60, "READING THE PLAN", bold);
        ink.Note(11.74, 3.22, "Heavy outline     Mapped property line");
        ink.Note(11.74, 2.62, "HI / LO               Retained spot heights");
        ink.Note(11.74, 2.17, "Site form only. Verify critical heights on site.");
        ink.Note(11.74, 1.85, "Not a survey or a grading plan.");
        ink.Note(.62, .91, "EXISTING TERRAIN", title);
        ink.Note(.62, .56, "SOLIDGROUND    /    SITE REVIEW");
        ink.Note(5.0, .96, "SOURCE    /    LOCAL GRID", bold);
        return new(plan, iso, sheet, regular, bold, title);
    }

    internal static void PrepareTemplate(Document doc)
    {
        using var tx = new Transaction(doc, "Set up SolidGround site standards");
        tx.Start();
        var units = doc.GetUnits();
        units.SetFormatOptions(SpecTypeId.Length, new FormatOptions(UnitTypeId.Feet) { Accuracy = .01 });
        doc.SetUnits(units);
        var level = Collect<Level>(doc).FirstOrDefault(l => Math.Abs(l.ProjectElevation) < 1e-8) ?? Level.Create(doc, 0);
        var layout = CreateLayout(doc, level, "SG-01");
        layout.Plan.Scale = 240;
        layout.Iso.Scale = 480;
        layout.Plan.CreateViewTemplate().Name = "SG - Terrain plan";
        layout.Iso.CreateViewTemplate().Name = "SG - Landform";
        foreach (string name in new[] { "Site - Site plan", "Site - Aerial context" })
        {
            var view = (ViewPlan)doc.GetElement(layout.Plan.Duplicate(ViewDuplicateOption.Duplicate));
            view.Name = name;
            if (name.EndsWith("context", StringComparison.Ordinal))
                view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Toposolid), true);
        }
        if (tx.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Could not prepare the site template.");
    }

    private static Layout ReadLayout(Document doc)
    {
        var sheet = Collect<ViewSheet>(doc).Single(v => v.SheetNumber == "SG-01");
        var plan = Collect<ViewPlan>(doc).Single(v => v.Name == "Site - Existing terrain");
        var iso = Collect<View3D>(doc).Single(v => v.Name == "Site - Landform");
        ElementId Style(string name) => Collect<TextNoteType>(doc).Single(t => t.Name == name).Id;
        return new(plan, iso, sheet, Style("SG - Note"), Style("SG - Heading"), Style("SG - Title"));
    }

    internal static Document NewDrawing(Application app, string? template) =>
        template is null ? app.NewProjectDocument(UnitSystem.Imperial) : app.NewProjectDocument(template);

    internal static IReadOnlyList<string> Share(Application app, TerrainExportPayload payload, TerrainIdentity identity,
        IList<CurveLoop> profiles, IList<CurveLoop> legal, IList<XYZ> points, int? threshold, string directory,
        bool hasMissingData, TerrainCut cut)
    {
        Directory.CreateDirectory(directory);
        bool useTemplate = File.Exists(TemplatePath);
        var doc = NewDrawing(app, useTemplate ? TemplatePath : null);
        try
        {
            var result = Create(doc, payload, identity, profiles, legal, points, threshold, "SG-01",
                payload.Provenance.Source.SourceName, hasMissingData, cut, useTemplate);
            doc.SaveAs(Path.Combine(directory, "Site.rvt"), new SaveAsOptions { Compact = true });
            Export(doc, result.Sheet, directory, "Site");
            return result.Warnings;
        }
        finally { doc.Close(false); }
    }

    internal static void Export(Document doc, ViewSheet sheet, string directory, string name)
    {
        using var options = new PDFExportOptions
        {
            PaperFormat = ExportPaperFormat.ANSI_B, PaperOrientation = PageOrientationType.Landscape,
            PaperPlacement = PaperPlacementType.Center, ZoomType = ZoomType.Zoom, ZoomPercentage = 100,
            ColorDepth = ColorDepthType.GrayScale, Combine = true, FileName = name,
            HideCropBoundaries = true, HideScopeBoxes = true, HideReferencePlane = true, HideUnreferencedViewTags = true
        };
        options.SetExportInBackground(false);
        if (!doc.Export(directory, [sheet.Id], options)) throw new InvalidOperationException("Revit could not export the site sheet.");
    }

    internal static Result Create(Document doc, TerrainExportPayload payload, TerrainIdentity identity,
        IList<CurveLoop> profiles, IList<CurveLoop> legal, IList<XYZ> points, int? threshold, string number, string source,
        bool hasMissingData, TerrainCut cut, bool useTemplate = false)
    {
        using var tx = new Transaction(doc, "Compose native site sheet");
        var failures = new ToposolidCreationFailureLog();
        tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(
            new ToposolidCreationFailurePreprocessor(failures)).SetClearAfterRollback(true));
        tx.Start();
        IEnumerable<T> All<T>() where T : Element => new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<T>();
        var level = All<Level>().FirstOrDefault(l => Math.Abs(l.ProjectElevation) < 1e-8) ?? Level.Create(doc, 0);
        var type = All<ToposolidType>().First();
        var frame = payload.Provenance.LocalFrame;
        var unit = frame.OutputUnit == LengthUnit.InternationalFoot ? LengthUnit.InternationalFoot : LengthConverter.DefaultOutputUnit;
        string foot = unit == LengthUnit.UsSurveyFoot ? "U.S. survey ft" : "international ft";
        double ToFeet(double internalFeet) => LengthConverter.Convert(internalFeet, LengthUnit.InternationalFoot, unit);
        double ToInternal(double feet) => LengthConverter.Convert(feet, unit, LengthUnit.InternationalFoot);
        double datum = LengthConverter.Convert(frame.Origin.Elevation, frame.VerticalReference.Unit, unit);
        var lo = points.MinBy(p => p.Z)!;
        var hi = points.MaxBy(p => p.Z)!;
        double lower = datum + ToFeet(lo.Z), upper = datum + ToFeet(hi.Z);
        double interval = new[] { .25, .5, 1, 2, 2.5, 5, 10, 20, 25, 50, 100, 200, 500 }.First(v => v * 32 >= upper - lower);
        var contours = type.GetContourSetting();
        foreach (var item in contours.GetContourSettingItems().ToArray()) contours.RemoveItem(item);
        var major = new ElementId(BuiltInCategory.OST_ToposolidContours);
        var minor = new ElementId(BuiltInCategory.OST_ToposolidSecondaryContours);
        for (int k = (int)Math.Floor(lower / interval) + 1; k * interval < upper; k++)
            contours.AddSingleContour(ToInternal(k * interval - datum), k % 5 == 0 ? major : minor);
        type.SetContourSettting(contours);
        var top = ToposolidCreationService.Create(doc, cut.Profiles, points, type.Id, level.Id, ToposolidCreationService.DefaultStrategy);
        cut.Shape(top);
        var parcel = PropertyLineCreationService.Create(doc, legal);
        doc.Regenerate();
        Verify(top, parcel, points, threshold);
        double coverage = payload.Provenance.SimplificationRequest.CoverageFloorFraction
            ?? throw new InvalidOperationException("Missing coverage floor.");
        if (payload.Provenance.FloorReference is not null || payload.Provenance.BuildingOutline is not null)
            ProvenanceEntityWriterV3.Attach(doc, top, payload, identity, coverage);
        else ProvenanceEntityWriterV2.Attach(doc, top, payload, identity, coverage);

        var box = top.get_BoundingBox(null);
        var pb = parcel.get_BoundingBox(null);
        double x0 = Math.Min(box.Min.X, pb.Min.X), x1 = Math.Max(box.Max.X, pb.Max.X);
        double y0 = Math.Min(box.Min.Y, pb.Min.Y), y1 = Math.Max(box.Max.Y, pb.Max.Y);
        var layout = useTemplate ? ReadLayout(doc) : CreateLayout(doc, level, number);
        var (plan, iso, sheet, regular, bold, title) = layout;
        if (useTemplate) sheet.SheetNumber = number;
        BoundingBoxXYZ FitPlan(ViewPlan target)
        {
            using (var range = target.GetViewRange())
            {
                range.SetOffset(PlanViewPlane.TopClipPlane, box.Max.Z + 6);
                range.SetOffset(PlanViewPlane.CutPlane, box.Max.Z + 3);
                range.SetOffset(PlanViewPlane.BottomClipPlane, box.Min.Z - 3);
                range.SetOffset(PlanViewPlane.ViewDepthPlane, box.Min.Z - 6);
                target.SetViewRange(range);
            }
            target.Scale = Fit(Math.Max((x1 - x0) * 12 / 9.45, (y1 - y0) * 12 / 7.55));
            double air = target.Scale * .23 / 12;
            var bounds = new BoundingBoxXYZ { Min = new XYZ(x0 - air, y0 - air, box.Min.Z - 2),
                Max = new XYZ(x1 + air, y1 + air, box.Max.Z + 2) };
            target.CropBoxActive = true;
            target.CropBox = bounds;
            target.CropBoxVisible = false;
            return bounds;
        }
        var bounds = FitPlan(plan);
        double margin = x0 - bounds.Min.X;
        if (useTemplate)
            foreach (var extra in All<ViewPlan>().Where(v => v.Name is "Site - Site plan" or "Site - Aerial context"))
                FitPlan(extra);
        iso.SetSectionBox(bounds);
        iso.IsSectionBoxActive = true;
        iso.Scale = Fit(12 * ((x1 - x0 + y1 - y0) * .72 + margin * 3) / 3.65);
        plan.SetElementOverrides(parcel.Id, new OverrideGraphicSettings()
            .SetProjectionLineColor(new Color(0, 0, 0)).SetProjectionLineWeight(4));
        if (parcel.CanBeHidden(iso)) iso.HideElements([parcel.Id]);

        var planPort = Viewport.Create(doc, sheet.Id, plan.Id, Paper(5.94, 5.83));
        var isoPort = Viewport.Create(doc, sheet.Id, iso.Id, Paper(13.98, 8.26));
        // This document was created solely for the sheet. No external template is edited.
        foreach (var port in new[] { planPort, isoPort })
            doc.GetElement(port.GetTypeId()).get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0);
        doc.Regenerate();
        static (double W, double H) Extent(Viewport p)
        {
            var outline = p.GetBoxOutline();
            var span = outline.MaximumPoint - outline.MinimumPoint;
            return (span.X * 12, span.Y * 12);
        }
        var ib = Extent(isoPort);
        iso.Scale = Fit(iso.Scale * Math.Max(ib.W / 4.55, ib.H / 3.32));
        doc.Regenerate();
        planPort.SetBoxCenter(Paper(5.94, 5.83));
        isoPort.SetBoxCenter(Paper(13.98, 8.26));
        doc.Regenerate();
        var a = Extent(planPort);
        ib = Extent(isoPort);
        var model = plan.GetModelToProjectionTransforms().Single().GetModelToProjectionTransform();
        var page = planPort.GetProjectionToSheetTransform();
        XYZ Map(XYZ p) => page.OfPoint(model.OfPoint(p));
        double scaleError = Math.Abs(Map(lo).DistanceTo(Map(lo + new XYZ(Feet(10), 0, 0))) * plan.Scale - Feet(10));
        var ink = new SheetInk(doc, sheet, regular);
        if (hasMissingData)
            ink.Note(3.5, 10.35, "PARTIAL COVERAGE    /    Missing elevations do not indicate flat ground.", bold);
        ink.Note(11.74, 5.6, $"Mapped area       {parcel.Area * Math.Pow(ToFeet(1), 2):N1} sq ft");
        ink.Note(11.74, 5.29, $"Retained range    {lower:F2} to {upper:F2} ft");
        ink.Note(11.74, 4.98, $"Vertical datum     {frame.VerticalReference.Datum}");
        ink.Note(11.74, 4.67, $"Contour step       {interval:0.##} ft    /    index {5 * interval:0.##} ft");
        ink.Note(11.74, 4.36, $"Terrain points     {points.Count:N0} retained");
        ink.Note(11.74, 2.92, $"Fine lines           Contours in {foot}");
        ink.Note(5.0, .61, source.Length <= 62 ? source : "See embedded terrain provenance for source details.");
        ink.Note(11.74, .94, "PLAN SCALE", bold);
        ink.Note(11.74, .59, $"1 in = {plan.Scale / 12} ft    /    17 x 11 in");
        ink.Note(14.94, .81, number, title);
        ink.Note(10.85, 10.32, "N", bold, true);
        ink.Rule(10.85, 10.14, 10.85, 9.72);
        ink.Rule(10.85, 10.14, 10.76, 9.91);
        ink.Rule(10.85, 10.14, 10.94, 9.91);
        ink.Note(10.85, 9.57, "GRID", regular, true);
        double bar = new[] { 1d, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000 }.Last(v => ToInternal(v) * 12 / plan.Scale < 2.3);
        double length = ToInternal(bar) * 12 / plan.Scale;
        ink.Rule(.77, 1.81, .77 + length, 1.81);
        foreach (double x in new[] { .77, .77 + length / 2, .77 + length }) ink.Rule(x, 1.76, x, 1.89);
        ink.Note(.77, 1.59, "0", regular, true);
        ink.Note(.77 + length, 1.59, $"{bar} ft", regular, true);
        var edges = legal.Concat(profiles).SelectMany(loop => loop.Cast<Curve>()).Select(c =>
            (A: Map(c.GetEndPoint(0)), B: Map(c.GetEndPoint(1)))).ToArray();
        bool Clear(double x, double y, double halfWidth)
        {
            foreach (var (u, v) in edges)
            {
                double dx = (v.X - u.X) * 12 / halfWidth, dy = (v.Y - u.Y) * 12 / .14;
                double px = (x - u.X * 12) / halfWidth, py = (y - u.Y * 12) / .14;
                double t = Math.Clamp((px * dx + py * dy) / (dx * dx + dy * dy), 0, 1);
                if (Math.Pow(px - t * dx, 2) + Math.Pow(py - t * dy, 2) < 1.5) return false;
            }
            return true;
        }
        var occupied = new List<(double X, double Y)>();
        void Spot(XYZ pt, string text, int side)
        {
            var m = Map(pt);
            double x = m.X * 12, y = m.Y * 12;
            // Keep the white text mask clear of every exterior and interior ring.
            // Try both sides before increasing the length of the leader.
            var positions = from direction in new[] { side, -side }
                            from rise in Rises
                            from run in Runs
                            from sign in new[] { x < 5.94 ? -1 : 1, x < 5.94 ? 1 : -1 }
                            let tx = x + sign * run
                            let ty = y + direction * rise
                            where tx is > 1.04 and < 10.77 && ty is > 2.05 and < 9.98
                            where !(tx > 10.05 && ty > 9.35)
                            where occupied.All(o => Math.Abs(o.X - tx) > 1.18 || Math.Abs(o.Y - ty) > .36)
                            where Clear(tx, ty, .55)
                            orderby rise + run + (direction == side ? 0 : .4)
                            select (tx, ty, sign);
            var label = positions.First();
            ink.Rule(x - .047, y, x + .047, y);
            ink.Rule(x, y - .047, x, y + .047);
            ink.Rule(x, y, label.tx - label.sign * .49, label.ty);
            ink.Note(label.tx, label.ty, text, regular, true);
            occupied.Add((label.tx, label.ty));
            occupied.Add((x, y));
        }
        int side = hi.Y >= lo.Y ? 1 : -1;
        Spot(hi, $"HI  {upper:F2}", side);
        if (hi.DistanceTo(lo) > 1e-8) Spot(lo, $"LO  {lower:F2}", -side);
        int labels = 0;
        var candidates = new Dictionary<int, List<XYZ>>();
        foreach (var face in NativeSurfaceReport.ReadFacets(top, frame))
        {
            var p = face.A; var q = face.B; var r = face.C;
            if ((q.X - p.X) * (r.Y - p.Y) <= (q.Y - p.Y) * (r.X - p.X)) continue;
            var ends = new[] { p, q, r }.OrderBy(v => v.Elevation).ToArray();
            var start = frame.ToLocal(ends[0]);
            var finish = frame.ToLocal(ends[2]);
            var outputUnit = RevitUnitConversion.ToForgeTypeId(frame.OutputUnit);
            XYZ Point(SolidGround.Core.Geometry.LocalCoordinate value) => new(UnitUtils.ConvertToInternalUnits(value.X, outputUnit),
                UnitUtils.ConvertToInternalUnits(value.Y, outputUnit), UnitUtils.ConvertToInternalUnits(value.Elevation, outputUnit));
            var u = Point(start); var v = Point(finish);
            double z0 = datum + ToFeet(u.Z), z1 = datum + ToFeet(v.Z);
            for (int k = (int)Math.Floor(z0 / (5 * interval)) + 1; k * 5 * interval < z1; k++)
            {
                double z = k * 5 * interval;
                if (z <= lower || z >= upper) continue;
                if (!candidates.TryGetValue(k, out var list)) candidates[k] = list = [];
                list.Add(u + (v - u) * ((z - z0) / (z1 - z0)));
            }
        }
        foreach (var (k, list) in candidates.OrderBy(pair => pair.Key))
        {
            var middle = list[list.Count / 2];
            foreach (var pt in list.OrderBy(p => p.DistanceTo(middle)))
            {
                var m = Map(pt);
                double x = m.X * 12, y = m.Y * 12;
                if (!Clear(x, y, .38) || occupied.Any(o => Math.Abs(x - o.X) < 1.12 && Math.Abs(y - o.Y) < .48)) continue;
                ink.Note(x, y, (k * 5 * interval).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), regular, true);
                occupied.Add((x, y));
                labels++;
                break;
            }
        }
        StartingViewSettings.GetStartingViewSettings(doc).ViewId = sheet.Id;
        if (tx.Commit() != TransactionStatus.Committed || failures.HasBlockingFailure)
            throw new InvalidOperationException(string.Join(" / ", failures.Messages));
        return new(sheet, top, parcel, plan.Scale, iso.Scale, interval, labels, a.W, a.H, ib.W, ib.H, scaleError, failures.Messages.ToArray());
    }

    internal static void Verify(Toposolid top, PropertyLine property, IList<XYZ> points, int? threshold)
    {
        var check = PostCreationVerification.Verify(top, BoundaryGeometryBuilder.ComputeExpectedBoundingBox(points), points,
            ToposolidCreationService.DefaultStrategy, LocalBoundaryValidator.DefaultContainmentToleranceMeters / Feet(1), threshold);
        if (!check.Passed) throw new InvalidOperationException(check.Detail);
        check = PostCreationVerification.VerifyPropertyLine(property);
        if (!check.Passed) throw new InvalidOperationException(check.Detail);
    }
}
