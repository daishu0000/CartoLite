using System.Diagnostics;
using System.Text;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using Xunit;

public class MapTests
{
    [Fact]
    public void Projection()
    {
        Assert.Equal(new Pt(.5,.5),Pt.Project(0,0));
        var p = Pt.Project(114.344,30.522);
        Assert.Equal(114.344,p.Degrees().X,9);
        Assert.Equal(30.522,p.Degrees().Y,9);
        Assert.Equal((107167,53857),p.Tile(17));
        Assert.Equal((3,3),Pt.Project(180,-90).Tile(2));
        Assert.Equal(0,Pt.Project(0,90).Y,9);
        var view = new View(p,16,800,600);
        var anchor = view.World(127,233);
        for (int i=0;i<100;i++) view = view.ZoomAt(127,233,i%2==0 ? .5 : -.5);
        Assert.Equal(anchor.X,view.World(127,233).X,12);
        Assert.Equal(anchor.Y,view.World(127,233).Y,12);
        Assert.Equal(420,view.Pan(20,0).Screen(p).X,6);
    }

    static Map Parse(string xml) => Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    const string Sample = """
        <osm version="0.6">
          <way id="1"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="1"/><tag k="highway" v="primary"/></way>
          <way id="2"><nd ref="1"/><nd ref="2"/><nd ref="9"/><nd ref="3"/><nd ref="1"/>
            <tag k="building" v="yes"/><tag k="highway" v="service"/></way>
          <way id="3"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="1"/><tag k="building" v="yes"/><tag k="area" v="no"/></way>
          <node id="1" lat="0" lon="0"/>
          <node id="2" lat="1" lon="0"/>
          <node id="3" lat="1" lon="1"/>
          <node id="5000000000" lat="0.5" lon="0.5"><tag k="name:zh" v="武汉"/></node>
          <relation id="1"><member type="way" ref="1" role="inner"/></relation>
        </osm>
        """;

    [Fact]
    public void Assembly()
    {
        var map = Parse(Sample);
        Assert.Equal(1,map.Missing);
        Assert.Equal(1,map.SkippedAreas);
        Assert.Equal(4,map.Count);
        Assert.Equal("武汉",map.Places[5000000000].Tags["name:zh"]);
        Assert.Equal("inner",map.Relations.Single().Members.Single().Role);
        Assert.Equal(Pt.Project(1,1).X,map.Bounds.Right);
        var all = map.Query(new(0,0),new(1,1));
        Assert.Equal(4,all.Single(a=>a.Kind=="primary").Points.Length);
        Assert.All(all.Where(a=>a.Kind=="service"),a=>Assert.Equal(2,a.Points.Length));
    }

