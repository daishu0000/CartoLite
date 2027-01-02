using System.Globalization;
using System.Text.Json;
using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    static class CartoPoi
    {
        sealed record Filter(string Key, string Operator, string Value)
        {
            public bool Matches(string? value)
            {
                if (Operator == "=") return Value == "null" ? value == null : value == Value;
                if (Operator == "!=") return Value == "null" ? value != null : value != Value;
                if (!double.TryParse(value, CultureInfo.InvariantCulture, out var number)) return false;
                var threshold = double.Parse(Value, CultureInfo.InvariantCulture);
                return Operator switch
                {
                    ">" => number > threshold, ">=" => number >= threshold,
                    "<" => number < threshold, "<=" => number <= threshold,
                    _ => throw new InvalidDataException($"无效的兴趣点条件 {Operator}")
                };
            }
        }

        sealed record Declaration(int Order, string Attachment, string Instance, string Property,
            string Value, Filter[] Filters);

        public sealed class Marker
        {
            public string Symbol = "dot";
            public SKColor? Color, LineColor;
            public float Width, Height, Opacity = 1, OffsetX, OffsetY, LineWidth;
            public bool AllowOverlap, IgnorePlacement, Visible;

            public void Apply(string property, string value)
            {
                switch (property)
                {
                    case "file": Symbol = value; Visible = true; break;
                    case "fill": Color = SKColor.Parse(value); break;
                    case "line-color": LineColor = SKColor.Parse(value); break;
                    case "line-width": LineWidth = Parse(value); break;
                    case "width": Width = Parse(value); Visible = true; break;
                    case "height": Height = Parse(value); Visible = true; break;
                    case "opacity": Opacity = Parse(value); break;
                    case "allow-overlap": AllowOverlap = value == "true"; break;
                    case "ignore-placement": IgnorePlacement = value == "true"; break;
                    case "transform":
                        var offsets = value["translate(".Length..^1].Split(',');
                        OffsetX = Parse(offsets[0]);
                        OffsetY = Parse(offsets[1]);
                        break;
                }
            }

            static float Parse(string value) => float.Parse(value, CultureInfo.InvariantCulture);
        }

        static readonly Dictionary<string, string[][]> source = JsonSerializer.Deserialize<Dictionary<string, string[][]>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "styles", "poi.json")))!;
        static readonly HashSet<string> shops = new(source["$shop"][0]);
        static readonly HashSet<string> offices = new(source["$office"][0]);
        static readonly string[] featureTags = ["aeroway","tourism","amenity","diplomatic","advertising",
            "emergency","shop","leisure","power","man_made","landuse","natural","mountain_pass","waterway",
            "historic","military","highway","ford","office","barrier","golf"];
        static readonly Dictionary<string, Declaration[]> rules = source.Where(pair => !pair.Key.StartsWith('$'))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Select(row =>
                new Declaration(int.Parse(row[0], CultureInfo.InvariantCulture), row[1], row[2], row[3], row[4],
                    row.Skip(5).Chunk(3).Select(filter => new Filter(filter[0],filter[1],filter[2])).ToArray())).ToArray());

        static bool Restricted(string? access) => access is "private" or "no" or "customers" or "permit" or "delivery";

        static string? FeatureKey(Feature f, string layer)
        {
            string? Tag(string key) => f.Tags.GetValueOrDefault(key);
            var amenity = Tag("amenity");
            if (layer == "amenity-line")
            {
                if (Tag("ford") is "yes" or "stepping_stones") return "highway_ford";
                if (Tag("leisure") == "slipway") return "leisure_slipway";
                return "man_made_ceremonial_gate";
            }
            if (layer == "amenity-low-priority")
            {
                if (f.WorldArea == 0)
                {
                    if (amenity is "bench" or "waste_basket" or "waste_disposal") return "amenity_" + amenity;
                    if (Tag("historic") is "wayside_cross" or "wayside_shrine") return "historic_" + Tag("historic");
                    if (Tag("man_made") == "cross") return "man_made_cross";
                }
                return "barrier_" + Tag("barrier");
            }

            foreach (var key in featureTags)
            {
                var value = Tag(key);
                if (value == null) continue;
                var feature = key + "_" + value;
                switch (key)
                {
                    case "shop": if (shops.Contains(value)) return "shop"; continue;
                    case "office": if (offices.Contains(value)) return "office"; continue;
                    case "diplomatic": if (Tag("office") != "diplomatic") continue; break;
                    case "mountain_pass": feature = value == "yes" ? "mountain_pass" : ""; break;
                    case "ford": feature = value is "yes" or "stepping_stones" ? "highway_ford" : ""; break;
                    case "tourism" when value == "information" && Tag("information") == null: continue;
                    case "man_made" when Tag("location") is "roof" or "rooftop": continue;
                    case "natural" when f.WorldArea > 0 && value is ("peak" or "saddle" or "volcano" or "cave_entrance"): continue;
                    case "highway" when value == "elevator" && f.Kind != "point": continue;
                    case "amenity" when value == "parking" && Tag("parking") == "underground": continue;
                    case "amenity" when value == "parking_entrance" && (Restricted(Tag("access")) || f.WorldArea > 0): continue;
                    case "amenity" when value == "waste_disposal" && f.WorldArea == 0: continue;
                }
                if (rules.ContainsKey(layer + ":" + feature)) return feature;
            }
            return null;
        }

        static readonly string[] layers = ["stations","amenity-points","railway-crossings",
            "entrances","power-towers","water-barriers-point","amenity-line","amenity-low-priority"];

        public static IEnumerable<(Marker Marker, int Priority)> At(Feature f, View view)
        {
            string? Tag(string key) => f.Tags.GetValueOrDefault(key);
            var zoom = Math.Floor(view.Zoom).ToString(CultureInfo.InvariantCulture);
            var area = f.WorldArea * view.Scale * view.Scale;
            var pixels = area.ToString(CultureInfo.InvariantCulture);
            var access = Restricted(Tag("access")) ? "restricted" : "yes";
            for (int priority = 0; priority < layers.Length; priority++)
            {
                var layer = layers[priority];
                if (area >= 768000 && layer is ("stations" or "amenity-points" or "amenity-low-priority")) continue;
                if (layer == "stations" && Tag("railway") is not ("station" or "halt" or "tram_stop" or "subway_entrance")
                    && Tag("aerialway") != "station") continue;
                if (layer == "stations" && Tag("railway") == "subway_entrance" && f.WorldArea > 0) continue;
                if (layer == "railway-crossings" && Tag("railway") is not ("crossing" or "level_crossing")) continue;
                if (layer == "entrances" && (Tag("entrance") == null || f.WorldArea > 0)) continue;
                if (layer == "power-towers" && Tag("power") is not ("tower" or "pole")) continue;
                if (layer == "water-barriers-point" && (f.WorldArea > 0 ||
                    Tag("waterway") is not ("dam" or "weir" or "lock_gate"))) continue;
                if ((layer == "amenity-line") != (f.Kind == "poi_line")) continue;

                var feature = layer is "amenity-points" or "amenity-low-priority" or "amenity-line"
                    ? FeatureKey(f,layer) : null;
                var specific = feature == null ? [] : rules.GetValueOrDefault(layer + ":" + feature, []);
                var general = rules.GetValueOrDefault(layer, []);
                if (specific.Length == 0 && general.Length == 0) continue;
                string? Field(string field) => field switch
                {
                    "feature" => feature, "zoom" => zoom, "way_pixels" => pixels, "int_access" => access,
                    "int_isminor" => f.CrossingTrack switch
                    {
                        CrossingTrack.Main => "no", CrossingTrack.Minor => "yes", _ => "incomplete"
                    },
                    "height" => Tag("height")?.Trim().TrimEnd('m').TrimEnd(),
                    _ => Tag(field)
                };
                var markers = new Dictionary<(string Attachment, string Instance), Marker>();
                foreach (var rule in specific.Concat(general).OrderBy(rule => rule.Order))
                {
                    if (!rule.Filters.All(filter => filter.Matches(Field(filter.Key)))) continue;
                    var key = (rule.Attachment,rule.Instance);
                    if (!markers.TryGetValue(key,out var marker)) markers.Add(key,marker = new());
                    marker.Apply(rule.Property,rule.Value);
                }
                foreach (var marker in markers.Values)
                    if (marker.Visible && marker.Opacity > 0) yield return (marker, priority);
            }
        }
    }
}
