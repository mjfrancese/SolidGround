using NetTopologySuite.Geometries;

namespace SolidGround.Core.SiteAnalysis;

public sealed record BoundaryRun(string Key, Coordinate[] Points, double Length, double Chord,
    string Bearing, double Radius, double Sweep, double Deviation, double TangentError);

public static class BoundaryRuns
{
    private static double Cross(double x, double y, double u, double v) => x * v - y * u;

    public static string Bearing(Coordinate a, Coordinate b)
    {
        double x = b.X - a.X, y = b.Y - a.Y;
        var ns = y >= 0 ? "N" : "S";
        var ew = x >= 0 ? "E" : "W";
        int degrees = (int)Math.Round(Math.Atan2(Math.Abs(x), Math.Abs(y)) * 180 / Math.PI);
        return degrees switch { 0 => ns, 90 => ew, _ => $"{ns} {degrees}° {ew}" };
    }

    // Distances are in the selected foot definition. Only annotation runs are grouped.
    public static IReadOnlyList<BoundaryRun> Describe(Coordinate[] ring, double feetPerInch)
    {
        int n = ring.Length - 1;
        Coordinate At(int i) => ring[(i + n) % n];
        double Turn(int i)
        {
            var a = At(i - 1); var b = At(i); var c = At(i + 1);
            double x = b.X - a.X, y = b.Y - a.Y, u = c.X - b.X, v = c.Y - b.Y;
            return Math.Atan2(Cross(x, y, u, v), x * u + y * v) * 180 / Math.PI;
        }
        var breaks = Enumerable.Range(0, n).Where(i => Math.Abs(Turn(i)) > 12).ToList();
        if (breaks.Count < 2) breaks = [0, n / 2];
        var result = new List<BoundaryRun>();
        double tolerance = .005 * feetPerInch;
        void Add(Coordinate[] p)
        {
            var first = p[0]; var last = p[^1];
            double chord = first.Distance(last), dx = last.X - first.X, dy = last.Y - first.Y;
            double length = p.Zip(p.Skip(1), (a, b) => a.Distance(b)).Sum();
            double straight = p.Max(a => Math.Abs(Cross(a.X - first.X, a.Y - first.Y, dx, dy))) / chord;
            void Record(string kind, double distance, double error, double radius = 0, double sweep = 0, double tangent = 0)
            {
                string key = kind + (result.Count(r => r.Key[0] == kind[0]) + 1);
                result.Add(new(key, p, distance, chord, Bearing(first, last), radius, sweep, error, tangent));
            }
            if (straight <= tolerance && length - chord <= tolerance)
            {
                Record("S", chord, straight);
                return;
            }
            if (p.Length >= 4)
            {
                // Fit on the perpendicular bisector, keeping both mapped endpoints fixed.
                Coordinate Center(double t) => new((first.X + last.X) / 2 - t * dy, (first.Y + last.Y) / 2 + t * dx);
                double Loss(double t)
                {
                    var c = Center(t);
                    double r = first.Distance(c);
                    return p.Sum(q => Math.Pow(q.Distance(c) - r, 2));
                }
                double lo = -10, hi = 10;
                for (int i = 0; i < 85; i++)
                {
                    double a = (2 * lo + hi) / 3, b = (lo + 2 * hi) / 3;
                    if (Loss(a) < Loss(b)) hi = b; else lo = a;
                }
                var center = Center((hi + lo) / 2);
                double radius = first.Distance(center), angle = 0, tangent = 0;
                double error = p.Max(q => Math.Abs(q.Distance(center) - radius));
                bool consistent = true;
                for (int i = 1; i < p.Length; i++)
                {
                    var edge = new LineSegment(p[i - 1], p[i]);
                    error = Math.Max(error, Math.Abs(edge.Distance(center) - radius));
                    double x = edge.P0.X - center.X, y = edge.P0.Y - center.Y;
                    double u = edge.P1.X - center.X, v = edge.P1.Y - center.Y;
                    double delta = Math.Atan2(Cross(x, y, u, v), x * u + y * v);
                    if (delta * angle < 0) consistent = false;
                    angle += delta;
                    double cosine = ((x + u) * (u - x) + (y + v) * (v - y)) / (2 * edge.MidPoint.Distance(center) * edge.Length);
                    tangent = Math.Max(tangent, Math.Asin(Math.Min(1, Math.Abs(cosine))) * 180 / Math.PI);
                }
                // Short bends keep the mapped length. Retain the candidate fit in the report.
                if (p.Length >= 5 && consistent && error <= tolerance && tangent <= 1)
                {
                    Record("C", radius * Math.Abs(angle), error, radius, angle * 180 / Math.PI, tangent);
                    return;
                }
                if (p.Length == 4 && consistent && error <= tolerance && tangent <= 1)
                {
                    Record("R", length, error, radius, angle * 180 / Math.PI, tangent);
                    return;
                }
                if (p[^2].Distance(last) > 2 * (length - p[^2].Distance(last)) / (p.Length - 2))
                {
                    Add(p[..^1]);
                    Add(p[^2..]);
                    return;
                }
            }
            Record("R", length, straight);
        }
        for (int i = 0; i < breaks.Count; i++)
        {
            int from = breaks[(i + breaks.Count - 1) % breaks.Count];
            int count = (breaks[i] - from + n) % n;
            Add(Enumerable.Range(from, count + 1).Select(At).ToArray());
        }
        return result;
    }
}
