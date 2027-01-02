using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

[Flags]
public enum Layers
{
    None = 0, Land = 1, Green = 2, Water = 4, Buildings = 8, Roads = 16, Labels = 32, Poi = 64,
    All = Land | Green | Water | Buildings | Roads | Labels | Poi
}

public sealed partial class Renderer
{
    static Layers Group(Feature f) => f.Kind switch
    {
        "water" or "stream" or "marina_area" or "ferry_line" or "pier_area" or "breakwater_area" or "groyne_area" or "dam_area" or
        "pier_line" or "breakwater_line" or "groyne_line" or "dam_line" or "weir_line" or "lock_gate_line" => Layers.Water,
        "building" => Layers.Buildings,
        "green" or "pitch" or "running" or "grass" or "garden" or "recreation" or "playground" or
        "forest" or "scrub" or "heath" or "orchard" or "vineyard" or "plant_nursery" or "farmland" or
        "allotments" or "cemetery" or "wetland" or "tree" or "tree_row" => Layers.Green,
        "campus" or "housing" or "parking" or "commercial" or "retail" or "industrial" or "construction" or "railway_land" => Layers.Land,
        "point" or "poi" or "poi_line" => Layers.Labels,
        _ => Layers.Roads
    };

    public record Label(string Text, SKRect Bounds, float Size, SKColor Color, int Lines, bool AlongRoad);
    public IReadOnlyList<Label> Labels { get; private set; } = [];
    public int MissingGlyphs { get; private set; }

    // Carto addressing.mss, amenity-points.mss and placenames.mss.
    record TypeStyle(int Rank, int Size, int WrapEm, string Ink, int Offset = 0, bool Bold = false,
        bool BusStop = false, float LineSpacing = 0, bool Oblique = false,
        float Margin = 1.5f, float HaloRadius = 1, bool KeepShortNamesTogether = false,
        byte? Opacity = null, int? WrapWidth = null);

    static TypeStyle? BridgeText(double zoom, double area)
    {
        if (zoom < 12 || area is <= 125 or > 768000) return null;
        int size = area switch { >16000 => 14, >4000 => 13, >1000 => 12, >250 => 11, _ => 10 };
        float spacing = size switch { 10 => -1.2f, 11 => -1.35f, 12 => -1.65f, 13 => -1.8f, _ => -1.95f };
        return new(2,size,3,"#000000",LineSpacing:spacing,Margin:.3f*size,HaloRadius:.1f*size,
            KeepShortNamesTogether:true);
    }
    static TypeStyle? PointStyle(Feature f, double z, double area)
    {
        string? Tag(string key) => f.Tags.GetValueOrDefault(key);
        if (Tag("place") == "square")
            return z >= 17 ? new(2,11,4,"#000000",LineSpacing:-.8f,Margin:7,
                HaloRadius:1.5f,Opacity:255,WrapWidth:45) : null;
        // Carto roads-area-text-name uses full-strength black ink without a halo.
        if (f.Kind == "plaza")
            return z >= 15 && area is > 3000 and < 768000
                ? new(2,11,3,"#000000",LineSpacing:-1.7f,HaloRadius:0,Opacity:255,WrapWidth:30) : null;
        if (f.Kind == "platform_area")
            return z >= 15 && area is > 3000 and < 768000 && Tag("covered") != "yes"
                ? new(2,11,3,"#000000") : null;
        if (f.Kind == "railway_land") return null;
        if (Tag("amenity") == "fountain")
            return z >= 17 ? new(3,10,3,"#576ddf",z >= 18 ? 10 : 4,LineSpacing: -1.5f) : null;
        if (Tag("amenity") == "toilets") return null;
        if (Tag("amenity") == "ferry_terminal")
            return z >= 15 ? new(3,10,3,"#5d3b9e",10,LineSpacing:-1.5f,Oblique:true,Margin:0) : null;
        if (Tag("tourism") == "information")
        {
            var information = Tag("information");
            return information switch
            {
                "office" when z >= 17 => new(3,10,3,"#734a08",11,LineSpacing: -1.5f),
                "audioguide" or "guidepost" or "map" or "tactile_map" or "terminal" when z >= 19 =>
                    new(3,10,3,"#000000",11,LineSpacing: -1.5f),
                _ => null
            };
        }
        if (Tag("historic") == "memorial")
        {
            int minimum = Tag("memorial") switch
            {
                "bust" or "stele" or "stone" => 18,
                "blue_plaque" or "plaque" => 19,
                _ => 17
            };
            return z >= minimum ? new(3,10,3,"#734a08",11,LineSpacing: -1.5f) : null;
        }
        if (Tag("historic") == "monument")
            return z >= 16 ? new(3,10,3,"#734a08",11,LineSpacing: -1.5f) : null;
        if (PoiText(f) is PoiLabel rule)
        {
            if (z < rule.Zoom) return null;
            if (rule.Style == "station") return new(1,z >= 16 ? 11 : 10,3,rule.Color,10,true);
            if (rule.Style == "tram_stop") return new(1,10,3,rule.Color,10);
            int dy = rule.Style switch {
                "bus_stop" => 9, "hospital" or "bicycle_rental" => 10,
                "pharmacy" or "dentist" or "doctors" => 12, "bar" => 13, _ => 11
            };
            return new(3,10,3,rule.Color,dy,BusStop: rule.Style == "bus_stop");
        }
        if (f.Kind is "industrial" or "cemetery" or "wetland") return null;
        if (f.Kind == "building")
            return z >= 14 && (z >= 17 || area > 3000) && area < 4000000
                ? new(5,11,2,"#444444") : null;
        if (f.Kind != "point")
        {
            if (z < 10 || (area <= 3000 && z < 17)) return null;
            int size = area > 48000 ? 15 : area > 12000 ? 12 : 10;
            return new(2,size,3,f.Kind switch {
                "water" => "#4d80b3", "green" or "pitch" or "running" => "#236b30", "campus" => "#4b4b00",
                "forest" => "#46673b", "housing" => "#616161", _ => "#555555"
            });
        }
        if (Tag("place") is string place)
            return place switch {
                "city" or "town" => z >= 7 && z < 15 ? new(0,15,6,"#222222",Bold:true) : null,
                "suburb" => z >= 12 && z < 17 ? new(0,11,5,"#222222") : null,
                "quarter" => z >= 14 && z < 17 ? new(0,11,5,"#222222") : null,
                "neighbourhood" => z >= 15 && z < 20 ? (z >= 16 ? new(0,12,5,"#777777") : new(0,10,5,"#222222")) : null,
                _ => z >= 14 ? new(0,11,5,"#222222") : null
            };
        if (Tag("amenity") is "college" or "university" or "school" or "kindergarten")
            return z >= 15 ? new(2,10,3,"#4b4b00") : null;
        if (Tag("public_transport") == "stop_position" || Tag("highway") == "traffic_signals") return null;
        return z >= 17 ? new(6,10,3,"#555555") : null;
    }

