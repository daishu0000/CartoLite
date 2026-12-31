using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    enum RoadCasing { None, Bridge, Tunnel }

    readonly record struct RoadStroke(SKColor Fill, double Width, SKColor? Edge, double Border,
        float[]? Pattern = null, SKStrokeCap Cap = SKStrokeCap.Round,
        RoadCasing Casing = RoadCasing.None);

    // Carto roads.mss: pedestrian is a street, footway/path are dashed, and
    // steps need butt caps so adjacent treads remain visibly separated.
    static RoadStroke LineStyle(Feature f, Brush b, double zoom, double scale)
    {
        if (f.Kind == "pedestrian")
        {
            double outer = zoom switch { <15 => 3, <16 => 5, <17 => 6, <18 => 12, <19 => 13, _ => 17 };
            double border = zoom < 15 ? .55 : zoom < 17 ? .6 : .8;
            return new(b.Fill,outer-2*border,b.Edge,border);
        }
        bool cycleway = f.Kind == "cycleway";
        if (!cycleway && f.Kind is not ("footway" or "path" or "steps"))
            return new(b.Fill,Math.Max(.7,b.Width*scale),b.Edge,.8);

        var access = f.Tags.GetValueOrDefault(cycleway ? "bicycle" : "foot");
        if (access is null or "unknown") access = f.Tags.GetValueOrDefault("access");
        bool restricted = access is "no" or "private";
        if (cycleway && access is "permit" or "agricultural" or "forestry" or "agricultural;forestry")
            restricted = true;
        if (restricted && zoom < 15) return default;
        var restrictedColor = cycleway ? new SKColor(153,153,255) : new SKColor(187,187,187);
        var color = restricted ? restrictedColor : b.Fill;
        SKColor? edge = zoom >= 15 ? b.Edge?.WithAlpha(102) : null;
        if (f.Kind == "steps")
            return new(color,zoom >= 15 ? 3 : .7,edge,1,[2,1],SKStrokeCap.Butt);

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
        var casing = RoadCasing.None;
        if (cycleway)
        {
            var bridge = f.Tags.GetValueOrDefault("bridge");
            var tunnel = f.Tags.GetValueOrDefault("tunnel");
            if (zoom >= 14 && bridge is ("yes" or "boardwalk" or "cantilever" or "covered" or
                "low_water_crossing" or "movable" or "trestle" or "viaduct"))
                casing = RoadCasing.Bridge;
            else if (tunnel is "yes" or "building_passage" or "avalanche_protector" ||
                f.Tags.GetValueOrDefault("covered") == "yes")
                casing = RoadCasing.Tunnel;
        }
        return new(color,width,casing == RoadCasing.None ? edge : b.Edge,1,pattern,Casing: casing);
    }
}
