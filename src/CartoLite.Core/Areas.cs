using NetTopologySuite.Geometries;

namespace CartoLite.Core;

public static partial class Osm
{
    static string? Area(Dictionary<string,string> tags)
    {
        string? Tag(string k) => tags.GetValueOrDefault(k);
        if (Tag("area") == "no") return null;
        if (Tag("man_made") == "bridge") return "bridge";
        if (Tag("man_made") is "pier" or "breakwater" or "groyne") return Tag("man_made") + "_area";
        if (Tag("waterway") == "dam") return "dam_area";
        if (Tag("building") is not (null or "no")) return "building";
        if (IsPlatform(tags) && (Tag("area") == "yes" || Tag("type") == "multipolygon")) return "platform_area";
        if (Tag("natural") == "water" || Tag("landuse") is "reservoir" or "basin" || Tag("waterway") == "riverbank")
            return "water";
        if (Tag("leisure") == "pitch") return "pitch";
        if (Tag("leisure") == "track") return "running";
        if (Tag("natural") == "wood" || Tag("landuse") == "forest") return "forest";
        if (Tag("natural") is "scrub" or "heath") return Tag("natural");
        if (Tag("natural") == "grassland" || Tag("landuse") is "grass" or "meadow" or "village_green") return "grass";
        if (Tag("landuse") is "orchard" or "vineyard" or "plant_nursery" or "allotments" or "farmland"
            or "commercial" or "retail" or "industrial" or "construction") return Tag("landuse");
        if (Tag("leisure") == "park") return "green";
        if (Tag("leisure") == "garden") return "garden";
        if (Tag("leisure") == "playground") return "playground";
        if (Tag("landuse") == "recreation_ground" || Tag("leisure") is "recreation_ground" or "sports_centre" or "stadium")
            return "recreation";
        if (Tag("amenity") is "parking" or "bicycle_parking" or "motorcycle_parking") return "parking";
        if (Tag("amenity") is "school" or "university" or "college" or "kindergarten" or "hospital" or "clinic"
            or "community_centre" || Tag("landuse") == "education") return "campus";
        if (Tag("landuse") == "residential") return "housing";
        if (Tag("landuse") == "railway") return "railway_land";
        if (Tag("leisure") == "marina") return "marina_area";
        if (HasPoi(tags) && (Tag("area") == "yes" || Tag("type") == "multipolygon")) return "poi";
        if (Tag("highway") is "pedestrian" or "footway" &&
            (Tag("area") == "yes" || Tag("type") == "multipolygon")) return "plaza";
        if (Tag("place") == "square") return "poi";
        if (Tag("landuse") == "cemetery") return "cemetery";
        if (Tag("natural") == "wetland") return "wetland";
        return null;
    }

    static bool HasPoi(IReadOnlyDictionary<string,string> tags) =>
        tags.ContainsKey("shop") || tags.ContainsKey("amenity") || tags.ContainsKey("tourism")
        || tags.GetValueOrDefault("railway") is "station" or "subway_entrance" or "halt" or
            "tram_stop" or "crossing" or "level_crossing"
        || tags.GetValueOrDefault("highway") is "bus_stop" or "elevator" or "services" or "rest_area"
        || tags.GetValueOrDefault("aerialway") == "station"
        || tags.GetValueOrDefault("natural") is "peak" or "volcano" or "saddle" or "cave_entrance" or "spring"
        || tags.GetValueOrDefault("waterway") is "waterfall" or "weir" or "dam" or "lock_gate"
        || tags.GetValueOrDefault("power") is "tower" or "pole" or "generator"
        || tags.GetValueOrDefault("landuse") == "quarry"
        || tags.ContainsKey("aeroway") || tags.ContainsKey("advertising") || tags.ContainsKey("barrier")
        || tags.ContainsKey("emergency") || tags.ContainsKey("entrance") || tags.ContainsKey("ford")
        || tags.ContainsKey("golf") || tags.ContainsKey("historic") || tags.ContainsKey("leisure")
        || tags.ContainsKey("man_made") || tags.ContainsKey("military") || tags.ContainsKey("mountain_pass")
        || tags.ContainsKey("office");

    static Polygon PolygonOf(IEnumerable<Pt> points) =>
        new(new LinearRing(points.Select(p => new Coordinate(p.X,p.Y)).ToArray()));

