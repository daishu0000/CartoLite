using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    enum RoadCasing { None, Bridge, StreetBridge, PathTunnel, RoadTunnel }

    readonly record struct RoadStroke(SKColor Fill, double Width, SKColor? Edge, double Border,
        float[]? Pattern = null, SKStrokeCap Cap = SKStrokeCap.Round,
        RoadCasing Casing = RoadCasing.None, SKColor? Underlay = null, double UnderlayWidth = 0);

    // Carto roads.mss: pedestrian is a street, footway/path are dashed, and
    // steps need butt caps so adjacent treads remain visibly separated.
    static RoadStroke LineStyle(Feature f, Brush b, double zoom, double scale)
    {
        var stroke = GroundLineStyle(f,b,zoom,scale);
        if (f.Kind == "pedestrian_construction") return stroke;
        if (!f.IsTunnel || stroke.Width == 0) return stroke;
        if (f.Kind is "cycleway" or "footway" or "path" or "steps" or "bridleway" or "track")
        {
            return stroke with { Edge = b.Edge, Casing = RoadCasing.PathTunnel };
        }
        if (Streets.ContainsKey(f.Kind))
        {
            if (stroke.Edge == null) return stroke;
        }
        else if (zoom < 14) return default;
        return stroke with
        {
            Fill = TunnelFill(f.Kind,b.Fill), Cap = SKStrokeCap.Butt, Casing = RoadCasing.RoadTunnel
        };
    }

    static SKColor TunnelFill(string kind, SKColor fill)
    {
        int shift = kind switch
        {
            "motorway" or "trunk" or "primary" => 10,
            "secondary" or "tertiary" => 5,
            "residential" or "unclassified" => -5,
            "living_street" => 3,
            _ => 0
        };
        if (shift == 0) return fill;
        if (kind == "living_street") fill = new(237,237,237);
        fill.ToHsl(out var hue,out var saturation,out var lightness);
        return SKColor.FromHsl(hue,saturation,Math.Clamp(lightness+shift,0,100),fill.Alpha);
    }

    static RoadStroke GroundLineStyle(Feature f, Brush b, double zoom, double scale)
    {
        if (f.Kind == "pedestrian_construction")
        {
            var (baseWidth, dashWidth) = zoom switch
            {
                < 15 => (3d,2d),
                < 16 => (5d,3.8d),
                < 17 => (6d,4.8d),
                _ => (b.Width,7d)
            };
            return new(b.Fill,dashWidth,null,0,zoom < 16 ? [6,4] : [8,6],SKStrokeCap.Butt,
                Underlay: b.Edge,UnderlayWidth: baseWidth);
        }
        if (Streets.ContainsKey(f.Kind)) return StreetStyle(f,b,(int)zoom);
        if (f.Kind is "track" or "bridleway")
        {
            if (zoom < 13 || (zoom < 15 && f.Tags.GetValueOrDefault("access") is ("no" or "private"))) return default;
            bool track = f.Kind == "track";
            double w = track ? zoom < 15 ? .5 : 1.5 : zoom < 15 ? .3 : 1.2;
            double padding = track && zoom >= 15 && f.Tags.GetValueOrDefault("tracktype") is "grade1" or "grade2" ? .625 : 1;
            bool bridge = f.IsBridge && !f.IsTunnel && zoom >= 14;
            return new(b.Fill,w,bridge || zoom >= 15 ? b.Edge : null,padding,
                Casing: bridge ? RoadCasing.Bridge : RoadCasing.None);
        }
        bool cycleway = f.Kind == "cycleway";
        if (!cycleway && f.Kind is not ("footway" or "path" or "steps"))
            return new(b.Fill,Math.Max(.7,b.Width*scale),b.Edge,.8);

        var access = f.Tags.GetValueOrDefault(cycleway ? "bicycle" : "foot");
        if (access is null or "unknown") access = f.Tags.GetValueOrDefault("access");
        bool restricted = access is "no" or "private" or "permit" or "agricultural" or "forestry" or "agricultural;forestry";
        if (restricted && zoom < 15) return default;
        var restrictedColor = cycleway ? new SKColor(153,153,255) : new SKColor(187,187,187);
        var color = restricted ? restrictedColor : b.Fill;
        var casing = f.IsBridge && !f.IsTunnel && zoom >= 14 ? RoadCasing.Bridge : RoadCasing.None;
        SKColor? edge = casing == RoadCasing.Bridge ? b.Edge : zoom >= 15 ? b.Edge?.WithAlpha(102) : null;
        if (f.Kind == "steps")
            return new(color,zoom >= 15 ? 3 : .7,edge,1,[2,1],SKStrokeCap.Butt,casing);

        // Surface classes follow carto_highway_int_surface in functions.sql.
        double width = cycleway
            ? zoom switch { <15 => .7, <18 => .9, <19 => 1, _ => 1.3 }
            : zoom switch { <15 => .7, <16 => 1, <19 => 1.3, _ => 1.6 };
        float[] pattern = zoom < 15 ? [1,3] : f.Tags.GetValueOrDefault("surface") switch
        {
            "paved" or "asphalt" or "cobblestone" or "cobblestone:flattened" or "sett" or "concrete" or
            "concrete:lanes" or "concrete:plates" or "paving_stones" or "metal" or "wood" or "unhewn_cobblestone"
                => zoom < 16 ? [2,3.5f] : zoom < 17 ? [3,3.5f] : [3,3],
            "unpaved" or "compacted" or "dirt" or "earth" or "fine_gravel" or "grass" or "grass_paver" or
            "gravel" or "ground" or "mud" or "pebblestone" or "salt" or "sand" or "woodchips" or "clay" or
            "ice" or "snow" => [1,4],
            _ => zoom < 16 ? [1,3,2,4] : [1,4,2,3]
        };
        return new(color,width,edge,1,pattern,Casing: casing);
    }
}
