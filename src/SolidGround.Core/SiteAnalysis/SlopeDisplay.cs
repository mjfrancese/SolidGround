using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using Shape = NetTopologySuite.Geometries.Geometry;

namespace SolidGround.Core.SiteAnalysis;

/// <summary>Shared display edges only. Areas, directions and samples still come from SlopeMap.</summary>
public static class SlopeDisplay
{
    private sealed record Turn(int Band, bool Convex, int X, int Y);

    public static Shape[] Smooth(SlopeMap map)
    {
        double hx = map.PitchX / 2, hy = map.PitchY / 2;
        var turns = new Dictionary<Coordinate, List<Turn>>();
        var visits = new Dictionary<Coordinate, int>();
        var prepared = map.Bands.Select(PreparedGeometryFactory.Prepare).ToArray();
        var edges = new STRtree<Envelope>();
        for (int band = 0; band < map.Bands.Length; band++)
        {
            foreach (var polygon in Polygons(map.Bands[band]))
            foreach (var ring in polygon.InteriorRings.Prepend(polygon.ExteriorRing))
            {
                var points = ring.Coordinates;
                bool interiorLeft = Orientation.IsCCW(points) == (ring == polygon.ExteriorRing);
                for (int i = 0; i < points.Length - 1; i++)
                {
                    var p = points[i];
                    var edge = new Envelope(p, points[i + 1]);
                    edges.Insert(edge, edge);
                    // Count even clipped or straight edges. A third visit means
                    // another ring also depends on this exact contact point.
                    visits[p] = visits.GetValueOrDefault(p) + 1;
                    if (band == map.Bands.Length - 1) continue;
                    var a = points[i == 0 ? points.Length - 2 : i - 1];
                    var b = points[i + 1];
                    bool horizontalFirst = a.Y == p.Y && b.X == p.X;
                    if (!horizontalFirst && !(a.X == p.X && b.Y == p.Y)) continue;
                    double x = (horizontalFirst ? a : b).X - p.X;
                    double y = (horizontalFirst ? b : a).Y - p.Y;
                    // Both arms must reach a full cell. Keep clipped and partial edges intact.
                    if (Math.Abs(x) < hx * 1.999999 || Math.Abs(y) < hy * 1.999999) continue;
                    bool convex = (horizontalFirst ? x * y < 0 : x * y > 0) == interiorLeft;
                    if (!turns.TryGetValue(p, out var list)) turns[p] = list = [];
                    list.Add(new(band, convex, Math.Sign(x), Math.Sign(y)));
                }
            }
        }

        // Both rings must turn around the same quadrant. This excludes junctions,
        // diagonal point contacts, the parcel perimeter and unsupported cells.
        var corners = new List<(Coordinate P, Turn From, int To)>();
        foreach (var (p, pair) in turns)
        {
            if (pair.Count != 2 || visits[p] != 2) continue;
            var (a, b) = pair[0].Convex ? (pair[0], pair[1]) : (pair[1], pair[0]);
            if (!a.Convex || b.Convex || a.Band == b.Band || a.X != b.X || a.Y != b.Y) continue;
            var box = new Envelope(p, new Coordinate(p.X + a.X * hx, p.Y + a.Y * hy));
            // The two arms enclose the convex quadrant. It stays inside that
            // band unless another edge enters the open box. For any possible
            // crossing (including a hole), use the full coverage predicate.
            bool possibleCrossing = edges.Query(box).Any(e =>
                e.MinX < box.MaxX && e.MaxX > box.MinX && e.MinY < box.MaxY && e.MaxY > box.MinY);
            if (!possibleCrossing || prepared[a.Band].Covers(map.Bands[a.Band].Factory.ToGeometry(box)))
                corners.Add((p, a, b.Band));
        }

        // The triangle between midpoints has area hx*hy/2. Moving its middle
        // vertex toward the old corner scales that transfer linearly. Balance
        // the two directions for each color pair without moving any sample center.
        var counts = corners.CountBy(c => (c.From.Band, c.To)).ToDictionary();
        var cuts = new Dictionary<Coordinate, (Coordinate H, Coordinate V, Coordinate? Middle)>();
        foreach (var (p, from, to) in corners)
        {
            int reverse = counts.GetValueOrDefault((to, from.Band));
            if (reverse == 0) continue;
            double fraction = Math.Min(1, (double)reverse / counts[(from.Band, to)]);
            double x = from.X * hx, y = from.Y * hy;
            cuts[p] = (new(p.X + x, p.Y), new(p.X, p.Y + y),
                fraction == 1 ? null : new(p.X + x * fraction / 2, p.Y + y * fraction / 2));
        }

        LinearRing Round(LineString ring)
        {
            var points = ring.Coordinates;
            var path = new List<Coordinate>();
            void Append(Coordinate p)
            {
                if (path.Count == 0 || !path[^1].Equals2D(p, 1e-8)) path.Add(p);
            }
            for (int i = 0; i < points.Length - 1; i++)
            {
                var p = points[i];
                if (!cuts.TryGetValue(p, out var cut)) { Append(p); continue; }
                bool verticalNext = points[i + 1].X == p.X;
                Append(verticalNext ? cut.H : cut.V);
                if (cut.Middle != null) Append(cut.Middle);
                Append(verticalNext ? cut.V : cut.H);
            }
            if (path[^1].Equals2D(path[0], 1e-8)) path[^1] = path[0];
            else path.Add(path[0]);
            return ring.Factory.CreateLinearRing(path.ToArray());
        }

        Shape Rebuild(Shape g)
        {
            if (g.IsEmpty) return g;
            if (g is Polygon p) return g.Factory.CreatePolygon(Round(p.ExteriorRing), p.InteriorRings.Select(Round).ToArray());
            if (g is MultiPolygon m) return g.Factory.CreateMultiPolygon(m.Geometries.Select(p => (Polygon)Rebuild(p)).ToArray());
            if (g is GeometryCollection collection) return g.Factory.BuildGeometry(collection.Geometries.Select(Rebuild).ToList());
            return g;
        }
        return [.. map.Bands[..^1].Select(Rebuild), map.Bands[^1]];
    }

    private static IEnumerable<Polygon> Polygons(Shape g)
    {
        if (g.IsEmpty) yield break;
        if (g is Polygon p) yield return p;
        if (g is GeometryCollection collection)
            foreach (var child in collection.Geometries)
            foreach (var part in Polygons(child)) yield return part;
    }
}
