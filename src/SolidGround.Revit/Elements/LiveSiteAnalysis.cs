using Autodesk.Revit.DB;
using SolidGround.Core.SiteAnalysis;
using SolidGround.Core.Units;
using N = NetTopologySuite.Geometries;

namespace SolidGround.Revit.Elements;

internal sealed record LivePage(string Sheet, string View, string Port, string Status, string[] Content);
internal sealed record RingStart(double X, double Y, bool Counterclockwise);
internal sealed record LiveSheets(Dictionary<string, LivePage> Pages, string Crs, string Source, double Dx, double Dy, string Shape, RingStart[] Starts,
    bool FromEditedSurface = false, SlopeGrid? Grid = null, string? Layout = null);

internal static partial class SiteDrawing
{
    // An elevation datum change alone cannot change grade. Ignore uniform Z offsets.
    private static string ShapeKey(Toposolid top, bool layoutOnly = false)
    {
        var vertices = top.GetSlabShapeEditor().SlabShapeVertices.Cast<SlabShapeVertex>().Select(v => v.Position).ToArray();
        double baseZ = vertices.Min(p => p.Z);
        var points = vertices.Select(p => ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6),
            layoutOnly ? 0L : (long)Math.Round((p.Z - baseZ) * 1e6))).Distinct().Order();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        foreach (var (x,y,z) in points) { writer.Write(x); writer.Write(y); writer.Write(z); }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream.ToArray()));
    }

    private static IEnumerable<(N.CoordinateZ, N.CoordinateZ, N.CoordinateZ)> RelativeFaces(Toposolid top, LengthUnit unit)
    {
        double factor = LengthConverter.Convert(1, LengthUnit.InternationalFoot, unit);
        double offset = top.get_Parameter(BuiltInParameter.TOPOSOLID_HEIGHTABOVELEVEL_PARAM).AsDouble()
            + ((Level)top.Document.GetElement(top.LevelId)).ProjectElevation;
        N.CoordinateZ Point(XYZ p) => new(p.X * factor, p.Y * factor, (p.Z - offset) * factor);
        foreach (var (a, b, c) in ElevationBands.Precise(top))
            if (ElevationBands.IsTop(a, b, c)) yield return (Point(a), Point(b), Point(c));
    }

    internal static SiteState UpdateAnalysis(Document doc, Toposolid top, PropertyLine parcel, ViewSheet sheet,
        SiteState state, bool parcelChanged)
    {
        var live = state.Live!;
        using var tx = new SubTransaction(doc);
        tx.Start();
        try
        {
            var shape = ShapeKey(top);
            if (!parcelChanged && shape == live.Shape)
            {
                tx.RollBack();
                return state;
            }
            double f = LengthConverter.Convert(1, LengthUnit.InternationalFoot, state.Unit);
            var factory = new N.GeometryFactory();
            var sketch = (Sketch)doc.GetElement(parcel.SketchId);
            var rings = sketch.Profile.Cast<CurveArray>().Select(loop =>
            {
                var coords = loop.Cast<Curve>().SelectMany(c => c.Tessellate().SkipLast(1))
                    .Select(p => new N.Coordinate(p.X * f, p.Y * f)).ToList();
                coords.Add(coords[0]);
                return factory.CreatePolygon(coords.ToArray());
            }).ToList();
            N.Geometry lot = rings[0];
            foreach (var ring in rings.Skip(1)) lot = lot.SymmetricDifference(ring);
            var extent = lot.EnvelopeInternal;
            int scale = Fit(Math.Max(extent.Width / 8, extent.Height / 6.75) * 12) / 12;
            var runs = new List<BoundaryRun>();
            // Sketch.Profile may reverse and rotate a ring when a property is moved.
            for (int i = 0; i < rings.Count; i++)
            {
                var points = rings[i].Coordinates;
                if (i < live.Starts.Length)
                {
                    var start = live.Starts[i];
                    if (NetTopologySuite.Algorithm.Orientation.IsCCW(points) != start.Counterclockwise)
                        Array.Reverse(points);
                    var center = rings[i].EnvelopeInternal.Centre;
                    var anchor = new N.Coordinate(center.X + start.X, center.Y + start.Y);
                    int first = Enumerable.Range(0, points.Length - 1).MinBy(k => points[k].Distance(anchor));
                    points = [.. points[first..^1], .. points[..(first + 1)]];
                }
                foreach (var run in BoundaryRuns.Describe(points, scale))
                    runs.Add(run with { Key = $"{run.Key[0]}{runs.Count(r => r.Key[0] == run.Key[0]) + 1}" });
            }
            N.CoordinateZ FeetPoint(XYZ p) => new(p.X * f, p.Y * f, p.Z * f);
            var faces = ElevationBands.Read(top).Where(t => ElevationBands.IsTop(t.A,t.B,t.C))
                .Select(t => (FeetPoint(t.A), FeetPoint(t.B), FeetPoint(t.C)));
            // A changed horizontal footprint cannot be differenced against the original mesh.
            var grid = live.Grid != null && live.Layout == ShapeKey(top, true)
                ? live.Grid.Update(RelativeFaces(top, state.Unit)) : null;
            var slopes = grid?.Map(lot) ?? SlopeMap.FromSurface(lot, live.Dx, live.Dy, faces);
            var plan = (ViewPlan)doc.GetElement(((Viewport)doc.GetElement(state.PlanPort)).ViewId);
            var next = DrawAnalysis(doc, new(lot, slopes, null, state.Unit, live.Crs, scale, runs),
                sheet.SheetNumber, live.Source, parcel, plan, shape, live, parcelChanged, grid, live.Layout);
            if (parcelChanged)
            {
                foreach (var (key, page) in next.Pages)
                    if ((key == "F" || key.StartsWith('D') && key != "D" && int.Parse(key[1..], System.Globalization.CultureInfo.InvariantCulture) > (runs.Count + 7) / 8)
                        && doc.GetElement(page.Status) is TextNote note)
                        note.Text = key == "F" ? "PRIOR PARCEL   |   Request new FEMA data" : "SUPERSEDED   |   See updated dimensions";
            }
            tx.Commit();
            return state with { Live = next };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            tx.RollBack();
            System.Diagnostics.Trace.TraceWarning("Site analysis refresh failed: {0}", ex.GetType().Name);
            foreach (var (key,page) in live.Pages)
                if ((parcelChanged || key == "S") && doc.GetElement(page.Status) is TextNote note)
                    note.Text = "UPDATE FAILED   |   Recreate analysis";
            return state;
        }
    }
}
