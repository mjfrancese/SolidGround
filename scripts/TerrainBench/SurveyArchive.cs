using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using SolidGround.Core.Geometry;
using SolidGround.Core.Transformations;

internal static class SurveyArchive
{
    // USGS 10.5066/P13NOW9E v2. These FileGDB offsets and non-null fields
    // belong only to the pinned archive. No general FileGDB support implied.
    private sealed record Check(double Lon, double Lat, double Z, int Project, string Cover, int Row, int End);

    internal static void Run(bool export)
    {
        const string stem = "Checkpoints_3DEP_2004_2025";
        using var stream = File.OpenRead($"artifacts/ground/{stem}.zip");
        if (Convert.ToHexString(SHA256.HashData(stream)) != "416C403018C6A0F1C5E0C6F73BF783787B9E7396408EA18B37F4FB4929554822")
            throw new InvalidDataException("Expected the December 2025 USGS v2 archive.");
        stream.Position = 0;
        using var archive = new ZipArchive(stream);
        byte[] Read(string suffix)
        {
            using var entry = archive.GetEntry($"{stem}.gdb/a0000000d.gdbtab{suffix}")!.Open();
            using var buffer = new MemoryStream();
            entry.CopyTo(buffer);
            return buffer.ToArray();
        }
        var b = Read("le");
        var offsets = Read("lx");
        var candidates = new List<object>();
        var tree = new STRtree<Check>();
        for (int row = 0; row < BitConverter.ToInt32(offsets, 8); row++)
        {
            int start = BitConverter.ToInt32(offsets, 16 + row * 5);
            if (start == 0) continue;
            int end = start + 4 + BitConverter.ToInt32(b, start);
            int i = start + 6;
            long Varint()
            {
                long value = 0;
                int shift = 0;
                do
                {
                    value |= (long)(b[i] & 127) << shift;
                    shift += 7;
                } while (b[i++] >= 128);
                return value;
            }
            int length = (int)Varint(), finish = i + length;
            if (Varint() != 9) throw new InvalidDataException("Expected a PointZ.");
            double Axis(int origin) => (Varint() - 1) / BitConverter.ToDouble(b, 703) + BitConverter.ToDouble(b, origin);
            double lon = Axis(687), lat = Axis(695);
            // Use the published updated NAVD88 field, not quantized shape Z.
            i = finish;
            int idLength = (int)Varint();
            i += idLength;
            int coverLength = (int)Varint();
            string cover = System.Text.Encoding.UTF8.GetString(b, i, coverLength);
            var p = new Check(lon, lat, BitConverter.ToDouble(b, end - 12), BitConverter.ToInt32(b, end - 4), cover, row + 1, end);
            if (export && cover is "VVA" or "NVA")
            {
                // In this pinned archive the three reference strings are length-prefixed
                // ASCII. Read backwards from the fixed numeric fields after the units.
                int cursor = end - 36;
                string ReferenceField()
                {
                    int stop = cursor;
                    while (b[cursor - 1] is >= 32 and < 127) cursor--;
                    int size = stop - cursor;
                    if (b[--cursor] != size) throw new InvalidDataException("Unexpected survey units.");
                    return System.Text.Encoding.ASCII.GetString(b, cursor + 1, size);
                }
                var unit = ReferenceField();
                cursor -= 4;
                int verticalEpsg = BitConverter.ToInt32(b, cursor);
                _ = ReferenceField();
                cursor -= 4;
                var geoid = ReferenceField();
                candidates.Add(new { lon, lat, z = p.Z, project = p.Project, cover, id = p.Row,
                    unit, verticalEpsg, geoid, originalHeight = BitConverter.ToDouble(b, end - 20) });
            }
            tree.Insert(new Envelope(lon, lon, lat, lat), p);
        }
        if (tree.Count != 145299) throw new InvalidDataException("Incomplete survey archive.");
        if (export)
        {
            File.WriteAllText("artifacts/ground/candidates.json", JsonSerializer.Serialize(candidates));
            return;
        }
        // Original QC table from the project's report. The two additional
        // observations have a different geoid basis from the consolidated file.
        const string supplement = "artifacts/ground/original044.dbf";
        byte[] qc = File.Exists(supplement) ? File.ReadAllBytes(supplement) : [];
        if (qc.Length > 0 && Convert.ToHexString(SHA256.HashData(qc)) != "C862782E6F8278EBF52FA56EBE23B639601A6148B82DDEC2F019FADAC0150A82")
            throw new InvalidDataException("Unexpected project QC table.");
        var results = new Dictionary<string, object>();
        foreach (string file in Directory.GetFiles("artifacts/field/input", "???.json").Order())
        {
            byte[] bytes = File.ReadAllBytes(file);
            using var doc = JsonDocument.Parse(bytes);
            var j = doc.RootElement;
            int epsg = j.GetProperty("epsg").GetInt32(), zone = epsg - 26900;
            string wkt = File.ReadAllText("tests/SolidGround.Tests/Fixtures/example-site-synthetic.prj")
                .Replace("15N", $"{zone}N", StringComparison.Ordinal)
                .Replace("26915", $"{epsg}", StringComparison.Ordinal)
                .Replace("-93.0", $"{zone * 6 - 183}.0", StringComparison.Ordinal);
            // Project the NAD83(2011) geographic values onto the study's GRS80
            // grid. No epoch or realization adjustment is available in this study.
            string geographic = wkt[wkt.IndexOf("GEOGCS[", StringComparison.Ordinal)..wkt.IndexOf("PROJECTION[", StringComparison.Ordinal)].TrimEnd().TrimEnd(',');
            var transform = ProjNetHorizontalCoordinateTransformFactory.Create(geographic, wkt);
            LinearRing Ring(JsonElement a) => new([.. a.EnumerateArray().Select(v => new Coordinate(v[0].GetDouble(), v[1].GetDouble()))]);
            var polygon = new Polygon(Ring(j.GetProperty("ring")), j.TryGetProperty("holes", out var holes)
                ? [.. holes.EnumerateArray().Select(Ring)] : []);
            var box = new Envelope();
            foreach (var c in polygon.Coordinates)
            {
                var ll = transform.Inverse(new Coordinate2D(c.X, c.Y));
                box.ExpandToInclude(ll.X, ll.Y);
            }
            box.ExpandBy(.01);
            var matches = new List<object>();
            foreach (var p in tree.Query(box))
            {
                var xy = transform.Forward(new Coordinate2D(p.Lon, p.Lat));
                var point = new Point(xy.X, xy.Y);
                if (!polygon.Contains(point)) continue;
                // Matched rows contain original NAD83(2011) UTM metric
                // coordinates. Cross-check the projected archive geometry.
                int e = p.End;
                double x = BitConverter.ToDouble(b, e - 36), y = BitConverter.ToDouble(b, e - 28);
                if (BitConverter.ToInt32(b, e - 56) != 6329 + zone || BitConverter.ToInt32(b, e - 46) != 5703 ||
                    Math.Abs(x - xy.X) > .01 || Math.Abs(y - xy.Y) > .01 || !polygon.Contains(new Point(x, y)))
                    throw new InvalidDataException("Review survey coordinate reference before comparison.");
                var date = DateTime.FromOADate(BitConverter.ToDouble(b, e - 73)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                matches.Add(new { x, y, p.Z, p.Project, p.Cover, p.Row, date, original = BitConverter.ToDouble(b, e - 20),
                    clearance = polygon.Boundary.Distance(new Point(x, y)) });
            }
            if (epsg == 26918 && qc.Length > 0)
            {
                for (int i = 193; i + 112 <= qc.Length; i += 112)
                {
                    string Field(int offset, int length) => System.Text.Encoding.ASCII.GetString(qc, i + offset, length).Trim();
                    double Value(int offset) => double.Parse(Field(offset, 19), CultureInfo.InvariantCulture);
                    double x = Value(5), y = Value(24);
                    var point = new Point(x, y);
                    if (polygon.Contains(point))
                        matches.Add(new { x, y, Z = Value(43), Cover = Field(62, 50), supplemental = Field(1, 4),
                            clearance = polygon.Boundary.Distance(point) });
                }
            }
            var code = Path.GetFileNameWithoutExtension(file);
            if (matches.Count > 0) Console.WriteLine($"{code} {matches.Count}");
            results.Add(code, new { hash = Convert.ToHexString(SHA256.HashData(bytes)), matches });
        }
        Console.WriteLine($"{tree.Count} checkpoints, {results.Count} properties");
        File.WriteAllText("artifacts/ground/inside.json", JsonSerializer.Serialize(results));
    }
}
