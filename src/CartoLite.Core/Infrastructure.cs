using System.Globalization;

namespace CartoLite.Core;

public static partial class Osm
{
    static bool IsPlatform(IReadOnlyDictionary<string,string> tags)
    {
        string? Tag(string key) => tags.GetValueOrDefault(key);
        if (Tag("highway") != "platform" && Tag("railway") != "platform") return false;
        if (Tag("location") == "underground" ||
            Tag("tunnel") is "yes" or "building_passage" or "avalanche_protector") return false;
        return Tag("subway") != "yes" || !(BelowGround("layer") || BelowGround("level"));

        bool BelowGround(string key) =>
            double.TryParse(Tag(key),NumberStyles.Float,CultureInfo.InvariantCulture,out var level) && level < 0;
    }

    static string? InfrastructureLine(IReadOnlyDictionary<string,string> tags, string? area,
        HashSet<(long,string)> consumed, long id)
    {
        string? Tag(string key) => tags.GetValueOrDefault(key);
        var water = Tag("waterway");
        var structure = Tag("man_made");
        var waterfront = water == "dam" ? water : structure;
        if (waterfront is "dam" or "pier" or "breakwater" or "groyne")
        {
            var areaKind = waterfront + "_area";
            return area == areaKind || consumed.Contains((id,areaKind)) ? null : waterfront + "_line";
        }
        if (water is "weir" or "lock_gate") return water + "_line";
        if (Tag("route") == "ferry") return "ferry_line";
        if (IsPlatform(tags))
            return area == "platform_area" || consumed.Contains((id,"platform_area")) || Feature.HasTunnelTags(tags)
                ? null : "platform_line";
        if (Tag("railway") is "rail" or "tram" or "light_rail" or "narrow_gauge" or
            "funicular" or "subway" or "monorail" or "miniature" or "disused" or "construction") return "railway_line";
        if (Tag("aerialway") is "cable_car" or "gondola" or "mixed_lift" or "goods" or "chair_lift" or
            "drag_lift" or "t-bar" or "j-bar" or "platter" or "rope_tow" or "zip_line") return "aerialway_line";
        if (Tag("power") is "line" or "minor_line") return "power_line";
        if (Tag("natural") == "cliff") return "cliff_line";
        if (Tag("barrier") is "fence" or "wall" or "retaining_wall" or "hedge" or "city_wall" or
            "guard_rail" or "ditch" or "handrail" or "chain" || Tag("historic") == "citywalls")
            return "barrier_line";
        return null;
    }
}
