using Autodesk.Revit.DB;
using SolidGround.Core.SiteAnalysis;
using SolidGround.Core.Units;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace SolidGround.Revit.Elements;

internal static partial class SiteDrawing
{
    private static string TagPath => Path.Combine(Path.GetDirectoryName(TemplatePath)!, "SolidGround - Boundary Key.rfa");

    // The stock imperial Mark label survives a category change. Keep only that label.
    private static void BuildRunTag(Application app)
    {
        string template = Path.GetFullPath(Path.Combine(app.FamilyTemplatePath, "..", "Templates", "Default_I_ENU.rte"));
        if (!File.Exists(template)) return;
        var seed = app.NewProjectDocument(template);
        try
        {
            var tag = Collect<FamilySymbol>(seed).FirstOrDefault(s => s.Category?.Id == new ElementId(BuiltInCategory.OST_DoorTags));
            if (tag == null) return;
            var family = seed.EditFamily(tag.Family);
            try
            {
                using var tx = new Transaction(family, "Create property segment tag");
                tx.Start();
                family.OwnerFamily.FamilyCategory = family.Settings.Categories.get_Item(BuiltInCategory.OST_SitePropertyLineSegmentTags);
                var lines = Collect<CurveElement>(family).Select(c => c.Id).ToList();
                if (lines.Count > 0) family.Delete(lines);
                var label = new FilteredElementCollector(family).WhereElementIsNotElementType().OfType<AnnotationLabel>().Single();
                var style = family.GetElement(label.GetTypeId());
                style.get_Parameter(BuiltInParameter.TEXT_SIZE).Set(.116 / 12);
                style.get_Parameter(BuiltInParameter.TEXT_FONT).Set("Arial");
                style.get_Parameter(BuiltInParameter.TEXT_STYLE_BOLD).Set(1);
                style.get_Parameter(BuiltInParameter.LINE_COLOR).Set(19 + 62 * 256 + 61 * 65536);
                if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Property tag creation failed.");
                family.SaveAs(TagPath, new SaveAsOptions { Compact = true });
            }
            finally { family.Close(false); }
        }
        finally { seed.Close(false); }
    }

    private static void CreateSegmentSchedule(Document doc)
    {
        var category = new ElementId(BuiltInCategory.OST_SitePropertyLineSegment);
        if (!ViewSchedule.IsValidCategoryForSchedule(category)) return;
        var schedule = ViewSchedule.CreateSchedule(doc, category);
        schedule.Name = "SG - Property line segments";
        var definition = schedule.Definition;
        definition.IsItemized = true;
        var fields = definition.GetSchedulableFields();
        foreach (var name in new[] { "Mark", "Distance", "N/S", "Bearing", "E/W", "Comments" })
        {
            var field = fields.FirstOrDefault(f => f.GetName(doc) == name);
            if (field != null) definition.AddField(field);
        }
    }

    private static Dictionary<string, Element> AssignKeys(Document doc, PropertyLine parcel, Analysis data)
    {
        var segments = parcel.GetDependentElements(new ElementCategoryFilter(BuiltInCategory.OST_SitePropertyLineSegment))
            .Select(doc.GetElement).Select(e => (Item: e, Box: e.get_BoundingBox(null))).ToList();
        double factor = LengthConverter.Convert(1, data.Unit, LengthUnit.InternationalFoot);
        var anchors = new Dictionary<string, Element>();
        foreach (var run in data.Runs)
        {
            double length = 0;
            foreach (var (a,b) in run.Points.Zip(run.Points.Skip(1)))
            {
                double x = (a.X + b.X) * factor, y = (a.Y + b.Y) * factor;
                int index = segments.FindIndex(s => Math.Abs(s.Box.Min.X + s.Box.Max.X - x) < .001 &&
                    Math.Abs(s.Box.Min.Y + s.Box.Max.Y - y) < .001);
                if (index < 0) continue;
                var segment = segments[index].Item;
                segments.RemoveAt(index);
                length += a.Distance(b);
                if (length >= run.Length / 2) anchors.TryAdd(run.Key, segment);
                var comments = segment.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (string.IsNullOrEmpty(comments.AsString()) || comments.AsString().StartsWith("SolidGround | ", StringComparison.Ordinal))
                    comments.Set($"SolidGround | {run.Key} | {run.Length:N1} ft total");
            }
        }
        return anchors;
    }
}
