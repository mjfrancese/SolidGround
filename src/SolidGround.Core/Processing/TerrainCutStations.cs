using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

namespace SolidGround.Core.Processing;

/// <summary>One outline station: its local horizontal position and its local grid height in the frame's output
/// unit, or no height when no valid source pixel supports it.</summary>
public readonly record struct TerrainCutStation(LocalCoordinate2D Position, double? Elevation);

/// <summary>
/// The outline stations a toposolid's horizontal cut sketch receives. Each outline segment is divided into
/// equal steps no longer than the grid pitch; every station takes its height from
/// <see cref="ElevationGridSampler.SampleCut"/>. The Revit add-in places its stations on its own sketch curves
/// and uses <see cref="Count"/> and <see cref="Height"/> here; <see cref="Generate"/> repeats the same
/// division offline so accuracy scoring can include the surface Revit actually builds.
/// </summary>
public static class TerrainCutStations
{
    /// <summary>The number of equal steps that keep every station on a segment no farther apart than
    /// <paramref name="pitch"/>. Both values use one unit. Stations sit at step <c>0</c> through
    /// <c>count - 1</c>; the segment's end is the next segment's first station.</summary>
    public static int Count(double segmentLength, double pitch) => (int)Math.Ceiling(segmentLength / pitch);

    /// <summary>The station's local height, in <paramref name="frame"/>'s output unit, at local horizontal
    /// position (<paramref name="x"/>, <paramref name="y"/>), or <see langword="null"/> without valid support.</summary>
    public static double? Height(ElevationGrid source, LocalCoordinateFrame frame, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frame);
        var xy = frame.ToSource(new LocalCoordinate(x, y, 0));
        return ElevationGridSampler.SampleCut(source, new Coordinate2D(xy.X, xy.Y)) is double z
            ? frame.ToLocal(new Coordinate3D(xy.X, xy.Y, z)).Elevation
            : null;
    }

    /// <summary>
    /// Every station of <paramref name="outline"/> (each polygon's shell, then its holes; each ring closed from its
    /// last vertex to its first). Segment lengths, the pitch and station positions are computed in
    /// <paramref name="workingUnit"/>, the unit the host divides its curves in (Revit: the international foot),
    /// so the step counts match the host's own.
    /// </summary>
    public static IReadOnlyList<TerrainCutStation> Generate(
        LocalBoundary outline, ElevationGrid source, LocalCoordinateFrame frame, LengthUnit workingUnit)
    {
        ArgumentNullException.ThrowIfNull(outline);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frame);
        LengthUnit output = frame.OutputUnit;
        LengthUnit horizontal = frame.ProjectedHorizontalReference.Unit.LinearUnit!.Value;
        double pitch = LengthConverter.Convert(Math.Min(source.CellSizeX, source.CellSizeY), horizontal, workingUnit);
        double In(double value) => LengthConverter.Convert(value, output, workingUnit);
        double Out(double value) => LengthConverter.Convert(value, workingUnit, output);
        List<TerrainCutStation> stations = [];
        foreach (LocalBoundaryPolygon polygon in outline.Polygons)
        {
            foreach (LocalBoundaryRing ring in polygon.Holes.Prepend(polygon.Shell))
            {
                IReadOnlyList<LocalCoordinate2D> vertices = ring.Vertices;
                for (int k = 0; k < vertices.Count; k++)
                {
                    LocalCoordinate2D start = vertices[k], end = vertices[(k + 1) % vertices.Count];
                    double ax = In(start.X), ay = In(start.Y), bx = In(end.X), by = In(end.Y);
                    int n = Count(double.Hypot(bx - ax, by - ay), pitch);
                    for (int i = 0; i < n; i++)
                    {
                        double t = (double)i / n;
                        double x = Out(ax + (t * (bx - ax))), y = Out(ay + (t * (by - ay)));
                        stations.Add(new TerrainCutStation(new LocalCoordinate2D(x, y), Height(source, frame, x, y)));
                    }
                }
            }
        }
        return stations.AsReadOnly();
    }
}
