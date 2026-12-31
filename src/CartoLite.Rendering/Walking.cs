using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    readonly record struct RoadStroke(SKColor Fill, double Width, SKColor? Edge, double Border,
        float[]? Pattern = null, SKStrokeCap Cap = SKStrokeCap.Round);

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
        if (f.Kind is not ("footway" or "path" or "steps"))
            return new(b.Fill,Math.Max(.7,b.Width*scale),b.Edge,.8);

        var access = f.Tags.GetValueOrDefault("foot");
        if (access is null or "unknown") access = f.Tags.GetValueOrDefault("access");
        bool restricted = access is "no" or "private";
        if (restricted && zoom < 15) return default;
        var color = restricted ? new SKColor(187,187,187) : b.Fill;
        SKColor? edge = zoom >= 15 ? b.Edge?.WithAlpha(102) : null;
        if (f.Kind == "steps")
            return new(color,zoom >= 15 ? 3 : .7,edge,1,[2,1],SKStrokeCap.Butt);

        // Surface classes follow carto_highway_int_surface in functions.sql.
        double width = zoom switch { <15 => .7, <16 => 1, <19 => 1.3, _ => 1.6 };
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
        return new(color,width,edge,1,pattern);
    }
}
