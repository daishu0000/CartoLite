using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace CartoLite.Core;

public enum CrossingTrack { Unknown, Minor, Main }

public record Feature(long Id, string Kind, int Layer, Pt[] Points, IReadOnlyDictionary<string,string> Tags)
{
    public double WorldArea { get; init; }
    public Pt[][] Holes { get; init; } = [];
    public Pt? Anchor { get; init; }
    public bool FromRelation { get; init; }
    public CrossingTrack CrossingTrack { get; init; }
    public bool IsBridge => Tags.GetValueOrDefault("bridge") is "yes" or "boardwalk" or "cantilever" or
        "covered" or "low_water_crossing" or "movable" or "trestle" or "viaduct";
    public bool IsTunnel => HasTunnelTags(Tags);
    internal static bool HasTunnelTags(IReadOnlyDictionary<string,string> tags) =>
        tags.GetValueOrDefault("tunnel") is "yes" or "building_passage" or "avalanche_protector" ||
        tags.GetValueOrDefault("covered") == "yes";
    public string? Name => Tags.GetValueOrDefault("name") is string name && !string.IsNullOrWhiteSpace(name)
        ? name : Tags.GetValueOrDefault("name:zh");
    internal static bool HasAddress(IReadOnlyDictionary<string,string> tags) =>
        tags.ContainsKey("addr:housenumber") || tags.ContainsKey("addr:housename") ||
        tags.ContainsKey("addr:unit") || tags.ContainsKey("addr:flats");
}
public record Member(string Type, long Id, string Role);
public record Relation(long Id, Member[] Members, IReadOnlyDictionary<string,string> Tags);
public record Place(Pt Position, IReadOnlyDictionary<string,string> Tags);

public sealed class Map
{
    private readonly STRtree<Feature> index = new();
    public Box Bounds { get; }
    public IReadOnlyDictionary<long,Place> Places { get; }
    public IReadOnlyList<Relation> Relations { get; }
    public int Count => index.Count;
    public IReadOnlyList<string> InvalidRelations { get; }
    public int Missing { get; }
    public int SkippedAreas { get; }
    public string Examples { get; }

    internal Map(List<Feature> features, Box? bounds, Dictionary<long,Place> places,
        List<Relation> relations, int missing, int skipped, List<long> examples, List<string> issues)
    {
        InvalidRelations = issues;
        Places = places;
        Relations = relations;
        Missing = missing;
        SkippedAreas = skipped;
        Examples = string.Join(", ", examples);
        foreach (var f in features)
        {
            var b = Box.Around(f.Points);
            index.Insert(new Envelope(b.Left, b.Right, b.Top, b.Bottom), f);
        }
        index.Build();
        Bounds = bounds ?? Box.Around(features.SelectMany(f => f.Points));
    }

    public IEnumerable<Feature> Query(Pt min, Pt max) =>
        index.Query(new Envelope(min.X, max.X, min.Y, max.Y));
}

public static partial class Osm
{
    record Way(long Id, long[] Nodes, Dictionary<string,string> Tags);
    static long Id(XElement x, string name = "id") =>
        (long?)x.Attribute(name) ?? throw new InvalidDataException("缺少 " + name);