    static Feature AreaFeature(long id, string kind, Dictionary<string,string> tags, Polygon polygon, bool relation)
    {
        static Pt[] Points(LineString line) => line.Coordinates.Select(c => new Pt(c.X,c.Y)).ToArray();
        Pt? anchor = null;
        if (HasPoi(tags) || tags.ContainsKey("name") || tags.ContainsKey("name:zh") ||
            (kind == "building" && Feature.HasAddress(tags)))
        {
            var p = polygon.InteriorPoint;
            if (!p.IsEmpty && polygon.Contains(p)) anchor = new(p.X,p.Y);
        }
        int layer = (kind is "building" or "platform_area") &&
            int.TryParse(tags.GetValueOrDefault("layer"),out var explicitLayer) ? explicitLayer : 0;
        return new(id,kind,layer,Points(polygon.ExteriorRing),tags)
        {
            WorldArea = polygon.Area, Holes = polygon.Holes.Select(Points).ToArray(), Anchor = anchor, FromRelation = relation
        };
    }

    // Match node IDs, never rounded coordinates. Start anywhere on a closed chain.
    static IEnumerable<Polygon> Rings(List<Way> parts, Dictionary<long,Pt> nodes, CancellationToken token)
    {
        while (parts.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var ids = parts[^1].Nodes.ToList();
            parts.RemoveAt(parts.Count - 1);
            while (ids[0] != ids[^1])
            {
                token.ThrowIfCancellationRequested();
                int i = parts.FindIndex(w => w.Nodes[0] != w.Nodes[^1] &&
                    (w.Nodes[0] == ids[^1] || w.Nodes[^1] == ids[^1]));
                if (i < 0) throw new InvalidDataException($"环未闭合，端点 {ids[^1]}");
                var next = parts[i].Nodes;
                parts.RemoveAt(i);
                ids.AddRange((next[0] == ids[^1] ? next : next.Reverse()).Skip(1));
            }
            if (ids.Count < 4) throw new InvalidDataException("环顶点不足");
            var polygon = PolygonOf(ids.Select(id => nodes.TryGetValue(id,out var p) ? p :
                throw new InvalidDataException($"缺少节点 {id}")));
            if (!polygon.IsValid) throw new InvalidDataException("环自交或退化");
            yield return polygon;
        }
    }

    static HashSet<(long,string)> BuildRelations(List<Way> ways, List<Relation> relations,
        Dictionary<long,Pt> nodes, List<Feature> result, List<string> issues, CancellationToken token)
    {
        var consumed = new HashSet<(long,string)>();
        var byId = ways.ToDictionary(w => w.Id);
        foreach (var r in relations.Where(r => r.Tags.GetValueOrDefault("type") == "multipolygon"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var outer = new List<Way>();
                var inner = new List<Way>();
                foreach (var m in r.Members)
                {
                    if (m.Role is not ("inner" or "outer" or "")) continue;
                    if (m.Type != "way" || !byId.TryGetValue(m.Id,out var way) || way.Nodes.Length < 2)
                        throw new InvalidDataException($"缺少有效路径 {m.Id}");
                    (m.Role == "inner" ? inner : outer).Add(way);
                }
                if (outer.Count == 0) throw new InvalidDataException("缺少外环");
                var tags = new Dictionary<string,string>(r.Tags);
                if (Area(tags) == null && outer.FirstOrDefault(w => Area(w.Tags) != null) is Way source)
                    foreach (var pair in source.Tags) tags.TryAdd(pair.Key,pair.Value);
                if (Area(tags) is not string kind) continue;
                var shells = Rings(outer,nodes,token).OrderBy(p => p.Area)
                    .Select(p => (Shape:p, Holes:new List<LinearRing>())).ToArray();
                foreach (var hole in Rings(inner,nodes,token))
                {
                    int index = Array.FindIndex(shells,s => s.Shape.Covers(hole));
                    if (index < 0) throw new InvalidDataException("内环不在外环内");
                    shells[index].Holes.Add(hole.Shell);
                }
                var polygons = shells.Select(s => new Polygon(s.Shape.Shell,s.Holes.ToArray())).ToArray();
                if (!new MultiPolygon(polygons).IsValid) throw new InvalidDataException("多边形重叠或孔洞无效");
                var complete = polygons.Select(p => AreaFeature(r.Id,kind,tags,p,true)).ToArray();
                result.AddRange(complete);
                foreach (var member in r.Members.Where(m => m.Type == "way" && m.Role is "" or "outer" or "inner"))
                    consumed.Add((member.Id,kind));
            }
            catch (Exception ex) when (ex is InvalidDataException or TopologyException)
            {
                issues.Add($"关系 {r.Id} · {ex.Message}");
            }
        }
        return consumed;
    }
}
