using Autodesk.Revit.DB;
using SolidGround.Core.Exports;
using SolidGround.Core.Provenance;
using SolidGround.Core.SiteAnalysis;
using SolidGround.Core.Units;
using SolidGround.Revit.Geometry;
using SolidGround.Revit.Provenance;
using SolidGround.Revit.Transactions;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace SolidGround.Revit.Elements;

/// <summary>Creates a separate, local-coordinate site document. Never modifies the source project.</summary>
internal static partial class SiteDrawing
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
        "SolidGround", "Revit", "SolidGround Site Plan B.rte");

    private sealed record Layout(ViewPlan Plan, View3D Iso, ViewSheet Sheet,
        ElementId Regular, ElementId Bold, ElementId Title);

    private static IEnumerable<T> Collect<T>(Document doc) where T : Element =>
        new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<T>();

    private sealed class SheetInk(Document doc, View sheet, ElementId regular)
    {
        internal List<string> Ids { get; } = [];
        internal FilledRegion Block(double x, double y, double width, double height, Color color)
            => Polygon(color, Paper(x, y), Paper(x + width, y), Paper(x + width, y + height), Paper(x, y + height));

        internal FilledRegion Polygon(Color color, params XYZ[] corners)
        {
            var name = $"SG - Fill {color.Red}-{color.Green}-{color.Blue}";
            var types = Collect<FilledRegionType>(doc).ToArray();
            var type = types.FirstOrDefault(t => t.Name == name);
            if (type == null)
            {
                type = (FilledRegionType)types.First().Duplicate(name);
                type.ForegroundPatternId = Collect<FillPatternElement>(doc).First(f => f.GetFillPattern().IsSolidFill).Id;
                type.ForegroundPatternColor = color;
                type.BackgroundPatternId = ElementId.InvalidElementId;
            }
            var loop = new CurveLoop();
            for (int i = 0; i < corners.Length; i++) loop.Append(Line.CreateBound(corners[i], corners[(i + 1) % corners.Length]));
            var fill = FilledRegion.Create(doc, type.Id, sheet.Id, [loop]);

            var invisible = FilledRegion.GetValidLineStyleIdsForFilledRegion(doc)
                .FirstOrDefault(id => doc.GetElement(id).Name.Contains("Invisible", StringComparison.OrdinalIgnoreCase));
            if (invisible != null) fill.SetLineStyleId(invisible);
            return fill;
        }
        internal void Note(double x, double y, string value, ElementId? style = null, bool center = false, bool right = false)
        {
            using var options = new TextNoteOptions(style ?? regular) { VerticalAlignment = VerticalTextAlignment.Middle };
            if (center) options.HorizontalAlignment = HorizontalTextAlignment.Center;
            if (right) options.HorizontalAlignment = HorizontalTextAlignment.Right;
            Ids.Add(TextNote.Create(doc, sheet.Id, Paper(x, y), value, options).UniqueId);
        }
        internal void Rule(double x, double y, double u, double v, GraphicsStyle? pen = null, int weight = 1)
        {
            var line = Line.CreateBound(Paper(x, y), Paper(u, v));
            var curve = doc.IsFamilyDocument ? doc.FamilyCreate.NewDetailCurve(sheet, line) : doc.Create.NewDetailCurve(sheet, line);
            if (pen != null) curve.LineStyle = pen;
            if (!doc.IsFamilyDocument)
                sheet.SetElementOverrides(curve.Id, new OverrideGraphicSettings()
                    .SetProjectionLineColor(new Color(19, 62, 61)).SetProjectionLineWeight(weight));
            Ids.Add(curve.UniqueId);
        }
    }

    internal const string BadgeName = "SolidGround - Elevation badge";
    private static void BuildBadge(Application app, string path)
    {
        var template = Path.Combine(app.FamilyTemplatePath, "English-Imperial", "Annotations", "Generic Annotation.rft");
        var doc = app.NewFamilyDocument(template);
        try
        {
            using var tx = new Transaction(doc, "Draw elevation badge");
            tx.Start();
            var notes = Collect<TextNote>(doc).ToArray();
            var view = notes.Length > 0 ? (View)doc.GetElement(notes[0].OwnerViewId) :
                Collect<View>(doc).First(v => !v.IsTemplate && v.ViewType != ViewType.Internal);
            foreach (var note in notes) doc.Delete(note.Id);
            var ink = new SheetInk(doc, view, ElementId.InvalidElementId);
            ink.Polygon(new Color(19, 62, 61), Paper(-.55, -.118), Paper(.55, -.118), Paper(.575, -.093),
                Paper(.575, .093), Paper(.55, .118), Paper(-.55, .118), Paper(-.575, .093), Paper(-.575, -.093));
            if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Could not create the elevation badge.");
            doc.SaveAs(path, new SaveAsOptions { Compact = true });
        }
        finally { doc.Close(false); }
    }

    internal const string TitleBlockName = "SolidGround - Terrain 17 x 11";
    internal static void BuildTitleBlock(Application app, string path, bool analysis = false)
    {
        var template = Path.Combine(app.FamilyTemplatePath, "English-Imperial", "Titleblocks", "B - 17 x 11.rft");
        if (!analysis) BuildBadge(app, Path.Combine(Path.GetDirectoryName(path)!, BadgeName + ".rfa"));
        var doc = app.NewFamilyDocument(template);
        try
        {
            using var tx = new Transaction(doc, "Compose site title block");
            tx.Start();
            var sheet = Collect<ViewSheet>(doc).Single();
            var baseText = Collect<TextNoteType>(doc).First();
            ElementId Style(string name, double size, bool bold)
            {
                var style = baseText.Duplicate(name);
                style.get_Parameter(BuiltInParameter.TEXT_FONT).Set("Arial");
                style.get_Parameter(BuiltInParameter.TEXT_SIZE).Set(size / 12);
                style.get_Parameter(BuiltInParameter.TEXT_STYLE_BOLD).Set(bold ? 1 : 0);
                return style.Id;
            }
            var regular = Style("SG - Note", .105, false);
            var bold = Style("SG - Heading", .116, true);
            var title = Style("SG - Title", .185, true);
            var white = Style("SG - White", .265, true);
            doc.GetElement(white).get_Parameter(BuiltInParameter.LINE_COLOR).Set(250 + 253 * 256 + 248 * 65536);
            doc.GetElement(white).get_Parameter(BuiltInParameter.TEXT_BACKGROUND).Set(1);
            foreach (var style in new[] { regular, bold, title })
                doc.GetElement(style).get_Parameter(BuiltInParameter.LINE_COLOR).Set(19 + 62 * 256 + 61 * 65536);
            var ink = new SheetInk(doc, sheet, regular);
            var green = new Color(19, 62, 61);
            var orange = new Color(204, 71, 30);
            GraphicsStyle Pen(string name, Color color, int weight)
            {
                var category = doc.Settings.Categories.NewSubcategory(doc.OwnerFamily.FamilyCategory, name);
                category.LineColor = color;
                category.SetLineWeight(weight, GraphicsStyleType.Projection);
                return category.GetGraphicsStyle(GraphicsStyleType.Projection);
            }
            var frame = Pen("SG - Frame", green, 3);
            var divider = Pen("SG - Divider", new Color(187, 202, 196), 1);
            var boundary = Pen("SG - Property", orange, 7);
            var minor = Pen("SG - Minor", new Color(118, 142, 132), 1);
            var secondary = Style("SG - Subtitle", .137, true);
            doc.GetElement(secondary).get_Parameter(BuiltInParameter.LINE_COLOR).Set(190 + 220 * 256 + 215 * 65536);
            doc.GetElement(secondary).get_Parameter(BuiltInParameter.TEXT_BACKGROUND).Set(1);
            var accent = Style("SG - Accent", .11, true);
            doc.GetElement(accent).get_Parameter(BuiltInParameter.LINE_COLOR).Set(204 + 71 * 256 + 30 * 65536);
            if (!analysis) ink.Note(.64, 10.23, "Existing terrain", white);
            ink.Note(analysis ? 7 : 4.13, 10.20, "SOLIDGROUND   |   SITE FORM", secondary);
            ink.Block(.36, 9.82, 16.28, .82, green);
            ink.Rule(.36, .36, 16.64, .36, frame);
            ink.Rule(.36, .36, .36, 9.82, frame);
            ink.Rule(16.64, .36, 16.64, 9.82, frame);
            ink.Rule(.36, 1.02, 16.64, 1.02, frame);
            ink.Rule(11.46, 1.02, 11.46, 9.82, frame);
            if (!analysis)
            {
                foreach (double y in new[] { 6.05, 4.88, 3.12, 2.09 }) ink.Rule(11.77, y, 16.33, y, divider);
                ink.Note(.64, 9.46, "01   |   ELEVATION PLAN", bold);
                ink.Note(11.77, 9.46, "02   |   LANDFORM", bold);
                ink.Note(16.33, 9.46, "NTS", bold, right: true);
                ink.Note(11.77, 5.75, "TRACT AREA", bold);
                ink.Note(14.52, 5.75, "RELIEF", bold);
                ink.Rule(11.80, 2.81, 12.24, 2.81, boundary);
                ink.Rule(14.21, 2.81, 14.65, 2.81, frame);
                ink.Rule(11.80, 2.41, 12.24, 2.41, minor);
                ink.Note(12.35, 2.81, "Tract boundary", bold);
                ink.Note(14.76, 2.81, "Index contour", bold);
                ink.Note(12.35, 2.41, "Minor contour");
                ink.Note(14.21, 2.41, "High and low spots", bold);
            }
            ink.Note(16.33, .69, "SITE REVIEW ONLY   |   NOT A SURVEY", accent, right: true);
            var north = Style("SG - North", .18, true);
            doc.GetElement(north).get_Parameter(BuiltInParameter.LINE_COLOR).Set(19 + 62 * 256 + 61 * 65536);
            ink.Note(10.84, 9.41, "N", north, true);
            // Match the split pennant in the elevation-plan reference.
            ink.Polygon(green, Paper(10.84, 9.24), Paper(10.69, 8.72), Paper(10.84, 8.82),
                Paper(10.99, 8.72));
            ink.Polygon(new Color(254, 254, 253), Paper(10.84, 9.12), Paper(10.84, 8.86), Paper(10.94, 8.79));

            var fm = doc.FamilyManager;
            if (fm.CurrentType == null) fm.NewType("ANSI B");
            for (int n = 1; !analysis && n <= 8; n++)
            {
                var visible = fm.AddParameter($"SG Bands {n}", GroupTypeId.Graphics, SpecTypeId.Boolean.YesNo, true);
                fm.Set(visible, n == 6 ? 1 : 0);
                for (int i = 0; i < n; i++)
                {
                    var swatch = ink.Block(11.85 + i * 4.4 / n, 4.05, 4.4 / n, .28, ElevationBands.Shade(i, n));
                    fm.AssociateElementParameterToFamilyParameter(swatch.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM), visible);
                }
            }
            if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Title block creation failed.");
            doc.SaveAs(path, new SaveAsOptions { Compact = true });
        }
        finally { doc.Close(false); }
    }

    private static Layout CreateLayout(Document doc, Level level, string number, string? familyPath = null)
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
        iso.SunlightIntensity = 55;
        using (var display = iso.GetViewDisplayModel())
        {
            display.SmoothEdges = true;
            iso.SetViewDisplayModel(display);
        }
        static OverrideGraphicSettings Pen(byte gray, int weight) => new OverrideGraphicSettings()
            .SetProjectionLineColor(new Color(gray, gray, gray)).SetProjectionLineWeight(weight);
        plan.SetCategoryOverrides(major, Pen(60, 3));
        plan.SetCategoryOverrides(minor, Pen(142, 1));
        iso.SetCategoryOverrides(major, Pen(64, 2));
        iso.SetCategoryOverrides(minor, Pen(126, 1));
        var path = familyPath ?? Path.Combine(Path.GetDirectoryName(TemplatePath)!, TitleBlockName + ".rfa");
        if (!doc.LoadFamily(path, out var family)) throw new InvalidOperationException("Cannot load the SolidGround title block.");
        var badgePath = Path.Combine(Path.GetDirectoryName(path)!, BadgeName + ".rfa");
        if (!doc.LoadFamily(badgePath)) throw new InvalidOperationException("Cannot load the SolidGround elevation badge.");
        var sheet = ViewSheet.Create(doc, family.GetFamilySymbolIds().Single());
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
        var regular = Style("SG - Note", .105, false);
        var bold = Style("SG - Heading", .116, true);
        var title = Style("SG - Title", .185, true);
        var white = Style("SG - White", .265, true);
        doc.GetElement(white).get_Parameter(BuiltInParameter.LINE_COLOR).Set(250 + 253 * 256 + 248 * 65536);
        doc.GetElement(white).get_Parameter(BuiltInParameter.TEXT_BACKGROUND).Set(1);
        foreach (var style in new[] { regular, bold, title })
            doc.GetElement(style).get_Parameter(BuiltInParameter.LINE_COLOR).Set(19 + 62 * 256 + 61 * 65536);
        var badge = Style("SG - Spot", .113, true);
        doc.GetElement(badge).get_Parameter(BuiltInParameter.LINE_COLOR).Set(250 + 253 * 256 + 248 * 65536);
        doc.GetElement(badge).get_Parameter(BuiltInParameter.TEXT_BACKGROUND).Set(1);
        return new(plan, iso, sheet, regular, bold, title);
    }

    internal static void PrepareTemplate(Document doc, string? familyPath = null)
    {
        using var tx = new Transaction(doc, "Set up SolidGround site standards");
        tx.Start();
        var units = doc.GetUnits();
        units.SetFormatOptions(SpecTypeId.Length, new FormatOptions(UnitTypeId.Feet) { Accuracy = .01 });
        doc.SetUnits(units);
        var level = Collect<Level>(doc).FirstOrDefault(l => Math.Abs(l.ProjectElevation) < 1e-8) ?? Level.Create(doc, 0);
        var layout = CreateLayout(doc, level, "SG-01", familyPath);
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

    internal static Document NewDrawing(Application app, string? template)
    {
        if (template is not null) return app.NewProjectDocument(template);
        var folder = Path.GetDirectoryName(TemplatePath)!;
        var family = Path.Combine(folder, TitleBlockName + ".rfa");
        if (!File.Exists(family))
        {
            Directory.CreateDirectory(folder);
            BuildTitleBlock(app, family);
        }
        var badgePath = Path.Combine(folder, BadgeName + ".rfa");
        if (!File.Exists(badgePath)) BuildBadge(app, badgePath);
        return app.NewProjectDocument(UnitSystem.Imperial);
    }

    internal static IReadOnlyList<string> Share(Application app, TerrainExportPayload payload, TerrainIdentity identity,
        IList<CurveLoop> profiles, IList<CurveLoop> legal, IList<XYZ> points, int? threshold, string directory,
        bool hasMissingData, TerrainCut cut, LocalBoundary boundary, bool flood)
    {
        Directory.CreateDirectory(directory);
        bool useTemplate = File.Exists(TemplatePath);
        EnsureAnalysisFamily(app);
        var doc = NewDrawing(app, useTemplate ? TemplatePath : null);
        try
        {
            var result = Create(doc, payload, identity, profiles, legal, points, threshold, "SG-01",
                payload.Provenance.Source.SourceName, hasMissingData, cut, useTemplate, boundary, flood, directory);
            doc.SaveAs(Path.Combine(directory, "Site.rvt"), new SaveAsOptions { Compact = true });
            Export(doc, result.Sheet, directory, "Site");
            foreach (var companion in Collect<ViewSheet>(doc).Where(s => s.SheetNumber.StartsWith("SG-01-", StringComparison.Ordinal)))
                Export(doc, companion, directory, companion.SheetNumber);
            return result.Warnings;
        }
        finally { doc.Close(false); }
    }

    internal static void Export(Document doc, ViewSheet sheet, string directory, string name)
    {
        using var options = new PDFExportOptions
        {
            PaperFormat = ExportPaperFormat.ANSI_B,
            PaperOrientation = PageOrientationType.Landscape,
            PaperPlacement = PaperPlacementType.Center,
            ZoomType = ZoomType.Zoom,
            ZoomPercentage = 100,
            ColorDepth = ColorDepthType.Color,
            Combine = true,
            FileName = name,
            HideCropBoundaries = true,
            HideScopeBoxes = true,
            HideReferencePlane = true,
            HideUnreferencedViewTags = true
        };
        options.SetExportInBackground(false);
        if (!doc.Export(directory, [sheet.Id], options)) throw new InvalidOperationException("Revit could not export the site sheet.");
    }

    internal static Result Create(Document doc, TerrainExportPayload payload, TerrainIdentity identity,
        IList<CurveLoop> profiles, IList<CurveLoop> legal, IList<XYZ> points, int? threshold, string number, string source,
        bool hasMissingData, TerrainCut cut, bool useTemplate = false, LocalBoundary? boundary = null, bool flood = false, string? directory = null)
    {
        var analysis = boundary == null ? null : Analyze(boundary, payload.Provenance.LocalFrame, cut.Source, flood, directory);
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

        double ToFeet(double internalFeet) => LengthConverter.Convert(internalFeet, LengthUnit.InternationalFoot, unit);
        double ToInternal(double feet) => LengthConverter.Convert(feet, unit, LengthUnit.InternationalFoot);
        double datum = LengthConverter.Convert(frame.Origin.Elevation, frame.VerticalReference.Unit, unit);
        var lo = points.MinBy(p => p.Z)!;
        var hi = points.MaxBy(p => p.Z)!;
        double lower = datum + ToFeet(lo.Z), upper = datum + ToFeet(hi.Z);
        double interval = Interval(upper - lower);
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

        var layout = useTemplate ? ReadLayout(doc) : CreateLayout(doc, level, number);
        var (plan, iso, sheet, regular, bold, title) = layout;
        sheet.SheetNumber = number;
        var ink = new SheetInk(doc, sheet, regular);
        var white = All<TextNoteType>().Single(t => t.Name == "SG - White").Id;
        ink.Note(16.33, 10.23, number, white, right: true);
        ink.Note(11.77, 1.80, $"MODEL   |   {payload.Provenance.SimplificationRequest.PointBudget:N0} POINT CAP", bold);
        ink.Note(11.77, 1.45, $"{points.Count:N0} retained   |   {payload.Provenance.OriginalPointCount:N0} source points", bold);
        ink.Note(11.10, 1.45, $"GRID NORTH   |   {frame.ProjectedHorizontalReference.CoordinateReferenceSystem}", bold, right: true);
        ink.Note(.65, .69, source.Length <= 85 ? source : "See embedded terrain provenance for source details.");
        if (hasMissingData) ink.Note(3.5, 9.47, "PARTIAL COVERAGE   |   Missing elevations do not indicate flat ground.", bold);
        plan.DisplayStyle = DisplayStyle.FlatColors;
        iso.DisplayStyle = DisplayStyle.Shading;
        iso.SunlightIntensity = 55;
        var box3D = top.get_BoundingBox(null);
        var span = box3D.Max - box3D.Min;
        var steep = span.Z > Math.Max(span.X, span.Y) * .3;
        // Face steep high ground from the lower side and turn narrow parcels across the panel.
        var angle = steep && hi.X < (box3D.Min.X + box3D.Max.X) * .5 ? -36 : span.Y > span.X * 2 ? 63 : span.Y > span.X * 1.5 ? 55 : 36;
        var azimuth = angle * Math.PI / 180;
        var right = new XYZ(Math.Cos(azimuth), -Math.Sin(azimuth), 0);
        var up = new XYZ(Math.Sin(azimuth) * .65, Math.Cos(azimuth) * .65, Math.Sqrt(1 - .65 * .65));
        var forward = up.CrossProduct(right);
        using (var orientation = new ViewOrientation3D((box3D.Min + box3D.Max) * .5 - forward * span.GetLength() * 2, up, forward))
            iso.SetOrientation(orientation);
        iso.SaveOrientation();
        var surface = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
        surface.ApplicationId = SiteState.Key;
        var relief = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
        relief.ApplicationId = "SolidGround.Relief";
        var indexLines = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
        indexLines.ApplicationId = "SolidGround.IndexContours";
        plan.SetElementOverrides(parcel.Id, new OverrideGraphicSettings().SetProjectionLineColor(new Color(204, 71, 30)).SetProjectionLineWeight(8));
        if (parcel.CanBeHidden(iso)) iso.HideElements([parcel.Id]);
        doc.Regenerate();
        var planPort = Viewport.Create(doc, sheet.Id, plan.Id, Paper(5.94, 5.48));
        var isoPort = Viewport.Create(doc, sheet.Id, iso.Id, Paper(13.98, 7.68));
        doc.Regenerate();
        foreach (var port in new[] { planPort, isoPort })
            doc.GetElement(port.GetTypeId()).get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0);
        foreach (var view in All<View>().Where(v => !v.IsTemplate && (v is ViewPlan || v is View3D)).ToArray())
        {
            if (view.Id == plan.Id || view.Id == iso.Id)
            {
                view.HideElements([top.Id, view.Id == plan.Id ? relief.Id : surface.Id]);
                view.SetElementOverrides(indexLines.Id, new OverrideGraphicSettings()
                    .SetProjectionLineWeight(view.Id == plan.Id ? 4 : 2).SetProjectionLineColor(new Color(38, 85, 73)));
                view.SetElementOverrides(view.Id == plan.Id ? surface.Id : relief.Id, new OverrideGraphicSettings().SetProjectionLineWeight(1).SetProjectionLineColor(view.Id == plan.Id ? new Color(118, 142, 132) : new Color(155, 171, 157)));
            }
            else if (surface.CanBeHidden(view)) view.HideElements([surface.Id, indexLines.Id, relief.Id]);
        }
        var state = new SiteState(top.UniqueId, parcel.UniqueId, sheet.UniqueId, planPort.UniqueId, isoPort.UniqueId,
            datum, unit, frame.VerticalReference.Datum.ToString(), points.Count, [], indexLines.UniqueId, Relief: relief.UniqueId,
            Live: analysis == null ? null : DrawAnalysis(doc, analysis, number, source, parcel, plan, ShapeKey(top),
                grid: SlopeGrid.Create(cut.Source, new(frame.Origin.X, frame.Origin.Y), unit, RelativeFaces(top, unit)),
                layout: ShapeKey(top, true)));
        var result = Refresh(doc, top, parcel, sheet, surface, state);
        StartingViewSettings.GetStartingViewSettings(doc).ViewId = sheet.Id;
        if (tx.Commit() != TransactionStatus.Committed || failures.HasBlockingFailure)
            throw new InvalidOperationException(string.Join(" / ", failures.Messages));
        using var details = new Transaction(doc, "Record site drawing creation warnings");
        details.Start();
        int warningCount = doc.GetWarnings().Count;
        ink.Note(16.33, 1.80, $"{warningCount} warning{(warningCount == 1 ? "" : "s")} at creation", regular, right: true);
        if (details.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Could not record site drawing warnings.");
        return result with { Warnings = failures.Messages.ToArray() };
    }

    internal static Result Refresh(Document doc, Toposolid top, PropertyLine parcel, ViewSheet sheet, DirectShape surface, SiteState state)
    {
        var planPort = (Viewport)doc.GetElement(state.PlanPort);
        var isoPort = (Viewport)doc.GetElement(state.IsoPort);
        var plan = (ViewPlan)doc.GetElement(planPort.ViewId);
        var iso = (View3D)doc.GetElement(isoPort.ViewId);
        ElementId Style(string name) => Collect<TextNoteType>(doc).Single(t => t.Name == "SG - " + name).Id;
        var regular = Style("Note"); var bold = Style("Heading"); var title = Style("Title");
        var old = state.Ink.Select(id => doc.GetElement(id)).Where(e => e is TextNote or DetailCurve)
            .Where(e => e.OwnerViewId == sheet.Id).Select(e => e.Id).ToList();
        if (old.Count > 0) doc.Delete(old);
        var unit = state.Unit;
        double ToFeet(double z) => LengthConverter.Convert(z, LengthUnit.InternationalFoot, unit);
        double ToInternal(double z) => LengthConverter.Convert(z, unit, LengthUnit.InternationalFoot);
        double Elevation(XYZ p) => state.Datum + ToFeet(p.Z);
        var triangles = ElevationBands.Read(top);
        var faces = triangles.Where(t => ElevationBands.IsTop(t.A, t.B, t.C)).ToArray();
        var vertices = faces.SelectMany(t => new[] { t.A, t.B, t.C }).ToList();
        var lo = vertices.MinBy(p => p.Z)!; var hi = vertices.MaxBy(p => p.Z)!;
        double lower = Elevation(lo), upper = Elevation(hi);
        double interval = Interval(upper - lower), step = interval * 5;
        int first = (int)Math.Floor(lower / step), count = (int)Math.Floor(upper / step) - first + 1;
        var indexLines = state.IndexLines is null ? null : doc.GetElement(state.IndexLines) as DirectShape;
        var relief = state.Relief == null ? null : doc.GetElement(state.Relief) as DirectShape;
        var candidates = ElevationBands.Draw(doc, surface, indexLines, relief, triangles, p => Elevation(p) / step, first, count);
        var box = top.get_BoundingBox(null);
        var pb = parcel.get_BoundingBox(null);
        double x0 = Math.Min(box.Min.X, pb.Min.X), x1 = Math.Max(box.Max.X, pb.Max.X);
        double y0 = Math.Min(box.Min.Y, pb.Min.Y), y1 = Math.Max(box.Max.Y, pb.Max.Y);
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
            target.Scale = Fit(Math.Max((x1 - x0) * 12 / 9.45, (y1 - y0) * 12 / 7.0));
            double air = target.Scale * .23 / 12;
            var bounds = new BoundingBoxXYZ
            {
                Min = new XYZ(x0 - air, y0 - air, box.Min.Z - 2),
                Max = new XYZ(x1 + air, y1 + air, box.Max.Z + 2)
            };
            target.CropBoxActive = true;
            target.CropBox = bounds;
            target.CropBoxVisible = false;
            return bounds;
        }
        var bounds = FitPlan(plan);
        foreach (var extra in Collect<ViewPlan>(doc).Where(v => v.Name is "Site - Site plan" or "Site - Aerial context").ToArray())
            FitPlan(extra);
        double margin = x0 - bounds.Min.X;
        iso.SetSectionBox(bounds);
        iso.IsSectionBoxActive = true;
        iso.Scale = Fit(12 * ((x1 - x0 + y1 - y0) * .72 + margin * 3) / 3.65);
        doc.Regenerate();
        static (double W, double H) Extent(Viewport p)
        {
            var outline = p.GetBoxOutline();
            var span = outline.MaximumPoint - outline.MinimumPoint;
            return (span.X * 12, span.Y * 12);
        }
        // Fit the projected landform itself. The section box includes unused corner space.
        var projected = triangles.SelectMany(t => new[] { t.A, t.B, t.C }).ToArray();
        (double Min, double Max) Span(XYZ axis)
        {
            var values = projected.Select(p => p.DotProduct(axis)).ToArray();
            return (values.Min(), values.Max());
        }
        var horizontal = Span(iso.RightDirection);
        var vertical = Span(iso.UpDirection);
        iso.Scale = (int)Math.Ceiling(12 * Math.Max((horizontal.Max - horizontal.Min) / 4.17, (vertical.Max - vertical.Min) / 2.84));
        doc.Regenerate();
        planPort.SetBoxCenter(Paper(5.94, 5.48));
        isoPort.SetBoxCenter(Paper(14.05, 7.66));
        doc.Regenerate();
        var projection = iso.GetModelToProjectionTransforms().Single().GetModelToProjectionTransform();
        var paper = isoPort.GetProjectionToSheetTransform();
        var anchor = paper.OfPoint(projection.OfPoint(XYZ.Zero));
        var midpoint = new XYZ((horizontal.Min + horizontal.Max) * .5, (vertical.Min + vertical.Max) * .5, 0);
        isoPort.SetBoxCenter(isoPort.GetBoxCenter() + Paper(14.05, 7.66) - new XYZ(anchor.X, anchor.Y, 0) - midpoint / iso.Scale);
        doc.Regenerate();
        var a = Extent(planPort);
        var ib = Extent(isoPort);
        var model = plan.GetModelToProjectionTransforms().Single().GetModelToProjectionTransform();
        var page = planPort.GetProjectionToSheetTransform();
        XYZ Map(XYZ p) => page.OfPoint(model.OfPoint(p));
        double scaleError = Math.Abs(Map(lo).DistanceTo(Map(lo + new XYZ(Feet(10), 0, 0))) * plan.Scale - Feet(10));
        var ink = new SheetInk(doc, sheet, regular);
        ink.Note(11.77, 5.41, $"{parcel.Area * Math.Pow(ToFeet(1), 2):N0} sq ft", title);
        ink.Note(14.52, 5.41, $"{upper - lower:N2} ft", title);
        ink.Note(11.77, 4.57, unit == LengthUnit.UsSurveyFoot ? "ELEVATION   |   U.S. SURVEY FT" : "ELEVATION   |   INTERNATIONAL FT", bold);
        if (state.IndexLines is null)
        {
            ink.Note(15.48, 4.62, state.Vertical);
            ink.Note(11.74, 1.47, $"{state.Retained:N0} retained at creation   |   {lower:F2} to {upper:F2} ft");
            ink.Note(10.85, 9.48, "N", bold, true);
            ink.Rule(10.85, 9.30, 10.85, 8.97);
            ink.Rule(10.85, 9.30, 10.76, 9.06);
            ink.Rule(10.85, 9.30, 10.94, 9.06);
            ink.Note(10.85, 8.81, "GRID", regular, true);
        }
        else ink.Note(14.52, 5.11, state.Vertical);
        var block = Collect<FamilyInstance>(doc).Single(f => f.OwnerViewId == sheet.Id && f.Symbol.FamilyName == TitleBlockName);
        for (int n = 1; n <= 8; n++) block.LookupParameter($"SG Bands {n}").Set(count == n ? 1 : 0);
        for (int i = 0; i <= count; i++)
        {

            ink.Note(11.85 + i * 4.4 / count, 3.84, $"{(first + i) * step:0.##}", regular, true);
        }
        ink.Note(11.77, 3.46, $"{interval:0.##} ft contours   |   {step:0.##} ft index and color breaks", bold);
        ink.Note(3.12, 1.65, $"1 in = {plan.Scale / 12} ft", bold);
        ink.Note(3.12, 1.40, "17 × 11 in   |   Actual size");
        double bar = new[] { 1d, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000 }.Last(v => ToInternal(v) * 12 / plan.Scale < 2.15);
        double length = ToInternal(bar) * 12 / plan.Scale;
        ink.Rule(.77, 1.62, .77 + length / 2, 1.62, weight: 9);
        ink.Rule(.77 + length / 2, 1.62, .77 + length, 1.62, weight: 2);
        ink.Note(.77 + length / 2, 1.39, $"{bar / 2:0.##}", regular, true);
        foreach (double x in new[] { .77, .77 + length / 2, .77 + length }) ink.Rule(x, 1.56, x, 1.72);
        ink.Note(.77, 1.39, "0", regular, true);
        ink.Note(.77 + length, 1.39, $"{bar} ft", regular, true);
        var edgeCounts = new Dictionary<(XYZ, XYZ), int>(new EdgeComparer());
        foreach (var (a1, b1, c1) in faces)
            foreach (var edge in new[] { (a1, b1), (b1, c1), (c1, a1) })
                edgeCounts[edge] = edgeCounts.GetValueOrDefault(edge) + 1;
        var outline = edgeCounts.Where(e => e.Value == 1).Select(e => (u: Map(e.Key.Item1), v: Map(e.Key.Item2))).ToArray();
        var edges = outline.ToList();

        var sketch = (Sketch)doc.GetElement(parcel.SketchId);
        double perimeter = 0;
        foreach (CurveArray ring in sketch.Profile)
            foreach (Curve curve in ring)
            {
                perimeter += curve.Length;
                edges.Add((Map(curve.GetEndPoint(0)), Map(curve.GetEndPoint(1))));
            }
        if (state.IndexLines != null) ink.Note(11.77, 5.11, $"{ToFeet(perimeter):N1} ft perimeter");
        bool Inside(double x, double y) => outline
            .Count(e => (e.u.Y * 12 > y) != (e.v.Y * 12 > y) && x < 12 * e.u.X + (y - 12 * e.u.Y) * (e.v.X - e.u.X) / (e.v.Y - e.u.Y)) % 2 == 1;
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
        var badge = Collect<FamilySymbol>(doc).FirstOrDefault(f => f.FamilyName == BadgeName);
        if (badge != null && !badge.IsActive) badge.Activate();
        var badges = new List<string>();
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
                            where tx is > 1.04 and < 10.76 && ty is > 2.05 and < 9.15
                            where !(tx > 10.05 && ty > 8.55)
                            where occupied.All(o => Math.Abs(o.X - tx) > 1.28 || Math.Abs(o.Y - ty) > .36)
                            where Clear(tx, ty, .62)
                            orderby (Inside(tx, ty) ? 3 : 0) + rise + run + (direction == side ? 0 : .4)
                            select (tx, ty, sign);
            var label = positions.First();
            ink.Rule(x - .047, y, x + .047, y, weight: 4);
            ink.Rule(x, y - .047, x, y + .047, weight: 4);
            var halfWidth = badge == null ? .39 + .05 * (text.Length - 8) : .575;
            var elbow = label.tx - label.sign * (halfWidth + .18);
            ink.Rule(x, y, elbow, label.ty, weight: 2);
            ink.Rule(elbow, label.ty, label.tx - label.sign * halfWidth, label.ty, weight: 2);
            if (badge != null)
            {
                var position = Paper(label.tx, label.ty);
                var previous = state.Badges?.ElementAtOrDefault(badges.Count);
                if (previous != null && doc.GetElement(previous) is FamilyInstance existing &&
                    existing.OwnerViewId == sheet.Id && existing.Symbol.Id == badge.Id)
                {
                    var location = (LocationPoint)existing.Location;
                    location.Point = position;
                    badges.Add(previous);
                }
                else badges.Add(doc.Create.NewFamilyInstance(position, badge, sheet).UniqueId);
            }
            ink.Note(label.tx, label.ty, text, badge == null ? bold : Style("Spot"), true);
            occupied.Add((label.tx, label.ty));
            occupied.Add((x, y));
        }
        int side = hi.Y >= lo.Y ? 1 : -1;
        Spot(hi, $"HI  {upper:F2}", side);
        if (hi.DistanceTo(lo) > 1e-8) Spot(lo, $"LO  {lower:F2}", -side);
        // A flat surface has just one spot. Remove the second generated badge when it disappears.
        foreach (var id in state.Badges?.Skip(badges.Count) ?? [])
            if (doc.GetElement(id) is FamilyInstance extra && extra.OwnerViewId == sheet.Id && extra.Symbol.Id == badge?.Id)
                doc.Delete(extra.Id);
        int labels = 0;
        foreach (var (k, list) in candidates.OrderBy(pair => pair.Key))
        {
            var middle = list.Aggregate(XYZ.Zero, (sum, p) => sum + p) / list.Count;
            foreach (var pt in list.OrderBy(p => p.DistanceTo(middle)))
            {
                var m = Map(pt);
                double x = m.X * 12, y = m.Y * 12;
                if (!Clear(x, y, .43) || occupied.Any(o => Math.Abs(x - o.X) < 1.12 && Math.Abs(y - o.Y) < .48)) continue;
                ink.Note(x, y, (k * 5 * interval).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), bold, true);
                occupied.Add((x, y));
                labels++;
                break;
            }
        }
        surface.ApplicationDataId = System.Text.Json.JsonSerializer.Serialize(state with { Ink = ink.Ids.ToArray(), Badges = badges.ToArray() });
        return new(sheet, top, parcel, plan.Scale, iso.Scale, interval, labels, a.W, a.H, ib.W, ib.H, scaleError, []);
    }

    private sealed class EdgeComparer : IEqualityComparer<(XYZ, XYZ)>
    {
        static (double, double, double) Key(XYZ p) => (p.X, p.Y, p.Z);
        public bool Equals((XYZ, XYZ) a, (XYZ, XYZ) b) =>
            Key(a.Item1) == Key(b.Item1) && Key(a.Item2) == Key(b.Item2) ||
            Key(a.Item1) == Key(b.Item2) && Key(a.Item2) == Key(b.Item1);
        public int GetHashCode((XYZ, XYZ) e) => Key(e.Item1).GetHashCode() ^ Key(e.Item2).GetHashCode();
    }
    private static double Interval(double range) => new[] { .25, .5, 1, 2, 2.5, 5, 10, 20, 25, 50, 100, 200, 500 }.First(v => v * 32 >= range);

    internal static void Verify(Toposolid top, PropertyLine property, IList<XYZ> points, int? threshold)
    {
        var check = PostCreationVerification.Verify(top, BoundaryGeometryBuilder.ComputeExpectedBoundingBox(points), points,
            ToposolidCreationService.DefaultStrategy, LocalBoundaryValidator.DefaultContainmentToleranceMeters / Feet(1), threshold);
        if (!check.Passed) throw new InvalidOperationException(check.Detail);
        check = PostCreationVerification.VerifyPropertyLine(property);
        if (!check.Passed) throw new InvalidOperationException(check.Detail);
    }
}
