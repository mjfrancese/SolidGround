using Autodesk.Revit.DB;
using SolidGround.Core.Geometry;
using SolidGround.Core.Processing;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;

namespace SolidGround.Revit.Geometry;

/// <summary>Keep a horizontal creation sketch, then shape its native perimeter
/// vertices from the source lattice. No source points are moved or replaced.</summary>
internal sealed class TerrainCut
{
    internal List<CurveLoop> Profiles { get; } = [];
    private readonly List<XYZ> edgePoints = [];
    private readonly Dictionary<(double X, double Y), double> heights = [];
    private readonly double plane;
    internal ElevationGrid Source { get; }
    internal int StationCount => heights.Count;
    private readonly double retainedMinimum;
    internal double Plane => plane;

    private static (double, double) Key(XYZ p) => (Math.Round(p.X, 6), Math.Round(p.Y, 6));

    // The 2027.4 paired sketches exhibited repeated warnings within 0.2°
    // of horizontal, vertical and diagonal axes. This selects construction
    // only. The curve and its stations keep their actual coordinates.
    internal static bool UseEdgePoints(double dx, double dy)
    {
        double angle = Math.Atan2(dy, dx);
        double deviation = Math.Abs(Math.IEEERemainder(angle, Math.PI / 4));
        return deviation > 0 && deviation < .2 * Math.PI / 180;
    }

    internal TerrainCut(IList<CurveLoop> loops, ElevationGrid source, LocalCoordinateFrame frame, double minimum,
        IList<XYZ> points, double shortCurveTolerance)
    {
        Source = source;
        var unit = RevitUnitConversion.ToForgeTypeId(frame.OutputUnit);
        var horizontal = frame.ProjectedHorizontalReference.Unit.LinearUnit!.Value;
        double pitch = RevitUnitConversion.ToInternal(Math.Min(source.CellSizeX, source.CellSizeY), horizontal);
        retainedMinimum = plane = minimum;
        (double X, double Y)[]? retained = null;
        var rings = new List<List<XYZ>>();
        foreach (var loop in loops)
        {
            List<XYZ> ring = [];
            rings.Add(ring);
            foreach (Curve curve in loop)
            {
                int n = (int)Math.Ceiling(curve.Length / pitch);
                var a = curve.GetEndPoint(0);
                var b = curve.GetEndPoint(1);
                bool singleRun = UseEdgePoints(b.X - a.X, b.Y - a.Y);
                for (int i = 0; i < n; i++)
                {
                    var p = curve.Evaluate((double)i / n, true);
                    var xy = frame.ToSource(new LocalCoordinate(UnitUtils.ConvertFromInternalUnits(p.X, unit),
                        UnitUtils.ConvertFromInternalUnits(p.Y, unit), 0));
                    var sample = ElevationGridSampler.SampleCut(source, new Coordinate2D(xy.X, xy.Y));
                    if (sample is double z)
                    {
                        double height = UnitUtils.ConvertToInternalUnits(frame.ToLocal(new Coordinate3D(xy.X, xy.Y, z)).Elevation, unit);
                        heights[Key(p)] = height;
                        plane = Math.Min(plane, height);
                    }
                    if (singleRun && i > 0)
                    {
                        // At very close spacing Revit used one vertex for both
                        // inputs. Preserve the original sketch position and height.
                        retained ??= points.Select(q => (q.X, q.Y)).ToArray();
                        double x = p.X, y = p.Y;
                        if (!Array.Exists(retained, q => Math.Abs(q.X - x) <= shortCurveTolerance
                            && double.Hypot(q.X - x, q.Y - y) <= shortCurveTolerance))
                        {
                            edgePoints.Add(p);
                            continue;
                        }
                    }
                    ring.Add(p);
                }
            }
        }
        foreach (var ring in rings)
        {
            var loop = new CurveLoop();
            XYZ At(XYZ p) => new(p.X, p.Y, plane);
            for (int i = 0; i < ring.Count; i++)
                loop.Append(Line.CreateBound(At(ring[i]), At(ring[(i + 1) % ring.Count])));
            Profiles.Add(loop);
        }
    }

    internal void Shape(Toposolid top)
    {
        top.Document.Regenerate();
        // The combined overload sets the level offset from the lowest point, even
        // if the planar sketch is lower. Move the base first so negative offsets
        // cannot cut through the bottom. Restore every retained point below.
        double drop = retainedMinimum - plane;
        if (drop > 0)
        {
            var offset = top.get_Parameter(BuiltInParameter.TOPOSOLID_HEIGHTABOVELEVEL_PARAM);
            if (!offset.Set(offset.AsDouble() - drop))
                throw new InvalidOperationException("Revit could not lower the terrain base to the cut elevation.");
            top.Document.Regenerate();
        }
        var editor = top.GetSlabShapeEditor();
        if (edgePoints.Count > 0)
        {
            editor.AddPoints(edgePoints.Select(p => new XYZ(p.X, p.Y, plane)).ToList());
            top.Document.Regenerate();
        }
        var vertices = editor.SlabShapeVertices;
        int applied = 0;
        for (int i = 0; i < vertices.Size; i++)
        {
            var vertex = vertices.get_Item(i);
            if (heights.TryGetValue(Key(vertex.Position), out double z))
            {
                editor.ModifySubElement(vertex, z - plane);
                applied++;
            }
            else if (drop > 0)
                editor.ModifySubElement(vertex, vertex.Position.Z + drop - plane);
        }
        if (applied != heights.Count)
            throw new InvalidOperationException($"Revit matched {applied} of {heights.Count} terrain boundary elevations.");
    }
}
