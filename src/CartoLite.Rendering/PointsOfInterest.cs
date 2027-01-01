using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    public record Icon(long Id, string Symbol, SKRect Bounds);
    public IReadOnlyList<Icon> Icons { get; private set; } = [];

    // Text placement remains independent of the marker rules imported from CartoCSS.
    sealed record PoiLabel(string Style, int Zoom, string Color, int Priority);
    static PoiLabel? PoiText(Feature f)
    {
        const string brown = "#734a08", health = "#bf0000", transit = "#0066ff";
        string? Tag(string key) => f.Tags.GetValueOrDefault(key);
        if (Tag("highway") == "bus_stop") return new("bus_stop",17,transit,0);
        if (Tag("railway") == "subway_entrance") return new("entrance",19,transit,0);
        if (Tag("railway") == "tram_stop") return new("tram_stop",16,"#546398",0);
        if (Tag("railway") is "station" or "halt")
            return new("station",Tag("station") == "subway" ? 15 : 14,"#546398",0);

        var amenity = Tag("amenity");
        switch (amenity)
        {
            case "parking": case "bicycle_parking":
                return new(amenity,18,transit,3);
            case "parking_entrance" when Tag("parking") is "underground" or "multi-storey":
                return new(amenity,18,transit,3);
            case "hospital": return new(amenity,16,health,1);
            case "doctors": case "dentist": case "pharmacy": case "clinic":
                return new(amenity == "clinic" ? "doctors" : amenity,17,health,2);
            case "bar": case "cafe": case "pub": case "fast_food": case "restaurant": case "ice_cream":
                return new(amenity,18,"#ae6500",5);
            case "food_court": return new(amenity,17,"#ae6500",4);
            case "library": case "cinema": case "police": case "townhall":
                return new(amenity,17,brown,2);
            case "parcel_locker": return new(amenity,19,brown,3);
            case "bank": case "post_office": case "community_centre": case "toilets":
                return new(amenity,17,brown,3);
            case "bicycle_rental": case "charging_station": case "bus_station": case "fuel":
                return new(amenity,17,transit,2);
            case "bench": case "atm": case "drinking_water":
                return new(amenity,19,brown,5);
        }
        if (Tag("tourism") is string tourism)
        {
            if (tourism == "hotel") return new(tourism,17,transit,2);
            if (tourism is "museum" or "viewpoint" or "artwork") return new(tourism,17,brown,2);
        }
        if (Tag("shop") is not string shop || shop is "mall" or "no" or "vacant") return null;
        bool major = shop is "supermarket" or "department_store";
        return new(shop,major ? 16 : 18,"#993399",major ? 2 : 5);
    }

    void DrawIcons(Layout layout, Feature[] features, View view)
    {
        var icons = new List<Icon>();
        var candidates = features.Where(f => f.Anchor.HasValue)
            .SelectMany(f => CartoPoi.At(f,view).Select(marker => (Feature:f, marker.Marker, marker.Priority,
                Preference:PoiText(f)?.Priority ?? 3)))
            .OrderBy(c => c.Priority).ThenBy(c => c.Preference).ThenByDescending(c => c.Feature.WorldArea);
        foreach (var (feature,marker,_,_) in candidates)
        {
            var p = view.Screen(feature.Anchor!.Value);
            if (layout.IconAt(p,marker,out var rect)) icons.Add(new(feature.Id,marker.Symbol,rect));
        }
        Icons = icons;
    }
}
