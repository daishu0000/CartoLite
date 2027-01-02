using CartoLite.Core;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    // OSM Carto water.mss: river widths start at z8, stream widths at z12.
    static readonly double[] RiverWidths = [.7,1.2,1.5,1.8,2.3,3,4.5,6,8,10,12];
    static readonly double[] StreamWidths = [.8,1.4,2,2.5,3,3.5,4];

    static double RiverWidth(int zoom) => RiverWidths[Math.Clamp(zoom - 8,0,RiverWidths.Length - 1)];

    static double WaterwayWidth(Feature feature, double zoom, double fallback)
    {
        int z = (int)zoom;
        var waterway = feature.Tags.GetValueOrDefault("waterway");
        if (waterway == "river" && z >= 8) return RiverWidth(z);
        if (z < 12) return fallback;

        double stream = StreamWidths[Math.Min(z - 12,StreamWidths.Length - 1)];
        return waterway switch
        {
            "stream" => stream,
            "canal" => stream * 1.4,
            "ditch" or "drain" => z switch { < 15 => stream * .75, < 17 => 2, _ => 3 },
            _ => fallback
        };
    }
}
