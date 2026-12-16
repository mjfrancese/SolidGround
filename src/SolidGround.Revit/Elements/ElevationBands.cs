using Autodesk.Revit.DB;
using SolidGround.Core.Units;
using System.Text.Json;

namespace SolidGround.Revit.Elements;

internal sealed class SiteUpdater(AddInId id) : IUpdater
{
    public UpdaterId GetUpdaterId() => new(id, new Guid("62c3b006-522e-460c-933e-5764e36cd941"));
    public string GetUpdaterName() => "SolidGround site drawing";
    public string GetAdditionalInformation() => "Refresh terrain colors and sheet annotations.";
    public ChangePriority GetChangePriority() => ChangePriority.FreeStandingComponents;

    public void Execute(UpdaterData data)
    {
        var doc = data.GetDocument();
        var changed = data.GetModifiedElementIds();
        foreach (var surface in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>()
            .Where(s => s.ApplicationId == SiteState.Key).ToArray())
        {
            var state = JsonSerializer.Deserialize<SiteState>(surface.ApplicationDataId)!;
            if (doc.GetElement(state.Top) is Toposolid top && doc.GetElement(state.Parcel) is PropertyLine parcel &&
                (changed.Contains(top.Id) || changed.Contains(parcel.Id)) && doc.GetElement(state.Sheet) is ViewSheet sheet)
                SiteDrawing.Refresh(doc, top, parcel, sheet, surface, state);
        }
    }
}

internal sealed record SiteState(string Top, string Parcel, string Sheet, string PlanPort, string IsoPort,
    double Datum, LengthUnit Unit, string Vertical, int Retained, string[] Ink, string? IndexLines = null)
{
    internal const string Key = "SolidGround.SiteBands.1";
}

internal static class ElevationBands
{
    // Triangulating a nominally vertical skirt can produce a small positive XY area.
    internal static bool IsTop(XYZ a, XYZ b, XYZ c) => (b - a).CrossProduct(c - a).Normalize().Z > 1e-5;

    internal static Color Shade(int index, int count)
    {
        Color[] colors = [new(132,185,189),new(169,207,196),new(202,224,195),new(224,231,187),
            new(244,223,166),new(239,193,128),new(228,160,108)];
        return colors[count == 1 ? 3 : (int)Math.Round(index * 6d / (count - 1))];
    }

    internal static List<(XYZ A, XYZ B, XYZ C)> Read(Toposolid top)
    {
        var triangles = new List<(XYZ, XYZ, XYZ)>();
        using var options = new Options();
        using var geo = top.get_Geometry(options);
        foreach (var solid in geo.OfType<Solid>())
            foreach (Face face in solid.Faces)
            {
                using var mesh = face.Triangulate();
                for (int i = 0; i < mesh.NumTriangles; i++)
                {
                    var t = mesh.get_Triangle(i);
                    triangles.Add((t.get_Vertex(0), t.get_Vertex(1), t.get_Vertex(2)));
                }
            }
        return triangles;
    }

    internal static Dictionary<int, List<XYZ>> Draw(Document doc, DirectShape surface, DirectShape? indexLines,
        List<(XYZ A, XYZ B, XYZ C)> triangles, Func<XYZ, double> Band, int start, int bands)
    {
        var candidates = new Dictionary<int, List<XYZ>>();
        var materials = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .ToDictionary(m => m.Name, m => m.Id);
        ElementId MaterialId(int k)
        {
            var color = Shade(k - start, bands);
            string name = $"SG - Elevation {color.Red}-{color.Green}-{color.Blue}";
            if (!materials.TryGetValue(name, out var id))
            {
                id = Material.Create(doc, name);
                ((Material)doc.GetElement(id)).Color = color;
                materials.Add(name, id);
            }
            return id;
        }
        List<XYZ> Clip(List<XYZ> vertices, double level, bool above)
        {
            var outputRing = new List<XYZ>();
            for (int i = 0; i < vertices.Count; i++)
            {
                var a = vertices[i]; var b = vertices[(i + 1) % vertices.Count]; double lo = Band(a), hi = Band(b);
                if (above ? lo >= level : lo <= level) outputRing.Add(a);
                if ((lo < level && hi > level) || (lo > level && hi < level)) outputRing.Add(a + (b - a) * ((level - lo) / (hi - lo)));
            }
            return outputRing;
        }
        var builders = new Dictionary<ElementId, TessellatedShapeBuilder>();
        TessellatedShapeBuilder For(ElementId id)
        {
            if (builders.TryGetValue(id, out var current)) return current;
            var builder = new TessellatedShapeBuilder { Target = TessellatedShapeBuilderTarget.Mesh, Fallback = TessellatedShapeBuilderFallback.Salvage };
            builder.OpenConnectedFaceSet(false); builders.Add(id, builder); return builder;
        }
        var curves = new List<GeometryObject>();
        var major = new List<GeometryObject>();
        double area = 0, bandArea = 0;
        void Add(List<XYZ> poly, ElementId id)
        {
            for (int i = 1; i + 1 < poly.Count; i++)
            {
                var a = poly[0]; var b = poly[i]; var c = poly[i + 1];
                var cross = (b - a).CrossProduct(c - a);
                if (cross.GetLength() < 1e-10) continue;
                For(id).AddFace(new TessellatedFace(new List<XYZ> { a, b, c }, id));
                if (IsTop(a, b, c)) bandArea += cross.Z / 2;
            }
        }
        foreach (var (a, b, c) in triangles)
        {
            var sign = (b - a).CrossProduct(c - a).Z;
            if (!IsTop(a, b, c)) { Add([a, b, c], ElementId.InvalidElementId); continue; }
            area += sign / 2;
            List<XYZ> verts = [a, b, c];
            double low = verts.Min(Band), high = verts.Max(Band);
            for (int k = (int)Math.Floor(low); k <= Math.Floor(high); k++)
            {
                var band = Clip(Clip(verts, k, true), k + 1, false);
                if (band.Count >= 3) Add(band, MaterialId(k));
            }
            for (int k = (int)Math.Floor(low * 5) + 1; k < high * 5; k++)
            {
                var edge = Clip(verts, k / 5d, true).Where(v => Math.Abs(Band(v) - k / 5d) < 1e-7).ToList();
                if (edge.Count == 2 && edge[0].DistanceTo(edge[1]) > doc.Application.ShortCurveTolerance)
                {
                    var line = Line.CreateBound(edge[0], edge[1]);
                    if (k % 5 != 0) { curves.Add(line); continue; }
                    major.Add(line);
                    if (!candidates.TryGetValue(k / 5, out var list)) candidates[k / 5] = list = [];
                    list.Add((edge[0] + edge[1]) * .5);
                }
            }
        }
        var objects = new List<GeometryObject>(); bool invalid = false;
        foreach (var builder in builders.Values)
        {
            builder.CloseConnectedFaceSet(); builder.Build();
            using var outputMesh = builder.GetBuildResult();
            objects.AddRange(outputMesh.GetGeometricalObjects()); invalid |= outputMesh.HasInvalidData;
        }

        if (invalid || Math.Abs(area - bandArea) > 1e-6 * Math.Max(1, area))
            throw new InvalidOperationException("Revit could not build the full elevation display.");
        // The first family revision used a single display object for all lines.
        if (indexLines is null) curves.AddRange(major);
        else indexLines.SetShape(major);
        objects.AddRange(curves);
        surface.SetShape(objects);
        return candidates;
    }
}