    void DrawLabels(SKCanvas canvas, SKBitmap bitmap, View view, Map map, Layers layers, SKRect credit)
    {
        const int buffer = 320;
        var features = map.Query(view.World(-buffer,-buffer),view.World(view.Width+buffer,view.Height+buffer))
            .Where(f => (f.Anchor.HasValue || f.Tags.ContainsKey("oneway") || f.Tags.GetValueOrDefault("junction") == "roundabout" || !string.IsNullOrWhiteSpace(f.Name)) &&
                (f.Kind is "point" or "poi" or "poi_line" || layers.HasFlag(Group(f))))
            .OrderBy(f => f.Id).ThenBy(f => f.Points[0].X).ThenBy(f => f.Points[0].Y).ToArray();
        using var layout = new Layout(canvas,bitmap,view,credit);
        bool showLabels = layers.HasFlag(Layers.Labels);
        static int StationOrder(Feature f) => f.Tags.GetValueOrDefault("railway") switch
        {
            "station" => 0,
            "halt" or "tram_stop" => 1,
            _ => 2
        };
        var named = features.Where(f => f.Kind != "poi_line" && f.Anchor.HasValue && !string.IsNullOrWhiteSpace(f.Name));
        double screenArea = view.Scale * view.Scale;
        if (showLabels)
        {
            // Carto gives railway stations first choice of space in the stations layer.
            foreach (var stop in named.Where(f => StationOrder(f) < 2)
                .OrderBy(StationOrder).ThenByDescending(f => f.WorldArea))
            {
                if (PointStyle(stop,view.Zoom,stop.WorldArea*screenArea) is TypeStyle style)
                    layout.Place(stop.Name!.Trim(),view.Screen(stop.Anchor!.Value),style);
            }
            foreach (var bridge in named.Where(f => f.Kind == "bridge").OrderByDescending(f => f.WorldArea))
            {
                if (BridgeText(view.Zoom,bridge.WorldArea*screenArea) is TypeStyle style)
                    layout.Place(bridge.Name!.Trim(),view.Screen(bridge.Anchor!.Value),style);
            }
        }
        if (layers.HasFlag(Layers.Poi)) DrawIcons(layout,features,view);
        if (!showLabels) return;
        foreach (var terminal in named.Where(f => f.Tags.GetValueOrDefault("amenity") == "ferry_terminal")
            .OrderByDescending(f => f.WorldArea))
        {
            if (PointStyle(terminal,view.Zoom,terminal.WorldArea*screenArea) is TypeStyle style)
                layout.Place(terminal.Name!.Trim(),view.Screen(terminal.Anchor!.Value),style);
        }
        // Reserve the square's interior label before placing nearby road names.
        foreach (var square in named.Where(f => f.Tags.GetValueOrDefault("place") == "square")
            .OrderByDescending(f => f.WorldArea))
        {
            if (PointStyle(square,view.Zoom,square.WorldArea*screenArea) is TypeStyle style)
                layout.Place(square.Name!.Trim(),view.Screen(square.Anchor!.Value),style);
        }
        DrawRoadNames(layout,features,view);
        DrawRailwayNames(layout,features,view);
        var candidates = named.Where(f => f.Kind != "bridge" && StationOrder(f) == 2 &&
                f.Tags.GetValueOrDefault("amenity") != "ferry_terminal" &&
                f.Tags.GetValueOrDefault("place") != "square")
            .Select(f => (Feature:f, Style:PointStyle(f,view.Zoom,f.WorldArea*screenArea)))
            .Where(a => a.Style != null).OrderBy(a => a.Style!.Rank).ThenByDescending(a => a.Feature.WorldArea);
        foreach (var (feature,style) in candidates)
            layout.Place(feature.Name!.Trim(),view.Screen(feature.Anchor!.Value),style!);
        if (view.Zoom >= 17) DrawAddresses(layout,features,view,screenArea);
        DrawWaterwayNames(layout,features,view);
        if (view.Zoom >= 16) DrawArrows(layout,features,view);
        Labels = layout.Placed;
        MissingGlyphs = layout.Missing;
    }
}
