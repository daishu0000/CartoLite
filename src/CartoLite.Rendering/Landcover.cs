using System.Xml.Linq;
using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    // Only load the bundled Carto textures, never paths supplied in OSM tags.
    static class Textures
    {
        static readonly Dictionary<string,SKBitmap> tiles = new();
        public static SKBitmap Get(string key)
        {
            lock (tiles)
            {
                if (!tiles.TryGetValue(key,out var tile))
                    tiles[key] = tile = Read(key);
                return tile;
            }
        }

        static SKBitmap Read(string key)
        {
            string dir = Path.Combine(AppContext.BaseDirectory,"patterns");
            if (key == "scrub") return SKBitmap.Decode(Path.Combine(dir,"scrub.png"))
                ?? throw new InvalidDataException("灌木纹理无效");
            var root = XDocument.Load(Path.Combine(dir,key+".svg")).Root!;
            var tile = new SKBitmap((int)root.Attribute("width")!, (int)root.Attribute("height")!);
            using var canvas = new SKCanvas(tile);
            canvas.Clear(key == "unpaved_pedestrian-fill" ? SKColor.Parse("#e8e8f3") : SKColors.Transparent);
            using var paint = new SKPaint { IsAntialias = true };
            foreach (var element in root.Elements())
            {
                if (element.Name.LocalName is not ("path" or "circle")) continue;
                string? stroke = (string?)element.Attribute("stroke");
                string? fill = (string?)element.Attribute("fill");
                var color = SKColor.Parse(stroke ?? fill ?? "#6b8d5e");
                paint.Color = color.WithAlpha((byte)Math.Round(255*((double?)element.Attribute("opacity") ?? 1)));
                paint.Style = stroke == null ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
                paint.StrokeWidth = (float?)element.Attribute("stroke-width") ?? 1;
                if (element.Name.LocalName == "circle")
                    canvas.DrawCircle((float)element.Attribute("cx")!, (float)element.Attribute("cy")!,
                        (float)element.Attribute("r")!,paint);
                else
                {
                    using var path = SKPath.ParseSvgPathData((string)element.Attribute("d")!);
                    canvas.DrawPath(path,paint);
                }
            }
            tile.SetImmutable();
            return tile;
        }
    }

    // Carto landcover.mss uses global alignment. Reduce the translation before
    // converting to float so neighboring polygons share the same tile phase.
    static void Pattern(SKCanvas canvas, View v, Feature feature, SKPath path)
    {
        if (v.Zoom < 13) return;
        var key = feature.Kind switch {
            "forest" => feature.Tags.GetValueOrDefault("leaf_type") switch {
                "broadleaved" => "leaftype_broadleaved", "needleleaved" => "leaftype_needleleaved",
                "mixed" => "leaftype_mixed", "leafless" => "leaftype_leafless", _ => "leaftype_unknown"
            },
            "garden" => "plant_nursery",
            "plaza" when IsUnpaved(feature.Tags.GetValueOrDefault("surface")) => "unpaved_pedestrian-fill",
            "scrub" or "orchard" or "vineyard" or "plant_nursery" or "allotments" => feature.Kind,
            _ => null
        };
        if (key == null) return;
        var tile = Textures.Get(key);
        var origin = v.Screen(new Pt(0,0));
        var transform = SKMatrix.CreateTranslation((float)(origin.X%tile.Width),(float)(origin.Y%tile.Height));
        using var shader = SKShader.CreateBitmap(tile,SKShaderTileMode.Repeat,SKShaderTileMode.Repeat,transform);
        byte opacity = feature.Kind switch { "forest" => 102, "garden" => 153, _ => 255 };
        using var paint = new SKPaint { Shader = shader, Color = SKColors.White.WithAlpha(opacity), IsAntialias = true };
        canvas.DrawPath(path,paint);
    }

    static bool IsUnpaved(string? surface) => surface is
        "unpaved" or "compacted" or "dirt" or "earth" or "fine_gravel" or "grass" or "grass_paver" or
        "gravel" or "ground" or "mud" or "pebblestone" or "salt" or "sand" or "woodchips" or
        "clay" or "ice" or "snow";

    static void Tree(SKCanvas canvas, View view, Feature feature, SKColor color)
    {
        float width = view.Zoom switch { <17 => 2.5f, <18 => 5, <19 => 10, <20 => 15, _ => 30 };
        using var paint = new SKPaint { IsAntialias = true, Color = color.WithAlpha(153) };
        var p = view.Screen(feature.Points[0]);
        if (feature.Kind == "tree")
        {
            canvas.DrawCircle((float)p.X,(float)p.Y,width/2,paint);
            if (view.Zoom >= 18)
            {
                paint.Color = new SKColor(107,141,94,102);
                canvas.DrawCircle((float)p.X,(float)p.Y,view.Zoom < 19 ? 1 : view.Zoom < 20 ? 1.5f : 3,paint);
            }
            return;
        }
        using var path = new SKPath();
        path.MoveTo((float)p.X,(float)p.Y);
        foreach (var vertex in feature.Points.AsSpan(1))
        {
            p = view.Screen(vertex);
            path.LineTo((float)p.X,(float)p.Y);
        }
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeCap = SKStrokeCap.Round;
        paint.StrokeJoin = SKStrokeJoin.Round;
        paint.StrokeWidth = width;
        canvas.DrawPath(path,paint);
    }
}
