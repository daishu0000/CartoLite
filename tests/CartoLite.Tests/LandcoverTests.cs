using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using System.Text;
using Xunit;

public class LandcoverTests
{
    static Map Parse(string elements) => Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(
        "<osm version='0.6'>"+elements+"</osm>")));
    static readonly View Camera = new(Pt.Project(0,0),17,320,320);
    static Map Area(string key,string value,string extra="") => Parse($"""
        <node id="1" lat="-.01" lon="-.01"/><node id="2" lat="-.01" lon=".01"/>
        <node id="3" lat=".01" lon=".01"/><node id="4" lat=".01" lon="-.01"/>
        <way id="42"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
        <tag k="{key}" v="{value}"/>{extra}</way>
        """);

    [Theory]
    [InlineData("landuse","grass","#cdebb0",false)]
    [InlineData("leisure","park","#c8facc",false)]
    [InlineData("leisure","garden","#cdebb0",true)]
    [InlineData("landuse","forest","#add19e",true)]
    [InlineData("natural","wood","#add19e",true)]
    [InlineData("natural","scrub","#c8d7ab",true)]
    [InlineData("landuse","vineyard","#aedfa3",true)]
    [InlineData("landuse","allotments","#c9e1bf",true)]
    [InlineData("landuse","orchard","#aedfa3",true)]
    [InlineData("landuse","cemetery","#aacbaf",false)]
    [InlineData("natural","wetland","#cdebb0",false)]
    public void LandColorAndPattern(string key,string value,string color,bool textured)
    {
        var map = Area(key,value);
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera);
        var pixels = frame.Pixels.Take(320*280).ToArray();
        Assert.Contains(SKColor.Parse(color),pixels);
        Assert.Equal(textured,pixels.Distinct().Count() > 1);
        using var hidden = renderer.Render(map,Camera,1,Layers.All & ~Layers.Green);
        Assert.Equal(SKColor.Parse("#f2efe9"),hidden.GetPixel(60,60));
    }

    [Fact]
    public void RoadConstructionDoesNotFillTheAreaBetweenItsEndpoints()
    {
        var map = Parse("""
            <node id="1" lon="-.001" lat="-.001"/><node id="2" lon="-.001" lat=".001"/>
            <node id="3" lon=".001" lat=".001"/>
            <way id="42"><nd ref="1"/><nd ref="2"/><nd ref="3"/>
              <tag k="highway" v="construction"/><tag k="construction" v="primary"/>
              <tag k="tunnel" v="yes"/>
            </way>
            """);
        var renderer = new Renderer();
        var background = SKColor.Parse("#f2efe9");
        using var land = renderer.Render(map,Camera,layers: Layers.Land,attribution: false);
        Assert.All(land.Pixels,pixel => Assert.Equal(background,pixel));
        using var roads = renderer.Render(map,Camera,layers: Layers.Roads,attribution: false);
        Assert.Contains(roads.Pixels,pixel => pixel != background);
        Assert.Equal(background,roads.GetPixel(145,145));
    }

    [Fact]
    public void CemeteryFillKeepsExistingNatureReserveLabel()
    {
        var map = Area("landuse","cemetery","<tag k='leisure' v='nature_reserve'/><tag k='name' v='Abney Park'/>");
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera,attribution: false);
        Assert.Contains(SKColor.Parse("#aacbaf"),frame.Pixels);
        Assert.Contains(renderer.Labels,label => label.Text == "Abney Park");
    }

    [Fact]
    public void IndustrialFillUsesLandLayerWithoutAddingText()
    {
        var map = Area("landuse","industrial","<tag k='name' v='Industrial estate'/>");
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera with { Zoom = 14 },layers: Layers.Land | Layers.Labels,attribution: false);
        Assert.Equal(SKColor.Parse("#ebdbe8"),frame.GetPixel(160,160));
        Assert.Empty(renderer.Labels);
        using var hidden = renderer.Render(map,Camera with { Zoom = 12 },layers: Layers.Land,attribution: false);
        Assert.Equal(SKColor.Parse("#f2efe9"),hidden.GetPixel(160,160));
    }

    [Theory]
    [InlineData("needleleaved")]
    [InlineData("broadleaved")]
    [InlineData("mixed")]
    [InlineData("leafless")]
    public void ForestFollowsMapWhenPanning(string leaf)
    {
        var map = Area("natural","wood",$"<tag k='leaf_type' v='{leaf}'/>");
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera);
        using var moved = renderer.Render(map,Camera.Pan(19,8));
        int textured = 0;
        var fill = SKColor.Parse("#add19e");
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            var color = frame.GetPixel(x,y);
            if (color != fill) textured++;
            Assert.Equal(color,moved.GetPixel(x+19,y+8));
        }
        Assert.True(textured>0);
        using var small = renderer.Render(map,Camera with {Zoom=12});
        Assert.Equal(fill,small.GetPixel(160,160));
    }

    [Fact]
    public void UnnamedPoiAndIndependentLayerExport()
    {
        var map = Parse("<node id='1' lat='0' lon='0'><tag k='amenity' v='restaurant'/></node>");
        var renderer = new Renderer();
        using var far = renderer.Render(map,Camera with { Zoom=16 });
        Assert.Empty(renderer.Icons);
        using var dot = renderer.Render(map,Camera);
        Assert.Equal("dot",Assert.Single(renderer.Icons).Symbol);
        using var detail = renderer.Render(map,Camera with { Zoom=18 },1.5,Layers.Poi);
        Assert.Equal("restaurant",Assert.Single(renderer.Icons).Symbol);
        Assert.Contains(SKColor.Parse("#c77400"),detail.Pixels);
        using var stream = new MemoryStream();
        Renderer.Export(detail,stream);
        using var png = SKBitmap.Decode(stream.ToArray());
        Assert.True(detail.GetPixelSpan().SequenceEqual(png.GetPixelSpan()));
        using var hidden = renderer.Render(map,Camera with { Zoom=18 },1.5,Layers.All & ~Layers.Poi);
        Assert.Empty(renderer.Icons);
        Assert.DoesNotContain(SKColor.Parse("#c77400"),hidden.Pixels);
    }

    [Fact]
    public void UnnamedParkingPolygonHasIcon()
    {
        var renderer = new Renderer();
        var map = Area("amenity","parking");
        using var frame = renderer.Render(map,Camera with { Zoom = 15 });
        Assert.Equal("parking",Assert.Single(renderer.Icons).Symbol);
        using var oversized = renderer.Render(map,Camera);
        Assert.Empty(renderer.Icons);
    }

    [Fact]
    public void HigherPriorityIconWins()
    {
        var renderer = new Renderer();
        var map = Parse("""
            <node id="1" lat="0" lon="0"><tag k="amenity" v="cafe"/></node>
            <node id="2" lat="0" lon="0"><tag k="amenity" v="hospital"/></node>
            """);
        using var frame = renderer.Render(map,Camera with {Zoom=18});
        Assert.Equal("hospital",Assert.Single(renderer.Icons).Symbol);
    }
}
