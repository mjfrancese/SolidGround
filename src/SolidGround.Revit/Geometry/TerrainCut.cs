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
    private readonly Dictionary<(double X, double Y), double> heights = [];
    private readonly double plane;
    internal int StationCount => heights.Count;
    private readonly double retainedMinimum;
    internal double Plane => plane;

    private static (double, double) Key(XYZ p) => (Math.Round(p.X, 6), Math.Round(p.Y, 6));

    internal TerrainCut(IList<CurveLoop> loops, ElevationGrid source, LocalCoordinateFrame frame, double minimum)
    {
        var unit = RevitUnitConversion.ToForgeTypeId(frame.OutputUnit);
        var horizontal = frame.ProjectedHorizontalReference.Unit.LinearUnit!.Value;
        double pitch = RevitUnitConversion.ToInternal(Math.Min(source.CellSizeX, source.CellSizeY), horizontal);
        retainedMinimum = plane = minimum;
        var rings = new List<List<XYZ>>();
        foreach (var loop in loops)
        {
            List<XYZ> ring = [];
            rings.Add(ring);
            foreach (Curve curve in loop)
            {
                int n = (int)Math.Ceiling(curve.Length / pitch);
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
