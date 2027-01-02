using CartoLite.Core;
using SkiaSharp;
using System.Text.Json;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    record Rule(string Kind, string Fill, string? Edge = null, double Width = 0, int MinZoom = 0);
    record Style(int Version, string Background, Rule[] Rules);
    record Brush(int Order, SKColor Fill, SKColor? Edge, double Width, int MinZoom);
    readonly Dictionary<string, Brush> brushes = new();
    readonly SKColor background;

    public Renderer()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"styles","default.json"));
        var style = JsonSerializer.Deserialize<Style>(json, JsonSerializerOptions.Web);
        if (style is not { Version: 1, Rules.Length: > 0 }) throw new InvalidDataException("样式版本或规则无效");
        background = SKColor.Parse(style.Background);
        int order = 0;
        foreach (var r in style.Rules)
        {
            if (r.Width < 0 || r.MinZoom is < 0 or > 22) throw new InvalidDataException(r.Kind);
            var brush = new Brush(order++, SKColor.Parse(r.Fill), r.Edge == null ? null : SKColor.Parse(r.Edge), r.Width, r.MinZoom);
            foreach (var kind in r.Kind.Split('|')) brushes.Add(kind, brush);
        }
        if (!brushes.ContainsKey("road")) throw new InvalidDataException("缺少默认道路样式");
    }

    public SKBitmap Render(Map map, View view, double dpi = 1, Layers layers = Layers.All, bool attribution = true)
    {
        Icons = [];
        Labels = [];
        MissingGlyphs = 0;
        var bitmap = new SKBitmap((int)Math.Round(view.Width * dpi), (int)Math.Round(view.Height * dpi),
            SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Scale((float)dpi);
            canvas.Clear(background);
            Draw(canvas, view, map, layers);
            if (!attribution)
            {
                if ((layers & (Layers.Labels | Layers.Poi)) != 0)
                    DrawLabels(canvas,bitmap,view,map,layers,SKRect.Empty);
                return bitmap;
            }
            using var face = SKTypeface.FromFamilyName("Segoe UI");
            using var font = new SKFont(face, 11);
            using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(255,255,255,220) };
            const string owner = "© OpenStreetMap contributors";
            const string url = "openstreetmap.org/copyright";
            const string credit = owner + " · " + url;
            string[] lines = font.MeasureText(credit) + 14 > view.Width ? [owner,url] : [credit];
            float x = (float)view.Width - lines.Max(s => font.MeasureText(s)) - 8, y = (float)view.Height;
            float h = 6 + 14 * lines.Length;
            if ((layers & (Layers.Labels | Layers.Poi)) != 0)
                DrawLabels(canvas,bitmap,view,map,layers,new SKRect(x-6,y-h,(float)view.Width,y));
            canvas.DrawRect(x-6,y-h,(float)view.Width-x+6,h,paint);
            paint.Color = SKColor.Parse("#354451");
            foreach (var line in lines)
            {
                h -= 14;
                canvas.DrawText(line,x,y-h,SKTextAlign.Left,font,paint);
            }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    void Draw(SKCanvas canvas, View v, Map map, Layers layers)
    {
        using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        var scale = Math.Clamp(Math.Pow(2, (v.Zoom - 17) * .75), .13, 8);
        var buffer = Math.Max(brushes.Values.Max(b => b.Width) * scale,RiverWidth((int)v.Zoom)) + 4;
        var visible = map.Query(v.World(-buffer,-buffer), v.World(v.Width+buffer,v.Height+buffer))
            .Select(f =>
            {
                var kind = f.Kind;
                // These surfaces can share geometry with an existing POI.
                if (kind == "poi")
                {
                    if (f.Tags.GetValueOrDefault("landuse") == "cemetery") kind = "cemetery";
                    else if (f.Tags.GetValueOrDefault("natural") == "wetland") kind = "wetland";
                }
                return (Feature:f, Kind:kind, Group:kind == f.Kind ? Group(f) : Layers.Green);
            })
            .Where(a => a.Kind is not ("point" or "poi" or "poi_line") && layers.HasFlag(a.Group))
            .Select(a => (a.Feature, a.Group, Brush:brushes.GetValueOrDefault(a.Kind,
                a.Group == Layers.Water ? brushes["stream"] : brushes["road"])))
            .Where(a => a.Brush.MinZoom <= v.Zoom)
            // project.mml landcover draws larger areas first across categories.
            .OrderBy(a => a.Feature.WorldArea > 0 && a.Group is Layers.Land or Layers.Green ? -1 : a.Brush.Order)
            .ThenBy(a => a.Feature.Kind is "building" or "platform_area" ? a.Feature.Layer : 0)
            .ThenByDescending(a => a.Feature.WorldArea).ThenBy(a => a.Brush.Order).ThenBy(a => a.Feature.Id);
        var roads = new List<(int Layer, int Structure, SKPath Path, RoadStroke Style, Feature? Infrastructure)>();
        var platforms = new List<(Feature Feature, Brush Brush)>();
        var plazas = new List<(Feature Feature, Brush Brush)>();
        var trees = new List<(Feature Feature, Brush Brush)>();
        void Stroke(SKPath path, SKColor color, double width)
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.Color = color;
            paint.StrokeWidth = (float)width;
            canvas.DrawPath(path,paint);
        }
        void AddRing(SKPath path, Pt[] points, bool closed)
        {
            var first = v.Screen(points[0]);
            path.MoveTo((float)first.X,(float)first.Y);
            foreach (var point in points.AsSpan(1))
            {
                var p = v.Screen(point);
                path.LineTo((float)p.X,(float)p.Y);
            }
            if (closed) path.Close();
        }
        void DrawPlatforms()
        {
            foreach (var (platform,brush) in platforms)
            {
                using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                AddRing(path,platform.Points,true);
                foreach (var hole in platform.Holes) AddRing(path,hole,true);
                Stroke(path,SKColors.Gray,2);
                paint.Style = SKPaintStyle.Fill;
                paint.Color = brush.Fill;
                canvas.DrawPath(path,paint);
            }
            platforms.Clear();
        }
        void DrawPlazas(bool casing = false)
        {
            foreach (var (plaza,brush) in plazas)
            {
                using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                AddRing(path,plaza.Points,true);
                foreach (var hole in plaza.Holes) AddRing(path,hole,true);
                if (casing) Stroke(path,SKColors.Gray,1);
                else
                {
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = brush.Fill;
                    canvas.DrawPath(path,paint);
                    Pattern(canvas,v,plaza,path);
                }
            }
            if (!casing) plazas.Clear();
        }
        try
        {
            foreach (var (f,_,b) in visible)
            {
                if (f.Kind is "tree" or "tree_row")
                {
                    trees.Add((f,b));
                    continue;
                }
                if (f.Kind == "platform_area")
                {
                    platforms.Add((f,b));
                    continue;
                }
                if (f.Kind == "plaza")
                {
                    plazas.Add((f,b));
                    continue;
                }
                var path = new SKPath();
                bool infrastructure = f.Kind.EndsWith("_line",StringComparison.Ordinal);
                bool road = b.Width > 0 && f.Kind != "stream" && !infrastructure;
                bool transportLine = f.Kind is "railway_line" or "platform_line";
                AddRing(path,f.Points,b.Width == 0);
                if (road || transportLine)
                {
                    roads.Add((f.Layer,f.IsTunnel ? -1 : f.IsBridge ? 1 : 0,path,
                        road ? LineStyle(f,b,v.Zoom) : default,transportLine ? f : null));
                    continue;
                }
                using (path)
                {
                    if (infrastructure) DrawInfrastructure(canvas,v,f,path);
                    else if (b.Width > 0) Stroke(path,b.Fill,WaterwayWidth(f,v.Zoom,b.Width*scale));
                    else
                    {
                        path.FillType = SKPathFillType.EvenOdd;
                        foreach (var hole in f.Holes) AddRing(path,hole,true);
                        var (fill,edge) = f.Kind == "building" ? BuildingColors(f,v.Zoom,b) : (b.Fill,b.Edge);
                        paint.Style = SKPaintStyle.Fill;
                        paint.Color = fill;
                        canvas.DrawPath(path,paint);
                        Pattern(canvas,v,f,path);
                        if (v.Zoom >= 14 && f.Tags.GetValueOrDefault("leisure") == "marina")
                        {
                            // Clip centered strokes to the area to keep both bands inside every ring.
                            canvas.Save();
                            canvas.ClipPath(path,antialias:true);
                            float band = v.Zoom >= 17 ? 2 : 1;
                            var blue = SKColors.Blue.WithAlpha(26);
                            Stroke(path,blue,2*band);
                            Stroke(path,blue,6*band);
                            canvas.Restore();
                        }
                        if (edge is SKColor outline) Stroke(path,outline,.75);
                        if (f.Kind == "dam_area" && v.Zoom >= 14)
                            Stroke(path,SKColor.Parse(v.Zoom < 15 ? "#787878" : "#5e5e5e"),1);
                        if (v.Zoom >= 15 && f.Kind is "recreation" or "playground" or "parking")
                            Stroke(path,SKColor.Parse(f.Kind == "parking" ? "#888888" : "#11711a"),.3);
                    }
                }
            }
            if (v.Zoom >= 15) DrawPlazas(casing:true);
            foreach (var group in roads.GroupBy(a => (a.Structure,a.Layer)).OrderBy(g => g.Key))
            {
                if (group.Key.Structure > 0 && plazas.Count > 0) DrawPlazas();
                if (group.Key.Structure >= 0 && platforms.Count > 0) DrawPlatforms();
                using var tunnelDashes = group.Any(road => road.Style.Casing is RoadCasing.PathTunnel or RoadCasing.RoadTunnel)
                    ? SKPathEffect.CreateDash([4,2],0) : null;
                foreach (var (_,_,path,b,_) in group)
                {
                    if (b.Casing is not (RoadCasing.Bridge or RoadCasing.PathTunnel)) continue;
                    bool tunnel = b.Casing == RoadCasing.PathTunnel;
                    paint.StrokeCap = SKStrokeCap.Butt;
                    paint.StrokeJoin = tunnel ? SKStrokeJoin.Miter : SKStrokeJoin.Round;
                    paint.PathEffect = tunnel ? tunnelDashes : null;
                    Stroke(path,tunnel ? SKColors.Gray : SKColors.Black,b.Width + 2*b.Border + (tunnel ? 2 : 1));
                    paint.PathEffect = null;
                }
                paint.StrokeJoin = SKStrokeJoin.Round;
                foreach (var (_,_,path,b,_) in group)
                {
                    if (b.Edge is not SKColor edge) continue;
                    bool tunnel = b.Casing == RoadCasing.RoadTunnel;
                    paint.StrokeCap = tunnel || b.Casing is RoadCasing.Bridge or RoadCasing.StreetBridge
                        ? SKStrokeCap.Butt : SKStrokeCap.Round;
                    paint.StrokeJoin = tunnel ? SKStrokeJoin.Miter : SKStrokeJoin.Round;
                    paint.PathEffect = tunnel ? tunnelDashes : null;
                    Stroke(path,edge,b.Width + 2*b.Border);
                }
                paint.StrokeCap = SKStrokeCap.Round;
                paint.StrokeJoin = SKStrokeJoin.Round;
                paint.PathEffect = null;
                // Carto draws highway area fills between surface road casings and fills.
                if (group.Key is (0,0) && plazas.Count > 0) DrawPlazas();
                foreach (var (_,_,path,b,_) in group)
                {
                    if (b.Width <= 0) continue;
                    paint.StrokeCap = b.Cap;
                    if (b.Underlay is SKColor underlay) Stroke(path,underlay,b.UnderlayWidth);
                    using var effect = b.Pattern == null ? null : SKPathEffect.CreateDash(b.Pattern,0);
                    paint.PathEffect = effect;
                    Stroke(path,b.Fill,b.Width);
                    paint.PathEffect = null;
                    paint.StrokeCap = SKStrokeCap.Round;
                }
                foreach (var (_,_,path,_,line) in group)
                    if (line != null) DrawInfrastructure(canvas,v,line,path);
            }
            if (plazas.Count > 0) DrawPlazas();
            if (platforms.Count > 0) DrawPlatforms();
            foreach (var (tree,brush) in trees) Tree(canvas,v,tree,brush.Fill);
        }
        finally { foreach (var road in roads) road.Path.Dispose(); }
    }

    static (SKColor Fill, SKColor? Edge) BuildingColors(Feature feature, double zoom, Brush brush)
    {
        string? Tag(string key) => feature.Tags.GetValueOrDefault(key);
        if (Tag("building") != "train_station" && Tag("public_transport") != "station" &&
            Tag("amenity") != "place_of_worship" && Tag("aeroway") != "terminal" && Tag("aerialway") != "station")
            return (brush.Fill,brush.Edge);
        return (SKColor.Parse(zoom switch { <15 => "#af9c8d", <16 => "#b9a99c", _ => "#c4b6ab" }),
            zoom < 15 ? null : SKColor.Parse("#a48f7e"));
    }

    public static void Export(SKBitmap bitmap, Stream stream)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
        data.SaveTo(stream);
    }
}