    [Fact]
    public void RejectBadInput()
    {
        Assert.Throws<System.Xml.XmlException>(()=>Parse(""));
        Assert.Throws<System.Xml.XmlException>(()=>Parse("<osm version='0.6'>"));
        Assert.Throws<System.Xml.XmlException>(()=>Parse("<!DOCTYPE osm>"+Sample));
        Assert.Throws<NotSupportedException>(()=>Parse("<osm version='0.5'/>"));
        Assert.Throws<InvalidDataException>(()=>Parse("<osm version='0.6'/>"));
        Assert.Throws<OperationCanceledException>(()=>Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(Sample)),null,new(true)));
    }

    [Theory]
    [InlineData("natural","water","#aad3df")]
    [InlineData("building","yes","#d9d0c9")]
    [InlineData("leisure","park","#c8facc")]
    public void AreaColors(string key,string value,string color)
    {
        var map = Parse(Sample.Replace("k=\"highway\" v=\"primary\"", $"k=\"{key}\" v=\"{value}\""));
        using var frame = new Renderer().Render(map,new View(Pt.Project(.2,.7),16,300,300));
        Assert.Equal(SKColor.Parse(color),frame.GetPixel(150,150));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void Export(double dpi)
    {
        var map = Parse(Sample);
        var v = new View(Pt.Project(0,.5),12,600,400).ZoomAt(200,100,.5).Pan(20,-15);
        using var frame = new Renderer().Render(map,v,dpi);
        Assert.Equal((int)(600*dpi),frame.Width);
        Assert.Equal((int)(400*dpi),frame.Height);
        using var output = new MemoryStream();
        Renderer.Export(frame,output);
        using var decoded = SKBitmap.Decode(output.ToArray());
        Assert.True(decoded.GetPixelSpan().SequenceEqual(frame.GetPixelSpan()));
        Assert.Contains(SKColor.Parse("#fcd6a4"),frame.Pixels);
    }

    [Fact]
    public async Task LocalSamples()
    {
        var root = Path.GetFullPath("../../../../../",AppContext.BaseDirectory);
        if (!Directory.Exists(Path.Combine(root,"samples"))) return;
        var dir = Directory.CreateDirectory(Path.Combine(root,"artifacts","preview-m2.5.2")).FullName;
        var renderer = new Renderer();
        foreach (var name in new[]{"wuhanligong","caihong","wuhanligong"})
        {
            var timer = Stopwatch.StartNew();
            var map = await Osm.LoadAsync(Path.Combine(root,"samples",name+".osm"),null,default);
            var load = timer.Elapsed.TotalMilliseconds;
            Assert.True(map.Count > 0);
            var view = View.Fit(map.Bounds,1000,720);
            timer.Restart();
            using var frame = renderer.Render(map,view);
            var draw = timer.Elapsed.TotalMilliseconds;
            var labels = renderer.Labels;
            var iconCount = renderer.Icons.Count;
            Assert.True(iconCount > 0);
            foreach (var icon in renderer.Icons)
                Assert.DoesNotContain(labels,l => l.Bounds.IntersectsWith(icon.Bounds));
            Assert.NotEmpty(labels);
            Assert.Contains(labels,l => l.AlongRoad);
            Assert.Contains(labels,l => l.Lines > 1);
            using (var noRoads = renderer.Render(map,view,1,Layers.All & ~Layers.Roads))
                Assert.DoesNotContain(renderer.Labels,l => l.AlongRoad);
            Assert.Contains(labels,l => l.Text.Any(c => c >= '一' && c <= '龥'));
            Assert.Equal(name == "caihong" ? 0 : 4,map.InvalidRelations.Count);
            Assert.Contains(map.Query(new(0,0),new(1,1)),f => f.FromRelation && f.Holes.Length > 0);
            for (int i=0;i<labels.Count;i++)
                Assert.DoesNotContain(labels.Skip(i+1),l => l.Bounds.IntersectsWith(labels[i].Bounds));
            using var plain = renderer.Render(map,view,1,Layers.All & ~Layers.Labels);
            Assert.Empty(renderer.Labels);
            Assert.Equal(iconCount,renderer.Icons.Count);
            Assert.False(plain.GetPixelSpan().SequenceEqual(frame.GetPixelSpan()));
            foreach (var layer in new[]{Layers.Land,Layers.Green,Layers.Buildings,Layers.Roads,Layers.Water,Layers.Poi})
            {
                using var without = renderer.Render(map,view,1,Layers.All & ~Layers.Labels & ~layer);
                Assert.False(plain.GetPixelSpan().SequenceEqual(without.GetPixelSpan()),$"{name} {layer}");
            }
            using var restored = renderer.Render(map,view);
            Assert.True(frame.GetPixelSpan().SequenceEqual(restored.GetPixelSpan()));
            Assert.Equal(0,renderer.MissingGlyphs);
            using var file = File.Create(Path.Combine(dir,name+".png"));
            Renderer.Export(frame,file);
            Assert.True(frame.Pixels.Distinct().Count()>100);
            File.AppendAllText(Path.Combine(dir,"metrics.txt"),
                $"{name} count={map.Count} icons={iconCount} labels={labels.Count} roads={labels.Count(l=>l.AlongRoad)} wrapped={labels.Count(l=>l.Lines>1)} relationsSkipped={map.InvalidRelations.Count} missing={map.Missing} skipped={map.SkippedAreas} load={load:F1}ms draw={draw:F1}ms peak={Process.GetCurrentProcess().PeakWorkingSet64/1048576}MiB\n");
            if (name=="caihong")
            {
                var rental = map.Query(new(0,0),new(1,1)).First(f => f.Tags.GetValueOrDefault("amenity")=="bicycle_rental");
                using var detail = renderer.Render(map,new(rental.Anchor!.Value,18,640,400));
                Assert.Contains(renderer.Icons,i => i.Symbol=="rental_bicycle");
                using var detailFile = File.Create(Path.Combine(dir,"caihong-detail.png"));
                Renderer.Export(detail,detailFile);
                continue;
            }
            Assert.Equal(Pt.Project(114.33368,30.52878).X,map.Bounds.Left,10);
            using var tile = renderer.Render(map,new(new((107167.5)/131072,(53857.5)/131072),17,256,256));
            using var tileFile = File.Create(Path.Combine(dir,"17-107167-53857.png"));
            Renderer.Export(tile,tileFile);
            Assert.Contains(renderer.Labels,l => l.Text=="珞狮路" && l.AlongRoad);
            Assert.Contains(renderer.Labels,l => l.Text=="西23栋" && l.Lines>1);
            if (Directory.Exists(Path.Combine(root,"reference","tiles-hubei-261002")))
            {
                Compare(root,dir,map,renderer,"comparison",[(16,53583,26928),(17,107167,53857),(18,214334,107714)]);
                Compare(root,dir,map,renderer,"walking",[(17,107170,53857),(17,107168,53856),(17,107169,53854)]);
                Compare(root,dir,map,renderer,"green-poi",[(17,107170,53857),(18,214340,107712),(18,214339,107708)]);
            }
        }
    }

    static void Compare(string root, string dir, Map map, Renderer renderer, string name, (int Z,int X,int Y)[] tiles)
    {
        // Crop the center of a larger viewport to include cross-tile labels. Credit
        // belongs to the comparison sheet, outside the matching pixel extents.
        using var sheet = new SKBitmap(602,861);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.White);
        using var font = new SKFont(SKTypeface.Default,14);
        using var paint = new SKPaint { IsAntialias=true, Color=SKColor.Parse("#244455") };
        void Caption(string text,float x,float y) => canvas.DrawText(text,x,y,SKTextAlign.Left,font,paint);
        Caption("OpenStreetMap Carto",50,24);
        Caption("CartoLite M2.5.2",326,24);
        int top = 36;
        foreach (var (z,x,y) in tiles)
        {
            using var reference = SKBitmap.Decode(Path.Combine(root,"reference","tiles-hubei-261002",
                z.ToString(),x.ToString(),y+".png"));
            Assert.Equal(256,reference.Width);
            var v = new View(new((x+.5)/(1<<z),(y+.5)/(1<<z)),z,768,768);
            using var actual = renderer.Render(map,v);
            if (name=="green-poi")
            {
                var region = new SKRect(256,256,512,512);
                var icons = renderer.Icons.Where(i => i.Bounds.IntersectsWith(region)).ToArray();
                Assert.NotEmpty(icons);
                File.AppendAllText(Path.Combine(dir,"details.txt"),$"{z}/{x}/{y} {string.Join(",",icons.Select(i=>i.Symbol))}\n");
                if (z == 18) Assert.Contains(icons,i => i.Symbol=="cafe");
                if (x == 214340) Assert.Contains(icons,i => i.Symbol=="copyshop");
                if (z == 17)
                {
                    int expected = 0, matched = 0;
                    foreach (var c in new[]{"#add19e","#cdebb0","#c8facc"})
                    {
                        var target = SKColor.Parse(c);
                        for (int py=0;py<256;py++)
                        for (int px=0;px<256;px++)
                        {
                            if (reference.GetPixel(px,py) != target) continue;
                            expected++;
                            if (actual.GetPixel(px+256,py+256) == target) matched++;
                        }
                    }
                    File.AppendAllText(Path.Combine(dir,"details.txt"),$"green {matched}/{expected}\n");
                    Assert.True(expected > 5000 && matched > .75*expected);
                }
            }
            Caption("z"+z,9,top+128);
            canvas.DrawBitmap(reference,50,top);
            canvas.DrawBitmap(actual,new SKRect(256,256,512,512),new SKRect(326,top,582,top+256));
            top += 268;
        }
        Caption("© OpenStreetMap contributors  ·  openstreetmap.org/copyright",50,850);
        using var output = File.Create(Path.Combine(dir,name+".png"));
        Renderer.Export(sheet,output);
    }
}
