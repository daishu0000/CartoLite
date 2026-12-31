using System.Xml.Linq;
using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    public record Icon(long Id, string Symbol, SKRect Bounds);
    public IReadOnlyList<Icon> Icons { get; private set; } = [];

    // Asset names are selected from a fixed list. No input tag is used as a file path.
    sealed record PoiRule(string Symbol, int MinZoom, string Color, int Priority,
        int TextZoom, string TextColor, int DotZoom = 0);

    static PoiRule? Poi(Feature f, double pixels)
    {
        const string brown = "#734a08", blue = "#0092da", health = "#bf0000", transit = "#0066ff";
        string? Tag(string key) => f.Tags.GetValueOrDefault(key);
        if (Tag("highway") == "bus_stop") return new("bus_stop",16,blue,0,17,transit);
        if (Tag("railway") == "subway_entrance") return new("entrance",18,blue,0,19,transit);
        if (Tag("railway") is "station" or "halt") return new("station",12,"#7981b0",0,Tag("station")=="subway" ? 15 : 14,"#546398");
        var a = Tag("amenity");
        switch (a)
        {
            case "parking": case "bicycle_parking":
                bool subtle = Tag("parking") is "street_side" or "lane";
                int min = subtle ? 18 : pixels > 750 ? 14 : a == "parking" ? 17 : 18;
                return new(subtle ? "parking_subtle" : a,min,blue,3,18,transit);
            case "parking_entrance":
                if (Tag("parking") is "underground" or "multi-storey")
                    return new(Tag("parking")=="underground" ? "parking_entrance_underground" :
                        "parking_entrance_multistorey",18,blue,3,18,transit);
                break;
            case "hospital": return new(a,15,health,1,16,health);
            case "doctors": case "dentist": case "pharmacy": case "clinic":
                return new(a=="clinic" ? "doctors" : a,17,health,2,17,health);
            case "bar": case "cafe": case "pub": case "fast_food": case "restaurant": case "ice_cream":
                return new(a,18,"#c77400",5,18,"#ae6500",17);
            case "food_court": return new("restaurant",17,"#c77400",4,17,"#ae6500");
            case "library": case "cinema": case "police": case "townhall":
                return new(a=="townhall" ? "town_hall" : a,16,brown,2,17,brown);
            case "parcel_locker": return new(a,18,brown,3,19,brown,17);
            case "bank": case "post_office": case "community_centre": case "toilets":
                return new(a,17,brown,3,17,brown);
            case "bicycle_rental": case "charging_station": case "bus_station": case "fuel":
                return new(a=="bicycle_rental" ? "rental_bicycle" : a,17,blue,2,17,transit);
            case "bench": case "atm": case "drinking_water":
                return new(a,18,brown,5,19,brown);
        }
        if (Tag("tourism") is string tourism)
        {
            if (tourism == "hotel") return new(tourism,17,blue,2,17,transit);
            if (tourism is "museum" or "viewpoint" or "artwork")
                return new(tourism,tourism=="artwork" ? 17 : 16,brown,2,17,brown);
        }
        if (Tag("shop") is not string shop || shop is "mall" or "no" or "vacant") return null;
        bool major = shop is "supermarket" or "department_store";
        var symbol = shop switch {
            "supermarket" or "department_store" or "clothes" or "convenience" or "chemist" or "bakery" or
            "copyshop" or "mobile_phone" or "laundry" or "toys" or "hairdresser" or "variety_store" or
            "bicycle" or "electronics" or "shoes" or "gift" or "florist" => shop,
            "books" => "library", "pastry" or "chocolate" or "confectionery" => "confectionery", "dry_cleaning" => "laundry",
            _ => "other"
        };
        return new(symbol,major ? 16 : 18,"#ac39ac",major ? 2 : 5,major ? 16 : 18,"#993399",major ? 0 : 17);
    }

    sealed record Artwork(SKPath Path,float HalfWidth,float HalfHeight)
    {
        static readonly Dictionary<string,Artwork> cache = new();
        public static Artwork Load(string name)
        {
            lock (cache)
            {
                if (cache.TryGetValue(name,out var art)) return art;
                var root = XDocument.Load(System.IO.Path.Combine(AppContext.BaseDirectory,"poi",name+".svg")).Root!;
                var path = new SKPath();
                foreach (var node in root.Elements(root.Name.Namespace+"path"))
                {
                    using var part = SKPath.ParseSvgPathData((string)node.Attribute("d")!)
                        ?? throw new InvalidDataException($"无法解析图标 {name}");
                    path.AddPath(part);
                }
                if (path.IsEmpty) throw new InvalidDataException($"空图标 {name}");
                return cache[name] = new(path,(float)root.Attribute("width")!/2,(float)root.Attribute("height")!/2);
            }
        }
    }

    void DrawIcons(Layout layout, Feature[] features, View view)
    {
        var icons = new List<Icon>();
        var candidates = features.Where(f => f.Anchor.HasValue)
            .Select(f => (Feature:f, Rule:Poi(f,f.WorldArea*view.Scale*view.Scale)))
            .Where(c => c.Rule != null)
            .OrderBy(c => c.Rule!.Priority).ThenByDescending(c => c.Feature.WorldArea);
        foreach (var (f,rule) in candidates)
        {
            bool dot = view.Zoom < rule!.MinZoom;
            if (dot && (rule.DotZoom == 0 || view.Zoom < rule.DotZoom)) continue;
            var color = SKColor.Parse(rule.Color);
            if (f.Tags.GetValueOrDefault("access") is "no" or "private") color = color.WithAlpha(84);
            var p = view.Screen(f.Anchor!.Value);
            if (p.X < -16 || p.Y < -16 || p.X > view.Width+16 || p.Y > view.Height+16) continue;
            string symbol = dot ? "dot" : rule.Symbol;
            if (layout.IconAt(p,symbol,color,out var rect)) icons.Add(new(f.Id,symbol,rect));
        }
        Icons = icons;
    }
}
