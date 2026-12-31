using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    sealed record Artwork(float Width, float Height, Artwork.Part[] Parts)
    {
        public sealed record Part(SKPath Path, SKColor? Fill, SKColor? Stroke, float StrokeWidth);
        static readonly Dictionary<string, Artwork> cache = new();

        public static Artwork Load(string name)
        {
            lock (cache)
            {
                if (cache.TryGetValue(name,out var artwork)) return artwork;
                if (name == "dot")
                {
                    var dot = new SKPath();
                    dot.AddCircle(5,5,5);
                    return cache[name] = new(10,10,[new(dot,SKColors.Black,null,0)]);
                }
                var root = XDocument.Load(Path.Combine(AppContext.BaseDirectory,"poi",name+".svg")).Root!;
                float width = Number(root,"width"), height = Number(root,"height");
                var viewBox = Values((string?)root.Attribute("viewBox"));
                var matrix = viewBox.Length == 4
                    ? SKMatrix.CreateScaleTranslation(width/viewBox[2],height/viewBox[3],
                        -viewBox[0]*width/viewBox[2],-viewBox[1]*height/viewBox[3])
                    : SKMatrix.Identity;
                var parts = new List<Part>();
                Read(root,matrix,SKColors.Black,null,1,parts);
                if (width <= 0 || height <= 0 || parts.Count == 0)
                    throw new InvalidDataException($"无法解析兴趣点图标 {name}");
                return cache[name] = new(width,height,[..parts]);
            }
        }

        static float[] Values(string? value) => (value ?? "")
            .Split([' ', ',', '\t', '\r', '\n'],StringSplitOptions.RemoveEmptyEntries)
            .Select(x => float.Parse(x,CultureInfo.InvariantCulture)).ToArray();

        static float Number(XElement node, string key, float fallback = 0)
        {
            var value = (string?)node.Attribute(key);
            if (value == null) return fallback;
            if (value.EndsWith("px",StringComparison.Ordinal)) value = value[..^2];
            return float.Parse(value,CultureInfo.InvariantCulture);
        }

        static SKColor? Color(XElement node, string key, SKColor? inherited)
        {
            var value = (string?)node.Attribute(key);
            if (value == null)
                value = ((string?)node.Attribute("style"))?.Split(';')
                    .Select(item => item.Split(':',2)).FirstOrDefault(item => item.Length == 2 && item[0].Trim() == key)?[1].Trim();
            return value switch
            {
                null => inherited, "none" => null, "black" => SKColors.Black, "white" => SKColors.White,
                _ when value.StartsWith('#') => SKColor.Parse(value.Length == 4
                    ? "#" + string.Concat(value.Skip(1).Select(c => new string(c,2))) : value),
                _ => inherited
            };
        }

        static void Read(XElement node, SKMatrix matrix, SKColor? fill, SKColor? stroke, float strokeWidth, List<Part> parts)
        {
            var transform = (string?)node.Attribute("transform");
            if (transform != null)
            {
                int open = transform.IndexOf('(');
                var values = Values(transform[(open+1)..^1]);
                var local = transform[..open] switch
                {
                    "translate" => SKMatrix.CreateTranslation(values[0],values.Length == 2 ? values[1] : 0),
                    "matrix" => new SKMatrix(values[0],values[2],values[4],values[1],values[3],values[5],0,0,1),
                    _ => throw new InvalidDataException($"无效的 SVG 变换 {transform}")
                };
                matrix = SKMatrix.Concat(matrix,local);
            }
            fill = Color(node,"fill",fill);
            stroke = Color(node,"stroke",stroke);
            strokeWidth = Number(node,"stroke-width",strokeWidth);
            var name = node.Name.LocalName;
            if (name is "g" or "svg")
            {
                foreach (var child in node.Elements()) Read(child,matrix,fill,stroke,strokeWidth,parts);
                return;
            }
            if (name is not ("path" or "rect" or "circle") || (fill == null && stroke == null)) return;
            var shape = name == "path" ? SKPath.ParseSvgPathData((string?)node.Attribute("d"))
                ?? throw new InvalidDataException("无效的兴趣点 SVG 路径") : new SKPath();
            if (name == "rect")
            {
                var x = Number(node,"x");
                var y = Number(node,"y");
                var bounds = SKRect.Create(x,y,Number(node,"width"),Number(node,"height"));
                var radius = Number(node,"rx",Number(node,"ry"));
                shape.AddRoundRect(bounds,radius,Number(node,"ry",radius));
            }
            if (name == "circle") shape.AddCircle(Number(node,"cx"),Number(node,"cy"),Number(node,"r"));
            if ((string?)node.Attribute("fill-rule") == "evenodd" ||
                ((string?)node.Attribute("style"))?.Contains("fill-rule:evenodd") == true)
                shape.FillType = SKPathFillType.EvenOdd;
            shape.Transform(matrix);
            parts.Add(new(shape,fill,stroke,strokeWidth*Math.Abs(matrix.ScaleX)));
        }
    }
}
