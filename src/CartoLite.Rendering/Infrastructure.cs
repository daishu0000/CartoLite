using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    static void DrawInfrastructure(SKCanvas canvas, View view, Feature feature, SKPath path)
    {
        double z = view.Zoom;
        string? Tag(string key) => feature.Tags.GetValueOrDefault(key);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round };
        void Stroke(string color, float width, float[]? dash = null, SKStrokeCap cap = SKStrokeCap.Butt)
        {
            using var effect = dash == null ? null : SKPathEffect.CreateDash(dash,0);
            paint.Color = SKColor.Parse(color);
            paint.StrokeWidth = width;
            paint.StrokeCap = cap;
            paint.PathEffect = effect;
            canvas.DrawPath(path,paint);
            paint.PathEffect = null;
        }

        switch (feature.Kind)
        {
            case "ferry_line" when z >= 8:
                Stroke("#aad3df",1);
                Stroke("#6666ff",z < 11 ? .4f : .8f,z < 11 ? [4,4] : [6,6]);
                break;
            case "pier_line" when z >= 12:
                Stroke("#f2efe9",z switch { <13 => .5f, <15 => 1, <17 => 2, _ => 4 },cap: SKStrokeCap.Square);
                break;
            case "breakwater_line" or "groyne_line" when z >= 12:
                Stroke("#aaaaaa",z switch { <13 => 1, <16 => 2, _ => 4 });
                break;
            case "dam_line" when z >= 13:
                if (z < 15) Stroke("#787878",z < 14 ? 1.6f : 2,cap: SKStrokeCap.Round);
                else
                {
                    Stroke("#5e5e5e",z < 16 ? 2.6f : 4);
                    Stroke("#adadad",z < 16 ? 1 : 2);
                }
                break;
            case "weir_line" when z >= 13:
                Stroke("#aaaaaa",2,[2,2]);
                break;
            case "lock_gate_line" when z >= 13:
                Stroke("#aaaaaa",2);
                break;
            case "aerialway_line" when z >= 12:
                Stroke("#808080",1,cap: SKStrokeCap.Round);
                switch (Tag("aerialway"))
                {
                    case "cable_car" or "gondola" or "mixed_lift":
                        Stroke("#000000",3,[.4f,13],SKStrokeCap.Round);
                        break;
                    case "goods":
                        Stroke("#707070",3.5f,[6,25]);
                        break;
                    default:
                        Stroke("#000000",4,[1,30]);
                        break;
                }
                break;
            case "power_line":
                if (Tag("power") == "minor_line")
                {
                    if (z >= 16) Stroke("#888888",z switch { <17 => .3f, <18 => .4f, _ => .5f });
                }
                else if (z >= 14) Stroke("#888888",z switch { <15 => .5f, <16 => .6f, <18 => .7f, <19 => 1, _ => 1.2f });
                break;
            case "barrier_line":
                if (Tag("barrier") == "city_wall" || Tag("historic") == "citywalls")
                {
                    if (z >= 15) Stroke("#919191",z switch { <16 => 1, <17 => 1.5f, <18 => 2, <19 => 3, <20 => 4, _ => 5 });
                    if (z >= 17) Stroke("#444444",.4f);
                }
                else if (z >= 16)
                {
                    if (Tag("barrier") == "hedge")
                        Stroke("#add19e",z switch { <17 => 1.5f, <18 => 2, <19 => 3, <20 => 4, _ => 5 });
                    else Stroke("#444444",.4f);
                }
                break;
            case "cliff_line" when z >= 13:
                Stroke("#999999",1);
                DrawCliffTeeth(canvas,view,feature,paint);
                break;
            case "railway_line":
                foreach (var stroke in RailwayStrokes(feature,z))
                    Stroke(stroke.Color,stroke.Width,stroke.Dash,stroke.Cap);
                break;
            case "platform_line" when z >= 16:
                Stroke("#808080",6,cap: SKStrokeCap.Round);
                Stroke("#bbbbbb",4,cap: SKStrokeCap.Round);
                break;
        }
    }

    static void DrawCliffTeeth(SKCanvas canvas, View view, Feature feature, SKPaint paint)
    {
        var first = view.Screen(feature.Points[0]);
        // Remove the offscreen prefix before stepping through the repeating 15px pattern.
        var pattern = new SKRect(-16,-16,(float)view.Width+16,(float)view.Height+16);
        double offset = 0;
        using var teeth = new SKPath();
        foreach (var point in feature.Points.AsSpan(1))
        {
            var end = view.Screen(point);
            double dx = end.X-first.X, dy = end.Y-first.Y;
            double length = Math.Sqrt(dx*dx+dy*dy);
            var bounds = new SKRect((float)Math.Min(first.X,end.X)-1,(float)Math.Min(first.Y,end.Y)-1,
                (float)Math.Max(first.X,end.X)+1,(float)Math.Max(first.Y,end.Y)+1);
            if (length > 0 && pattern.IntersectsWith(bounds))
            {
                // Bound the sampled distance by the nearest point and the viewport diagonal.
                double projection = ((view.Width/2-first.X)*dx+(view.Height/2-first.Y)*dy)/length;
                double radius = Math.Sqrt(view.Width*view.Width+view.Height*view.Height)/2+24;
                double start = Math.Max(0,projection-radius);
                double endDistance = Math.Min(length,projection+radius);
                for (double d = 7.5 + 15*Math.Max(0,Math.Ceiling((offset+start-7.5)/15));
                    d < offset+endDistance; d += 15)
                {
                    double t = (d-offset)/length;
                    float x = (float)(first.X+dx*t), y = (float)(first.Y+dy*t);
                    float ux = (float)(dx/length), uy = (float)(dy/length);
                    float baseHalf = view.Zoom < 15 ? 1.5f : 2.5f;
                    float height = view.Zoom < 15 ? 3.5f : 5.5f;
                    teeth.MoveTo(x-ux*baseHalf,y-uy*baseHalf);
                    teeth.LineTo(x-ux*.5f-uy*height,y-uy*.5f+ux*height);
                    teeth.LineTo(x+ux*.5f-uy*height,y+uy*.5f+ux*height);
                    teeth.LineTo(x+ux*baseHalf,y+uy*baseHalf);
                    teeth.Close();
                }
            }
            offset += length;
            first = end;
        }
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawPath(teeth,paint);
    }

    readonly record struct InfrastructureStroke(string Color, float Width, float[]? Dash = null,
        SKStrokeCap Cap = SKStrokeCap.Butt);

    static InfrastructureStroke[] RailwayStrokes(Feature feature, double z)
    {
        var railway = feature.Tags.GetValueOrDefault("railway");
        bool minor = feature.Tags.GetValueOrDefault("service") is "spur" or "siding" or "yard";
        bool preserved = feature.Tags.GetValueOrDefault("railway:preserved") == "yes";
        bool tunnel = feature.IsTunnel;
        float[]? tunnelDash = tunnel ? [5,3] : null;
        if (railway == "construction")
            return z < 13 ? [] : [new("#808080",z < 15 ? 2 : 3,z switch { <14 => [2,4], <15 => [2,3], _ => [3,3] })];
        if (railway == "disused") return z >= 15 ? [new("#aaaaaa",2,[2,4])] : [];
        if (railway == "miniature")
            return z < 15 ? [] : preserved
                ? [new("#bbbbbb",3),new("#ffffff",1,[0,1,8,1])]
                : [new("#999999",1.2f),new("#999999",3,[1,10])];
        if (railway == "rail")
        {
            if (z < (minor ? 13 : 8) || preserved && z is >= 10 and < 12) return [];
            if (z < 12) return [new("#787878",.8f,tunnel ? [5,2] : null)];
            if (tunnel)
            {
                if (minor) return [new(z < 18 ? "#aaaaaa" : "#999999",z < 18 ? 1.9f : 2.7f,[3,3])];
                return z < 18 ? [new("#787878",2.8f,[6,4])] : [new("#787878",3.8f,[8,6])];
            }
            if (preserved) return [new("#666666",3),new("#ffffff",1,[0,1,8,1])];
            if (minor) return [new(z < 18 ? "#aaaaaa" : "#999999",z < 18 ? 2 : 3),
                new("#ffffff",z < 18 ? .8f : 1,[0,8,8,1])];
            return [new("#707070",z switch { <13 => 2, <18 => 3, _ => 4 }),
                new("#ffffff",z switch { <13 => .75f, <18 => 1, _ => 2 },z < 15 ? [8,8] : [0,8,8,1])];
        }
        if (minor)
        {
            if (z < (railway == "tram" ? 15 : 14)) return [];
            return [new(railway == "subway" ? "#999999" : "#6e6e6e",
                z switch { <17 => railway == "subway" ? .75f : .5f, <18 => 1, <19 => 1.5f, _ => 2 },tunnelDash)];
        }
        if (railway == "monorail")
            return z < 14 ? [] : [new("#66ffffff",4,Cap: SKStrokeCap.Round),
                new(preserved ? "#999999" : "#777777",3,tunnel ? [3,4] : [2,3],SKStrokeCap.Round)];
        if (railway is "tram" or "subway")
        {
            if (z < 12) return [];
            if (preserved && z >= 15 && !tunnel) return [new("#999999",3),new("#ffffff",1,[0,1,8,1])];
            return railway == "subway" ? [new("#999999",2,tunnelDash)] :
                [new("#6e6e6e",z switch { <14 => .75f, <15 => 1, <17 => 1.5f, _ => 2 },tunnelDash)];
        }
        if (z < 8 || preserved && z is >= 10 and < 12) return [];
        if (preserved && z >= 13 && !tunnel) return [new("#999999",3),new("#ffffff",1,[0,1,8,1])];
        return [new(z switch { <10 => "#cccccc", <12 => "#aaaaaa", <13 => "#888888", _ => "#666666" },
            z switch { <12 => 1, <13 => 1.25f, <14 => 1.5f, _ => 2 },tunnelDash)];
    }
}
