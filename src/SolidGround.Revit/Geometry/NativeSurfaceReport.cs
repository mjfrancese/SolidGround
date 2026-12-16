using Autodesk.Revit.DB;
using SolidGround.Core.Accuracy;
using SolidGround.Core.Geometry;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;
using SolidGround.Revit.Diagnostics;

namespace SolidGround.Revit.Geometry;

internal static class NativeSurfaceReport
{
    internal static string Describe(Toposolid top, ElevationGrid grid, LocalCoordinateFrame frame)
    {
        try
        {
            var comparison = SurfaceMeshComparison.Measure(grid, ReadFacets(top, frame));
            string coverage = FormattableString.Invariant(
                $"Revit mesh: {comparison.Measured} measured, {comparison.Gaps} uncovered, {comparison.OutsideSupport} over missing or excluded centers.");
            static double Inches(double meters) => LengthConverter.Convert(meters, LengthUnit.Meter, LengthUnit.InternationalFoot) * 12;
            string errors = comparison.Worst is { } worst && comparison.RmsMeters is double rms
                ? FormattableString.Invariant($"Maximum difference {Inches(Math.Abs(worst.SignedResidual)):G4} in at zero-based row {worst.Row}, column {worst.Column}. RMS {Inches(rms):G4} in.")
                : "No measurable mesh. Elevation error is unknown.";
            string summary = coverage + " " + errors;
            AddInLog.Info(summary);
            return summary;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            AddInLog.Error("The terrain was created but the Revit mesh could not be measured.", ex);
            return "Revit surface comparison unavailable. Check model elevations before use.";
        }
    }

    internal static IEnumerable<SurfaceFacet> ReadFacets(Toposolid top, LocalCoordinateFrame frame)
    {
        var unit = RevitUnitConversion.ToForgeTypeId(frame.OutputUnit);
        double Convert(double value) => UnitUtils.ConvertFromInternalUnits(value, unit);
        Coordinate3D Source(XYZ p) => frame.ToSource(new LocalCoordinate(Convert(p.X), Convert(p.Y), Convert(p.Z)));
        using var options = new Options();
        using var geometry = top.get_Geometry(options);
        foreach (var solid in geometry.OfType<Solid>())
        {
            foreach (Face face in solid.Faces)
            {
                using var mesh = face.Triangulate();
                for (int i = 0; i < mesh.NumTriangles; i++)
                {
                    var triangle = mesh.get_Triangle(i);
                    yield return new SurfaceFacet(Source(triangle.get_Vertex(0)), Source(triangle.get_Vertex(1)), Source(triangle.get_Vertex(2)));
                }
            }
        }
    }
}
