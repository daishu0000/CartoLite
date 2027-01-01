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
            "service" => 16,
            "track" => 15,
            "footway" or "cycleway" or "path" or "steps" or "bridleway" => 16,
            _ => 99
        };
        if (z < min) return 0;
        if (z >= 19 && min <= 15) return 12;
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

    void DrawRoadNames(Layout layout, Feature[] features, View view)
    {
        var groups = features.Where(f => !string.IsNullOrWhiteSpace(f.Name) && f.Anchor == null && f.Tags.ContainsKey("highway") &&
                f.WorldArea == 0 && RoadSize(f.Kind,view.Zoom) > 0)
            .GroupBy(f => (Name:f.Name!.Trim(),f.Kind,f.Layer,f.IsTunnel))
            .OrderByDescending(g => brushes.GetValueOrDefault(g.Key.Kind,brushes["road"]).Order)
            .ThenByDescending(g => g.Key.Layer);
        foreach (var group in groups)
        {
            var (name,kind,_,tunnel) = group.Key;
            var glyphs = layout.Measure(name,RoadSize(kind,view.Zoom));
            if (glyphs.Count == 0) continue;
            bool pathLabel = kind is "track" or "footway" or "cycleway" or "path" or "steps" or "bridleway";
            int offset = !pathLabel ? 0 : view.Zoom >= 17 ? 9 : view.Zoom >= 16 ? 7 : 5;
            var surface = brushes.GetValueOrDefault(kind,brushes["road"]).Fill;
            var halo = pathLabel ? new SKColor(255,255,255,153) : tunnel ? TunnelFill(kind,surface) : surface;
            float width = glyphs.Sum(g => g.Width);
            int spacing = view.Zoom >= 17 && kind is "residential" or "unclassified" or "road" ? 400 : 300;
            // Parallel carriageways and fragments at layer changes need a shared exclusion distance.
            int repeat = spacing/2;
            foreach (var chain in Chains(group))
            {
                var path = new RoadPath(chain.Select(view.Screen));
                if (path.Length < width+6) continue;
                // Try alternatives close to each repeat position for bends and intersections.
                foreach (double center in path.Centers(view,spacing,width,preferCenter:true))
                {
                    foreach (var delta in new[]{0,20,-20,40,-40,70,-70})
                    {
                        var run = path.Follow(center+delta,glyphs,width,offset);
                        if (run == null) continue;
                        if (!pathLabel && view.Zoom >= 16 && run.Any(p => !layout.ShowsRoad(p.X,p.Y,halo))) continue;
                        if (layout.TryDraw(name,run,SKColors.Black,halo,0,repeat)) break;
                    }
                }
            }
        }
    }

    static IEnumerable<List<Pt>> DirectedChains(IEnumerable<Feature> group)
    {
        var parts = group.Select(f => f.Points).ToList();
        while (parts.Count > 0)
        {
            var line = parts[^1].ToList();
            parts.RemoveAt(parts.Count-1);
            while (parts.FindIndex(p => p[0] == line[^1]) is int next && next >= 0)
            {
                line.AddRange(parts[next].Skip(1));
                parts.RemoveAt(next);
            }
            while (parts.FindIndex(p => p[^1] == line[0]) is int prev && prev >= 0)
            {
                line.InsertRange(0,parts[prev].SkipLast(1));
                parts.RemoveAt(prev);
            }
            yield return line;
        }
    }

    void DrawArrows(Layout layout, Feature[] features, View view)
    {
        foreach (var group in features.Where(f => f.WorldArea == 0 && f.Points.Length > 1 &&
                     !f.Kind.EndsWith("_line",StringComparison.Ordinal) &&
                     f.Tags.ContainsKey("highway") && f.Tags.GetValueOrDefault("oneway") is "yes" or "1" or "true" or "-1")
                     .GroupBy(f => (f.Name,f.Kind,f.Layer,f.IsTunnel,Direction:f.Tags["oneway"]))
                     .OrderByDescending(g => g.Key.Layer))
        foreach (var line in DirectedChains(group))
        {
            var path = new RoadPath(line.Select(view.Screen));
            if (path.Length < 36) continue;
            var color = SKColor.Parse(group.Key.Kind switch {
                "motorway" => "#731332", "trunk" => "#612516", "primary" => "#543800",
                "secondary" => "#444c03", _ => "#555555"
            });
            foreach (double center in path.Centers(view,168,12))
            {
                foreach (double delta in new[]{0,30,-30,60,-60})
                {
                    double d = center+delta;
                    if (d < 12 || d > path.Length-12) continue;
                    var a = path.At(d-6);
                    var b = path.At(d+6);
                    float angle = (float)Math.Atan2(b.Y-a.Y,b.X-a.X);
                    if (group.Key.Direction == "-1") angle += MathF.PI;
                    var point = path.At(d);
                    var fill = brushes.GetValueOrDefault(group.Key.Kind,brushes["road"]).Fill;
                    if (group.Key.IsTunnel) fill = TunnelFill(group.Key.Kind,fill);
                    if (layout.ShowsRoad(point.X,point.Y,fill) && layout.Direction(point,angle,color)) break;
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

        public IEnumerable<double> Centers(View view, int spacing, float width, bool preferCenter = false)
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
            // A long way may straddle a viewport with its nearest two repeats
            // both far from the center. Avoid an empty center on parallel roads.
            if (nearest < radius && (centers.Count == 0 ||
                (preferCenter && nearest < 96 && centers.All(c => Math.Abs(c-middle) > spacing*.42))))
            {
                double candidate = Math.Clamp(middle,width/2+3,Length-width/2-3);
                centers.RemoveWhere(c => Math.Abs(c-candidate) < spacing*.72);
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
