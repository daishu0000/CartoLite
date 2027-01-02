using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    // OpenStreetMap Carto 6.1.0, style/roads.mss. Each row starts at its
    // first visible zoom. Values include BOTH casings and persist past the last zoom.
    static readonly Dictionary<string,(int First,double[] Widths)> Streets = new()
    {
        ["motorway"] = (6,[.4,.8,1,1.4,1.9,2,3.5,6,6,10,10,18,21,27,33]),
        ["trunk"] = (6,[.4,.6,1,1.4,1.9,1.9,3.5,6,6,10,10,18,21,27]),
        ["primary"] = (8,[1,1.4,1.8,1.8,3.5,5,5,10,10,18,21,27]),
        ["secondary"] = (9,[1,1.1,1.1,3.5,5,5,9,10,18,21,27]),
        ["tertiary"] = (10,[.7,.7,2.5,4,5,9,10,18,21,27]),
        ["motorway_link"] = (12,[1.5,4,4,7.8,7.8,12,13,16,17]),
        ["trunk_link"] = (12,[1.5,4,4,7.8,7.8,12,13,16]),
        ["primary_link"] = (12,[1.5,4,4,7.8,7.8,12,13,16]),
        ["secondary_link"] = (12,[1.5,4,4,7,7,12,13,16]),
        ["tertiary_link"] = (12,[1.5,3,3,7,7,12,13,16]),
        ["residential"] = (12,[.5,2.5,3,5,6,12,13,17]),
        ["unclassified"] = (12,[.8,2.5,3,5,6,12,13,17]),
        ["living_street"] = (13,[2,3,5,6,12,13,17]),
        ["pedestrian"] = (14,[3,5,6,12,13,17]),
        ["road"] = (14,[2,2,3.5,7,8.5,11]),
        ["service"] = (14,[2,2,3.5,7,8.5,11,12]),
        ["minor-service"] = (16,[2,3.5,4.75,5.5,8.5])
    };

    static RoadStroke StreetStyle(Feature f, Brush b, int z, string kind)
    {
        string casingKind = kind;
        string? highway = f.Tags.GetValueOrDefault("highway");
        if (highway != null && highway.EndsWith("_link",StringComparison.Ordinal) && Streets.ContainsKey(highway))
        {
            if (z < 10) return default;
            if (z >= 12) kind = highway;
        }
        if (kind == "service" && (f.Tags.GetValueOrDefault("service") is "parking_aisle" or "driveway" or "drive-through"
            || f.Tags.GetValueOrDefault("leisure") == "slipway")) kind = "minor-service";

        var (first,widths) = Streets[kind];
        if (z < first) return default;
        double outer = widths[Math.Min(z-first,widths.Length-1)];
        if (z < 12 || z == 12 && kind is "residential" or "unclassified")
            return new(b.Fill,outer,null,0);

        bool bridge = f.IsBridge && !f.IsTunnel;
        bool major = casingKind is "motorway" or "trunk" or "primary";
        double border = (bridge,major,casingKind) switch
        {
            (true,true,_) or (true,_, "secondary") when z >= 13 =>
                z switch { 13 => .5, 14 => .6, 15 or 16 => .75, _ => 1 },
            (true,true,_) => .5,
            (true,_,_) => z switch { 12 => .1, 13 or 14 => .5, 15 or 16 => .75, _ => .8 },
            (_,true,_) => z switch { <=13 => .5, 14 => .6, 15 or 16 => .7, _ => 1 },
            (_,_, "secondary") => z switch { 12 => .3, 13 or 14 => .35, 15 or 16 => .7, _ => 1 },
            _ => z switch { 12 => .3, 13 => .5, 14 => .55, 15 or 16 => .6, _ => .8 }
        };
        return new(b.Fill,outer-2*border,bridge ? SKColors.Black : b.Edge,border,
            Casing: bridge ? RoadCasing.StreetBridge : RoadCasing.None);
    }
}
