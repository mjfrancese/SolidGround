using System.Text.Json;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using Shape = NetTopologySuite.Geometries.Geometry;

namespace SolidGround.Core.SiteAnalysis;

public sealed record FloodZone(string Name, Shape Area);
public sealed record FloodScreen(string Status, DateTimeOffset Checked, IReadOnlyList<FloodZone> Zones,
    string[] Panels, int Revisions, int Amendments, double Unmapped)
{
    public const string Source = "FEMA National Flood Hazard Layer";
    public const string Service = "https://hazards.fema.gov/arcgis/rest/services/public/NFHL/MapServer/";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static FloodScreen Missing(Shape lot, string reason) =>
        new(reason, DateTimeOffset.UtcNow, [], [], 0, 0, lot.Area);

    // Called only by the explicit FEMA action. Send geometry, never address or owner attributes.
    public static async Task<FloodScreen> FetchAsync(Shape lot, int epsg, Coordinate origin, double factor)
    {
        var rings = new List<double[][]>();
        void Add(LineString ring, bool shell)
        {
            var coords = ring.Coordinates;
            if (NetTopologySuite.Algorithm.Orientation.IsCCW(coords) == shell) Array.Reverse(coords);
            rings.Add(coords.Select(p => new[] { origin.X + p.X / factor, origin.Y + p.Y / factor }).ToArray());
        }
        for (int i = 0; i < lot.NumGeometries; i++)
        {
            var polygon = (Polygon)lot.GetGeometryN(i);
            Add(polygon.ExteriorRing, true);
            foreach (var hole in polygon.InteriorRings) Add(hole, false);
        }
        var geometry = JsonSerializer.Serialize(new { rings, spatialReference = new { wkid = epsg } });
        var responses = new Dictionary<int, JsonElement>();
        try
        {
            foreach (var (layer, fields) in new[] { (28, "FLD_ZONE,ZONE_SUBTY"), (3, "FIRM_PAN,PANEL_TYP,EFF_DATE"), (1, "OBJECTID"), (34, "OBJECTID") })
            {
                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["geometry"] = geometry, ["inSR"] = epsg.ToString(System.Globalization.CultureInfo.InvariantCulture), ["outSR"] = epsg.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["geometryType"] = "esriGeometryPolygon", ["spatialRel"] = "esriSpatialRelIntersects",
                    ["outFields"] = fields, ["returnGeometry"] = layer == 28 ? "true" : "false", ["f"] = "json"
                });
                async Task<JsonElement> Query()
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, $"{Service}{layer}/query") { Content = new StringContent(await form.ReadAsStringAsync().ConfigureAwait(false), System.Text.Encoding.UTF8, "application/x-www-form-urlencoded") };
                    request.Headers.UserAgent.ParseAdd("SolidGround/0.1");
                    using var response = await Client.SendAsync(request).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
                try { responses[layer] = await Query().ConfigureAwait(false); }
                catch (HttpRequestException ex) when (ex.StatusCode == null)
                {
                    // NFHL has reset otherwise valid read requests during the six-site checks.
                    responses[layer] = await Query().ConfigureAwait(false);
                }
            }
            return Read(lot, epsg, origin, factor, responses);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException
            or KeyNotFoundException or ArgumentException or TopologyException or FormatException)
        {
            return Missing(lot, ex is HttpRequestException or TaskCanceledException ? "FEMA service unavailable" : "Incomplete FEMA data");
        }
    }

    public static FloodScreen Read(Shape lot, int epsg, Coordinate origin, double factor, IDictionary<int, JsonElement> data)
    {
        foreach (int id in new[] { 28, 3, 1, 34 })
            if (!data[id].TryGetProperty("features", out _) ||
                data[id].TryGetProperty("exceededTransferLimit", out var more) && more.GetBoolean())
                return Missing(lot, "Incomplete FEMA response");
        var features = data[28].GetProperty("features");
        if (features.GetArrayLength() == 0) return Missing(lot, "No mapped coverage returned");
        if (data[28].GetProperty("spatialReference").GetProperty("wkid").GetInt32() != epsg)
            return Missing(lot, "FEMA coordinate mismatch");
        var cuts = new List<FloodZone>();
        foreach (var item in features.EnumerateArray())
        {
            var attr = item.GetProperty("attributes");
            string name = attr.GetProperty("FLD_ZONE").GetString() ?? "Unknown";
            if (attr.TryGetProperty("ZONE_SUBTY", out var subtype) && subtype.GetString() is string detail)
                name += " · " + detail;
            Shape area = lot.Factory.CreatePolygon();
            foreach (var ring in item.GetProperty("geometry").GetProperty("rings").EnumerateArray())
            {
                var coords = ring.EnumerateArray().Select(p => new Coordinate((p[0].GetDouble() - origin.X) * factor,
                    (p[1].GetDouble() - origin.Y) * factor)).ToArray();
                var polygon = lot.Factory.CreatePolygon(coords);
                if (lot.EnvelopeInternal.Intersects(polygon.EnvelopeInternal))
                    area = area.SymmetricDifference(polygon.Intersection(lot));
            }
            cuts.Add(new(name, area));
        }
        var zones = cuts.GroupBy(c => c.Name).Select(g => new FloodZone(g.Key, UnaryUnionOp.Union(g.Select(z => z.Area).ToList())))
            .OrderByDescending(v => v.Area.Area).ToArray();
        double covered = UnaryUnionOp.Union(zones.Select(v => v.Area).ToList()).Area;
        if (zones.Sum(z => z.Area.Area) - covered > .001) return Missing(lot, "Overlapping FEMA zones");
        var panels = data[3].GetProperty("features").EnumerateArray().Select(p => p.GetProperty("attributes"))
            .Where(p => !p.GetProperty("PANEL_TYP").ToString().Contains("Not Printed", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.GetProperty("FIRM_PAN") + "   |   " + (p.GetProperty("EFF_DATE").TryGetInt64(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture) : "Date unknown")).ToArray();
        return new("FEMA layer check", DateTimeOffset.UtcNow, zones, panels, data[1].GetProperty("features").GetArrayLength(),
            data[34].GetProperty("features").GetArrayLength(), Math.Max(0, lot.Area - covered));
    }
}
