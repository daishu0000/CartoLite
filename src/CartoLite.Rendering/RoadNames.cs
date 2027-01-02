using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    // roads.mss #roads-text-name. The two low zoom thresholds depend on class.
    static int RoadSize(string kind, double z)
    {
        int min = kind switch {
            "motorway" or "trunk" or "primary" or "secondary" => 13,
            "tertiary" => 14,
            "residential" or "unclassified" or "road" or "pedestrian" or "living_street" => 15,
            "service" or "raceway" => 16,
            "track" => 15,
            "footway" or "cycleway" or "path" or "steps" or "bridleway" => 16,
            _ => 99
        };
        if (z < min) return 0;
        if (z >= 19 && min <= 15 && kind != "track") return 12;
        if (z >= 17) return 11;
        if (min == 13 && z >= 15) return 10;
        return z < 14 || (min == 15 && z < 16) ? 8 : 9;
    }

    static IEnumerable<List<Pt>> Chains(IEnumerable<Feature> group)
    {
        var remaining = group.Select(f => f.Points).ToList();
        while (remaining.Count > 0)
        {
            var chain = remaining[^1].ToList();
            remaining.RemoveAt(remaining.Count-1);
            for (int side = 0; side < 2; side++)
            {
                chain.Reverse();
                while (chain[0] != chain[^1])
                {
                    var end = chain[^1];
                    var matches = remaining.Where(p => p[0] == end || p[^1] == end).Take(2).ToArray();
                    if (matches.Length != 1) break;
                    var next = matches[0];
                    remaining.Remove(next);
                    chain.AddRange((next[0] == end ? next : next.Reverse()).Skip(1));
                }
            }
            yield return chain;
        }
    }

    // project.mml orders individual ways, including both carriageways of a divided road.
    IEnumerable<Feature> OrderedRoads(Feature[] features) => features
        .Where(f => f.Anchor == null && f.WorldArea == 0 && f.Points.Length > 1 && f.Tags.ContainsKey("highway"))
        .OrderByDescending(f => brushes.GetValueOrDefault(f.Kind,brushes["road"]).Order)
        .ThenByDescending(f => f.Layer).ThenByDescending(f => f.Name?.Length)
        .ThenByDescending(f => f.Name,StringComparer.Ordinal).ThenByDescending(f => f.Id);

    void DrawRoadNames(Layout layout, Feature[] features, View view)
    {
        var shortWays = new List<Feature>();
        foreach (var f in OrderedRoads(features)) PlaceWay(f,f.Points,true);
        // Preserve names on connected fragments that cannot fit a label individually.
        foreach (var group in shortWays.GroupBy(f => (f.Name,f.Kind,f.Layer,f.IsTunnel)))
            foreach (var chain in Chains(group)) PlaceWay(group.First(),chain,false);

        void PlaceWay(Feature f,IEnumerable<Pt> points,bool collect)
        {
            string kind = f.Kind;
            int size = RoadSize(kind,view.Zoom);
            if (size == 0 || string.IsNullOrWhiteSpace(f.Name)) return;
            string name = f.Name.Trim();
            var glyphs = layout.Measure(name,size);
            if (glyphs.Count == 0) return;
            bool pathLabel = kind is "track" or "footway" or "cycleway" or "path" or "steps" or "bridleway";
            int offset = !pathLabel ? 0 : view.Zoom >= 17 ? 9 : view.Zoom >= 16 ? 7 : 5;
            var surface = brushes.GetValueOrDefault(kind,brushes["road"]).Fill;
            var halo = pathLabel ? new SKColor(255,255,255,153) : f.IsTunnel ? TunnelFill(kind,surface) : surface;
            float width = glyphs.Sum(g => g.Width);
            int spacing = view.Zoom >= 17 && kind is "residential" or "unclassified" or "road" ? 400 : 300;
            int repeat = kind is "residential" or "road" or "living_street" or "pedestrian" or "steps" ? 10 : 50;
            var path = new RoadPath(points.Select(view.Screen));
            if (path.Length < width+6)
            {
                if (collect) shortWays.Add(f);
                return;
            }
            foreach (double center in path.Centers(view,spacing,width))
            {
                foreach (var delta in new[]{0,10,-10,20,-20,40,-40,70,-70})
                {
                    var run = path.Follow(center+delta,glyphs,width,offset);
                    if (run == null) continue;
                    if (!pathLabel && view.Zoom >= 16 && !ShowsRoad(layout,run[run.Count/2],halo)) continue;
                    if (layout.TryDraw(name,run,pathLabel ? new SKColor(34,34,34) : SKColors.Black,halo,0,repeat)) break;
                }
            }
        }
    }

    static bool ShowsRoad(Layout layout, Positioned glyph, SKColor fill)
    {
        if (layout.ShowsRoad(glyph.X,glyph.Y,fill)) return true;
        // An embedded tram rail can cover the centerline without covering the road.
        float dx = 2*MathF.Sin(glyph.Angle), dy = 2*MathF.Cos(glyph.Angle);
        return layout.ShowsRoad(glyph.X-dx,glyph.Y+dy,fill) &&
            layout.ShowsRoad(glyph.X+dx,glyph.Y-dy,fill);
    }

    static void DrawRailwayNames(Layout layout, Feature[] features, View view)
    {
        if (view.Zoom < 11) return;
        var candidates = features.Where(f => f.Kind == "railway_line" && !string.IsNullOrWhiteSpace(f.Name) &&
            !f.IsTunnel && !f.Tags.ContainsKey("highway"))
            .OrderBy(f => f.Layer).ThenByDescending(f => f.Name!.Length)
            .ThenByDescending(f => f.Name,StringComparer.Ordinal).ThenByDescending(f => f.Id);
        foreach (var rail in candidates)
        {
            string? Tag(string key) => rail.Tags.GetValueOrDefault(key);
            bool main = Tag("railway") == "rail";
            if ((main || Tag("railway") == "tram") && Tag("service") is "spur" or "siding" or "yard") continue;
            bool fast = main && Tag("highspeed") == "yes";
            bool route = fast || main && Tag("usage") == "main";
            double z = view.Zoom;
            if (z < (fast ? 11 : route ? 14 : 17)) continue;
            int size = route ? (z >= 19 ? 12 : z >= 17 ? 11 : 10) : (z >= 19 ? 11 : 10);
            int offset = fast && z < 13 ? 3 : size-4;
            int spacing = !route ? 900 : (fast && z >= 14 || z >= 17) ? 600 : 300;
            var name = rail.Name!.Trim();
            var glyphs = layout.Measure(name,size);
            if (glyphs.Count == 0) continue;
            float width = glyphs.Sum(g => g.Width);
            var path = new RoadPath(rail.Points.Select(view.Screen));
            if (path.Length < width+6) continue;
            foreach (double center in path.Centers(view,spacing,width))
            {
                var run = path.Follow(center,glyphs,width,offset);
                if (run != null)
                    layout.TryDraw(name,run,SKColor.Parse("#666666"),new SKColor(255,255,255,153),0,repeat:200);
            }
        }
    }

    static void DrawWaterwayNames(Layout layout, Feature[] features, View view)
    {
        if (view.Zoom < 13) return;
        foreach (var feature in features.Where(f => f.Kind is "stream" or "ferry_line").OrderBy(f => f.Layer))
        {
            if (string.IsNullOrWhiteSpace(feature.Name)) continue;
            bool ferry = feature.Kind == "ferry_line";
            string? Tag(string key) => feature.Tags.GetValueOrDefault(key);
            string? waterway = Tag("waterway");
            bool major = waterway is "river" or "canal";
            if (!ferry && (Tag("tunnel") is "yes" or "culvert" ||
                (waterway == "canal" && Tag("tunnel") == "flooded") ||
                Tag("lock") == "yes" || (!major && view.Zoom < 15))) continue;

            string name = feature.Name.Trim();
            int size = major && !ferry && view.Zoom >= 14 ? 12 : 10;
            var glyphs = layout.Measure(name,size,oblique:!ferry && waterway is ("river" or "stream"));
            if (glyphs.Count == 0) continue;
            float width = glyphs.Sum(g => g.Width);
            var path = new RoadPath(feature.Points.Select(view.Screen));
            if (path.Length < width+6) continue;
            var ink = SKColor.Parse(ferry ? "#6666ff" : "#4d80b3");
            var halo = ferry ? SKColors.Transparent : new SKColor(255,255,255,153);
            foreach (double center in path.Centers(view,ferry ? 1000 : 500,width))
            {
                foreach (int delta in new[]{0,20,-20,40,-40,80,-80})
                {
                    var run = path.Follow(center+delta,glyphs,width,ferry ? -8 : major ? 0 : 8);
                    if (run != null && layout.TryDraw(name,run,ink,halo,0,repeat:ferry ? 0 : 200,alongRoad:false))
                        break;
                }
            }
        }
    }

    void DrawArrows(Layout layout, Feature[] features, View view)
    {
        foreach (var f in OrderedRoads(features))
        {
            string? direction = f.Tags.GetValueOrDefault("oneway");
            if (direction is not ("yes" or "1" or "true" or "-1") &&
                (f.Tags.GetValueOrDefault("junction") != "roundabout" || direction is "no" or "reversible" or "0" or "false")) continue;
            bool trail = f.Kind is "cycleway" or "footway" or "path" or "steps" or "track" or "bridleway";
            if (!trail && !Streets.ContainsKey(f.Kind) && f.Kind is not ("bus_guideway" or "raceway")) continue;
            var path = new RoadPath(f.Points.Select(view.Screen));
            if (path.Length < 12) continue;
            var brush = brushes.GetValueOrDefault(f.Kind,brushes["road"]);
            var fill = f.IsTunnel ? TunnelFill(f.Kind,brush.Fill) : brush.Fill;
            var basis = trail ? brush.Fill : f.Kind is "road" or "service" ? brushes["residential"].Edge!.Value : brush.Edge ?? brush.Fill;
            basis.ToHsl(out float h,out float s,out float l);
            int darken = f.Kind switch {
                "motorway" or "trunk" or "pedestrian" or "cycleway" => 25,
                "primary" => 15, "secondary" or "track" => 10,
                "tertiary" or "living_street" or "bus_guideway" => 30,
                "raceway" => 50, "footway" or "steps" or "path" => 35, _ => 40
            };
            var color = SKColor.FromHsl(h,s,Math.Max(0,l-darken));
            // Centers includes marker width in the pitch (168 + 12 = 180 px).
            foreach (double center in path.Centers(view,168,12))
            {
                foreach (double delta in new[]{0,15,-15,30,-30,45,-45,60,-60,75,-75,90,-90})
                {
                    double d = center+delta;
                    if (d < 6 || d > path.Length-6) continue;
                    var a = path.At(d-6);
                    var b = path.At(d+6);
                    float angle = (float)Math.Atan2(b.Y-a.Y,b.X-a.X);
                    var point = path.At(d);
                    if (direction == "-1") angle += MathF.PI;
                    if (trail) point = new(point.X-3*Math.Sin(angle),point.Y+3*Math.Cos(angle));
                    if ((trail || layout.ShowsRoad(point.X,point.Y,fill)) && layout.Direction(point,angle,color,trail)) break;
                }
            }
        }
    }
    sealed class RoadPath
    {
        readonly List<Pt> points = [];
        readonly List<double> distance = [];
        public double Length => distance[^1];

        public RoadPath(IEnumerable<Pt> source)
        {
            foreach (var p in source)
            {
                if (points.Count > 0 && p == points[^1]) continue;
                distance.Add(points.Count == 0 ? 0 : Length + double.Hypot(p.X-points[^1].X,p.Y-points[^1].Y));
                points.Add(p);
            }
        }

        public Pt At(double d)
        {
            int i = distance.BinarySearch(d);
            if (i >= 0) return points[i];
            i = Math.Clamp(~i,1,points.Count-1);
            double t = (d-distance[i-1])/(distance[i]-distance[i-1]);
            var a = points[i-1];
            var b = points[i];
            return new(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y));
        }

        public IEnumerable<double> Centers(View view, int spacing, float width)
        {
            // Restrict work to the visible arc, even at z22 on a long way.
            double radius = double.Hypot(view.Width,view.Height)/2;
            double nearest = double.MaxValue, middle = 0;
            var centers = new SortedSet<double>();
            for (int i=1;i<points.Count;i++)
            {
                var a = points[i-1];
                var b = points[i];
                double dx = b.X-a.X, dy = b.Y-a.Y;
                double t = Math.Clamp(((view.Width/2-a.X)*dx+(view.Height/2-a.Y)*dy)/(dx*dx+dy*dy),0,1);
                double d = double.Hypot(a.X+t*dx-view.Width/2,a.Y+t*dy-view.Height/2);
                if (d > radius+width) continue;
                double arc = distance[i-1]+t*(distance[i]-distance[i-1]);
                if (d < nearest) { nearest = d; middle = arc; }
                double start = Math.Max(distance[i-1],arc-radius-width);
                double stop = Math.Min(distance[i],arc+radius+width);
                double repeats = Math.Max(1,Math.Round(Length/(spacing+width)));
                double step = Length/repeats;
                for (double m=step/2+Math.Ceiling((start-step/2)/step)*step;m<=stop;m+=step)
                {
                    var p = At(m);
                    if (p.X >= 0 && p.Y >= 0 && p.X <= view.Width && p.Y <= view.Height) centers.Add(m);
                }
            }
            if (Length >= width+6 && nearest < radius && centers.Count == 0)
            {
                double candidate = Math.Clamp(middle,width/2+3,Length-width/2-3);

                centers.Add(candidate);
            }
            return centers;
        }

        public List<Positioned>? Follow(double center, List<Glyph> glyphs, float width, int offset)
        {
            if (center < width/2+2 || center > Length-width/2-2) return null;
            var start = At(center-width/2);
            var end = At(center+width/2);
            int sign = end.X < start.X || (end.X == start.X && end.Y > start.Y) ? -1 : 1;
            double cursor = center-sign*width/2;
            var run = new List<Positioned>();
            foreach (var glyph in glyphs)
            {
                var a = At(cursor);
                var p = At(cursor+sign*glyph.Width/2);
                cursor += sign*glyph.Width;
                var b = At(cursor);
                float angle = (float)Math.Atan2(b.Y-a.Y,b.X-a.X);
                if (run.Count > 0 && (Math.Abs(angle-run[^1].Angle) > Math.PI/8 ||
                    Math.Abs(angle-run[0].Angle) > Math.PI/3)) return null;
                run.Add(new(glyph,(float)p.X-offset*MathF.Sin(angle),(float)p.Y+offset*MathF.Cos(angle),angle));
            }
            return run;
        }
    }
}
