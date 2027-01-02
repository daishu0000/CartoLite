using CartoLite.Core;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    // Carto v6.1.0 addressing.mss and the addresses layer in project.mml.
    static void DrawAddresses(Layout layout, Feature[] features, View view, double screenArea)
    {
        int size = view.Zoom >= 20 ? 11 : 10;
        var style = new TypeStyle(0,size,view.Zoom >= 20 ? 2 : 3,"#666666",
            LineSpacing:-.15f*size,Margin:.3f*size,HaloRadius:view.Zoom >= 18 ? 1.25f : 1,Opacity:255);
        var addresses = features.Where(f => f.Anchor.HasValue &&
            (f.Kind is "point" or "tree" || (f.Kind == "building" && f.WorldArea*screenArea < 4000000)))
            .Select(f => (Feature:f, Text:AddressText(f,view.Zoom)))
            .Where(a => a.Text != null)
            .OrderByDescending(a => a.Feature.WorldArea);
        foreach (var (feature,text) in addresses)
            layout.Place(text!,view.Screen(feature.Anchor!.Value),style);
    }

    static string? AddressText(Feature feature, double zoom)
    {
        string? Tag(string key)
        {
            var value = feature.Tags.GetValueOrDefault(key)?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }

        string? number = ShortenAddressList(Tag("addr:housenumber"),",;");
        string? name = Tag("addr:housename");
        if (zoom >= 18)
        {
            var detail = ShortenAddressList(Tag("addr:flats"),";") ?? Tag("addr:unit");
            if (detail != null)
                number = number == null ? detail : number + " " + detail;
        }
        return number == null ? name : name == null ? number : number + "\n" + name;
    }

    static string? ShortenAddressList(string? text, string separators)
    {
        if (text == null || text.Length <= 10) return text;
        var used = separators.Where(separator => text.Contains(separator)).ToArray();
        if (used.Length != 1) return text;
        var entries = text.Split(used[0]);
        return entries.Length > 2 ? entries[0] + "…" + entries[^1] : text;
    }
}