    public static Task<Map> LoadAsync(string path, IProgress<string>? progress, CancellationToken token) =>
        Task.Run(() =>
        {
            if (!Path.GetExtension(path).Equals(".osm", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("目前仅支持未压缩的 .osm XML 文件。");
            using var stream = File.OpenRead(path);
            return Read(stream, progress, token);
        }, token);

    public static Map Read(Stream stream, IProgress<string>? progress = null, CancellationToken token = default)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true });
        if (reader.MoveToContent() != XmlNodeType.Element || reader.Name != "osm" || reader["version"] != "0.6")
            throw new NotSupportedException("需要 OSM 0.6 XML 快照。");
        var nodes = new Dictionary<long,Pt>();
        var ways = new List<Way>();
        var places = new Dictionary<long,Place>();
        var relations = new List<Relation>();
        Box? bounds = null;
        int count = 0;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.Depth != 1 || reader.NodeType != XmlNodeType.Element) continue;
            if (++count % 3000 == 0) progress?.Report($"读取中 · {count:N0} 个元素");
            if (reader.Name == "bounds")
            {
                double Value(string key) => double.TryParse(reader[key], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
                double w = Value("minlon"), e = Value("maxlon"), s = Value("minlat"), n = Value("maxlat");
                if (w >= -180 && e <= 180 && w < e && s >= -90 && n <= 90 && s < n)
                    bounds = Box.Around([Pt.Project(w,n), Pt.Project(e,s)]);
                continue;
            }
            if (reader.Name is not ("node" or "way" or "relation")) continue;
            using var subtree = reader.ReadSubtree();
            var x = XElement.Load(subtree);
            var id = Id(x);
            var tags = new Dictionary<string,string>();
            foreach (var t in x.Elements("tag"))
                if ((string?)t.Attribute("k") is string key) tags[key] = (string?)t.Attribute("v") ?? "";
            switch (x.Name.LocalName)
            {
                case "node":
                    double lon = (double?)x.Attribute("lon") ?? double.NaN;
                    double lat = (double?)x.Attribute("lat") ?? double.NaN;
                    if (!(Math.Abs(lon) <= 180 && Math.Abs(lat) <= 90))
                        throw new InvalidDataException($"节点 {id} 坐标无效");
                    nodes[id] = Pt.Project(lon, lat);
                    if (tags.Count > 0) places[id] = new(nodes[id], tags);
                    break;
                case "way":
                    ways.Add(new(id, x.Elements("nd").Select(a => Id(a,"ref")).ToArray(), tags));
                    break;
                case "relation":
                    relations.Add(new(id, x.Elements("member").Select(a => new Member(
                        (string?)a.Attribute("type") ?? "", Id(a,"ref"), (string?)a.Attribute("role") ?? "")).ToArray(), tags));
                    break;
            }
        }

        progress?.Report($"解析 {ways.Count:N0} 条路径并建立空间索引");
        var features = new List<Feature>();
        var issues = new List<string>();
        var consumed = BuildRelations(ways, relations, nodes, features, issues, token);
        int missing = 0, skipped = 0;
        var examples = new List<long>();
        var crossingTracks = new Dictionary<long,CrossingTrack>();
        foreach (var way in ways)
        {
            token.ThrowIfCancellationRequested();
            var t = way.Tags;
            string? Tag(string k) => t.GetValueOrDefault(k);
            if (Tag("railway") is "rail" or "light_rail" or "narrow_gauge" or "subway" or "tram" or
                "disused" or "miniature" or "monorail" or "funicular")
            {
                var track = Tag("railway") is "disused" or "tram" or "miniature" ||
                    Tag("service") is "spur" or "siding" or "yard" ? CrossingTrack.Minor : CrossingTrack.Main;
                foreach (var node in way.Nodes)
                    if (places.TryGetValue(node,out var place) &&
                        place.Tags.GetValueOrDefault("railway") is ("crossing" or "level_crossing") &&
                        track > crossingTracks.GetValueOrDefault(node))
                        crossingTracks[node] = track;
            }
            string? area = Area(t);
            bool closed = way.Nodes.Length >= 4 && way.Nodes[0] == way.Nodes[^1];
            if (!closed && area is ("bridge" or "pier_area" or "breakwater_area" or "groyne_area" or "dam_area" or "platform_area" or "marina_area"))
                area = null;
            if (area is (null or "cemetery" or "wetland") && HasPoi(t) && Tag("area") != "no" && closed)
                area = "poi";
            bool tunnel = Feature.HasTunnelTags(t);
            var line = Tag("natural") == "tree_row" ? "tree_row" :
                Tag("highway") is string road and not ("platform" or "corridor" or "elevator") &&
                Tag("area") != "yes" && area != "bridge" ? road.Replace("_link","") :
                Tag("waterway") is "stream" or "river" or "canal" or "ditch" or "drain" ? "stream" : null;
            if (line == "construction")
                line = Tag("construction") == "pedestrian" ? "pedestrian_construction" : "road_construction";
            var infrastructure = InfrastructureLine(t,area,consumed,way.Id);
            if (line == "path" && Tag("bicycle") == "designated") line = "cycleway";
            int layer = int.TryParse(Tag("layer"), out var l) ? l :
                Tag("bridge") is not (null or "no") ? 1 : tunnel ? -1 : 0;
            var points = new List<Pt>();
            bool broken = false;
            void FinishLine()
            {
                if (points.Count < 2) return;
                if (line != null || infrastructure != null)
                {
                    var geometry = points.ToArray();
                    if (line != null) features.Add(new(way.Id,line,layer,geometry,t));
                    if (infrastructure != null) features.Add(new(way.Id,infrastructure,layer,geometry,t));
                }
                if (area == null && (Tag("ford") is "yes" or "stepping_stones" ||
                    Tag("leisure") == "slipway" || Tag("man_made") == "ceremonial_gate"))
                {
                    var geometry = new LineString(points.Select(point => new Coordinate(point.X,point.Y)).ToArray());
                    var center = new NetTopologySuite.LinearReferencing.LengthIndexedLine(geometry)
                        .ExtractPoint(geometry.Length/2);
                    var anchor = new Pt(center.X,center.Y);
                    features.Add(new(way.Id,"poi_line",layer,[anchor],t) { Anchor = anchor });
                }
            }
            foreach (var nid in way.Nodes)
            {
                if (nodes.TryGetValue(nid, out var p)) points.Add(p);
                else
                {
                    missing++;
                    if (examples.Count < 3) examples.Add(nid);
                    broken = true;
                    FinishLine();
                    points.Clear();
                }
            }
            FinishLine();
            if (area == null || consumed.Contains((way.Id, area))) continue;
            if (broken || points.Count < 4 || way.Nodes[0] != way.Nodes[^1] || points.Distinct().Take(3).Count() < 3)
                skipped++;
            else
            {
                var polygon = PolygonOf(points);
                if (polygon.IsValid) features.Add(AreaFeature(way.Id,area,t,polygon,false));
                else skipped++;
            }
        }
        foreach (var (id,place) in places)
        {
            var kind = place.Tags.GetValueOrDefault("natural") == "tree" ? "tree" : "point";
            var point = new Feature(id,kind,0,[place.Position],place.Tags)
            {
                Anchor = place.Position, CrossingTrack = crossingTracks.GetValueOrDefault(id)
            };
            if (kind == "tree" || HasPoi(place.Tags) || Feature.HasAddress(place.Tags) ||
                !string.IsNullOrWhiteSpace(point.Name)) features.Add(point);
        }
        if (features.Count == 0) throw new InvalidDataException($"没有可绘制的要素。缺失引用 {missing}，残缺面 {skipped}。");
        return new(features, bounds, places, relations, missing, skipped, examples, issues);
    }
}
