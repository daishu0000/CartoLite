using System.Text;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using Xunit;

public class InfrastructureTests
{
    static Map Read(string contents) => Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(
        "<osm version='0.6'>" + contents + "</osm>")));

    [Theory]
    [InlineData("river",14,4.5)]
    [InlineData("river",15,6)]
    [InlineData("river",16,8)]
    [InlineData("canal",14,2.8)]
    [InlineData("canal",15,3.5)]
    [InlineData("canal",16,4.2)]
    [InlineData("stream",14,2)]
    [InlineData("stream",15,2.5)]
    [InlineData("stream",16,3)]
    [InlineData("ditch",14,1.5)]
    [InlineData("ditch",16,2)]
    [InlineData("drain",15,2)]
    public void WaterwayWidthDependsOnTypeAndZoom(string kind, int zoom, double width)
    {
        var map = Read($"""
            <node id="1" lon="-.02" lat="0"/><node id="2" lon=".02" lat="0"/>
            <way id="10"><nd ref="1"/><nd ref="2"/><tag k="waterway" v="{kind}"/></way>
            """);
        const int dpi = 20;
        using var image = new Renderer().Render(map,new(Pt.Project(0,0),zoom,64,24),dpi,Layers.Water,false);
        var background = image.GetPixel(image.Width / 2,0);
        int painted = Enumerable.Range(0,image.Height).Count(y => image.GetPixel(image.Width / 2,y) != background);
        Assert.Equal((int)Math.Round(width * dpi),painted);
    }

    [Theory]
    [InlineData("man_made","pier","pier_line",12)]
    [InlineData("man_made","breakwater","breakwater_line",12)]
    [InlineData("man_made","groyne","groyne_line",12)]
    [InlineData("waterway","dam","dam_line",13)]
    [InlineData("waterway","weir","weir_line",13)]
    [InlineData("waterway","lock_gate","lock_gate_line",13)]
    [InlineData("railway","rail","railway_line",8)]
    [InlineData("railway","tram","railway_line",12)]
    [InlineData("aerialway","gondola","aerialway_line",12)]
    [InlineData("route","ferry","ferry_line",8)]
    [InlineData("power","line","power_line",14)]
    [InlineData("power","minor_line","power_line",16)]
    [InlineData("barrier","fence","barrier_line",16)]
    [InlineData("barrier","city_wall","barrier_line",15)]
    [InlineData("natural","cliff","cliff_line",13)]
    public void LineUsesCartoZoom(string key, string value, string kind, int zoom)
    {
        var water = value == "pier" ? """
            <node id="3" lon="-.5" lat="-.1"/><node id="4" lon=".5" lat="-.1"/>
            <node id="5" lon=".5" lat=".1"/><node id="6" lon="-.5" lat=".1"/>
            <way id="11"><nd ref="3"/><nd ref="4"/><nd ref="5"/><nd ref="6"/><nd ref="3"/>
              <tag k="natural" v="water"/></way>
            """ : "";
        var map = Read($"""
            <node id="1" lon="-.5" lat="0"/><node id="2" lon=".5" lat="0"/>
            <way id="10"><nd ref="1"/><nd ref="2"/><tag k="{key}" v="{value}"/></way>
            {water}
            """);
        Assert.Equal(kind,Assert.Single(map.Query(new(0,0),new(1,1)),f => f.Id == 10).Kind);
        var view = new View(Pt.Project(0,0),zoom,256,129);
        var renderer = new Renderer();
        using var before = renderer.Render(map,view with { Zoom = zoom-.01 });
        using var rendered = renderer.Render(map,view);
        var background = SKColor.Parse(value == "pier" ? "#aad3df" : "#f2efe9");
        Assert.All(Enumerable.Range(64,128),x => Assert.Equal(background,before.GetPixel(x,64)));
        Assert.Contains(Enumerable.Range(64,128),x => rendered.GetPixel(x,64) != background);
    }

    [Theory]
    [InlineData(13,0)]
    [InlineData(16,3)]
    [InlineData(17,6)]
    public void MarinaDrawsTwoBlueBandsInsideTheBoundary(int zoom,int width)
    {
        var view = new View(Pt.Project(0,0),zoom,256,256);
        var nw = view.World(64,64).Degrees();
        var se = view.World(192,192).Degrees();
        var map = Read(FormattableString.Invariant($"""
            <node id="1" lon="{nw.X:R}" lat="{nw.Y:R}"/><node id="2" lon="{se.X:R}" lat="{nw.Y:R}"/>
            <node id="3" lon="{se.X:R}" lat="{se.Y:R}"/><node id="4" lon="{nw.X:R}" lat="{se.Y:R}"/>
            <way id="10"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
              <tag k="leisure" v="marina"/></way>
            """));
        var renderer = new Renderer();
        using var image = renderer.Render(map,view,layers:Layers.Water,attribution:false);
        var background = SKColor.Parse("#f2efe9");
        Assert.Equal(background,image.GetPixel(63,128));
        Assert.Equal(background,image.GetPixel(64+width,128));
        if (width == 0) return;
        var inner = image.GetPixel(64,128);
        var outer = image.GetPixel(64+width-1,128);
        Assert.True(inner.Red < outer.Red && outer.Red < background.Red);
    }

    [Theory]
    [InlineData("waterway","dam","dam_area","#adadad",13)]
    [InlineData("man_made","breakwater","breakwater_area","#aaaaaa",12)]
    [InlineData("man_made","groyne","groyne_area","#aaaaaa",12)]
    [InlineData("man_made","pier","pier_area","#f2efe9",12)]
    public void WaterfrontAreaCoversWaterAtCartoZoom(string key, string value, string kind, string fill, int zoom)
    {
        var map = Read($"""
            <node id="1" lon="-.03" lat="-.03"/><node id="2" lon=".03" lat="-.03"/>
            <node id="3" lon=".03" lat=".03"/><node id="4" lon="-.03" lat=".03"/>
            <way id="10"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/><tag k="natural" v="water"/></way>
            <way id="11"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/><tag k="{key}" v="{value}"/></way>
            """);
        Assert.Equal(kind,Assert.Single(map.Query(new(0,0),new(1,1)),f => f.Id == 11).Kind);
        var view = new View(Pt.Project(0,0),zoom,256,256);
        var renderer = new Renderer();
        using var before = renderer.Render(map,view with { Zoom = zoom-.01 });
        Assert.Equal(SKColor.Parse("#aad3df"),before.GetPixel(128,128));
        using var rendered = renderer.Render(map,view);
        Assert.Equal(SKColor.Parse(fill),rendered.GetPixel(128,128));
    }

    [Fact]
    public void CoveredPlatformAreaMasksTunnelButKeepsSurfaceRail()
    {
        var map = Read("""
            <node id="1" lon="-.001" lat="-.0002"/><node id="2" lon=".001" lat="-.0002"/>
            <node id="3" lon=".001" lat=".0002"/><node id="4" lon="-.001" lat=".0002"/>
            <node id="5" lon="-.001" lat="0"/><node id="6" lon=".001" lat="0"/>
            <node id="7" lon="-.001" lat=".00008"/><node id="8" lon=".001" lat=".00008"/>
            <way id="10"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
              <tag k="railway" v="platform"/><tag k="area" v="yes"/><tag k="covered" v="yes"/><tag k="layer" v="-1"/></way>
            <way id="11"><nd ref="5"/><nd ref="6"/><tag k="railway" v="rail"/><tag k="tunnel" v="yes"/></way>
            <way id="12"><nd ref="7"/><nd ref="8"/><tag k="railway" v="rail"/></way>
            <way id="13"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
              <tag k="railway" v="platform"/><tag k="area" v="yes"/><tag k="location" v="underground"/></way>
            <way id="14"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
              <tag k="railway" v="platform"/><tag k="area" v="yes"/><tag k="subway" v="yes"/><tag k="level" v="-5"/></way>
            """);
        var features = map.Query(new(0,0),new(1,1)).ToArray();
        var platform = Assert.Single(features,f => f.Id == 10);
        Assert.Equal("platform_area",platform.Kind);
        Assert.Equal(-1,platform.Layer);
        Assert.DoesNotContain(features,f => f.Id is 13 or 14);
        var renderer = new Renderer();
        var view = new View(Pt.Project(0,0),18,256,256);
        using var before = renderer.Render(map,view with { Zoom = 15 });
        using var tile = renderer.Render(map,view);
        using var withoutRoads = renderer.Render(map,view,layers: Layers.All & ~Layers.Roads);
        var fill = SKColor.Parse("#bbbbbb");
        Assert.NotEqual(fill,before.GetPixel(128,128));
        Assert.All(Enumerable.Range(64,128),x => Assert.Equal(fill,tile.GetPixel(x,128)));
        Assert.Contains(Enumerable.Range(64,128),x => tile.GetPixel(x,113) == SKColor.Parse("#707070"));
        Assert.NotEqual(fill,withoutRoads.GetPixel(128,128));
    }

    [Fact]
    public void TramStopAndSurfaceTrackNamesUseCartoZoomThresholds()
    {
        var map = Read("""
            <node id="1" lon="-.002" lat="-.0006"/><node id="2" lon=".002" lat="-.0006"/>
            <node id="3" lon="0" lat=".0006"><tag k="railway" v="tram_stop"/>
              <tag k="public_transport" v="stop_position"/><tag k="name" v="Tram Stop"/></node>
            <way id="10"><nd ref="1"/><nd ref="2"/><tag k="railway" v="rail"/><tag k="name" v="Station Track"/></way>
            <way id="11"><nd ref="1"/><nd ref="2"/><tag k="railway" v="rail"/><tag k="name" v="Hidden Track"/>
              <tag k="tunnel" v="yes"/></way>
            """);
        var renderer = new Renderer();
        var view = new View(Pt.Project(0,0),18,512,512);
        using var low = renderer.Render(map,view with { Zoom = 15 });
        Assert.Empty(renderer.Labels);
        using var mid = renderer.Render(map,view with { Zoom = 16 });
        Assert.Equal("Tram Stop",Assert.Single(renderer.Labels).Text);
        using var high = renderer.Render(map,view);
        Assert.Contains(renderer.Labels,label => label.Text == "Tram Stop");
        Assert.Contains(renderer.Labels,label => label.Text == "Station Track" && label.AlongRoad);
        Assert.DoesNotContain(renderer.Labels,label => label.Text == "Hidden Track");
    }

    [Fact]
    public void BridgeNameUsesBridgeZoomAndArea()
    {
        var map = Read("""
            <node id="1" lon="-.003" lat="-.003"/><node id="2" lon=".003" lat="-.003"/>
            <node id="3" lon=".003" lat=".003"/><node id="4" lon="-.003" lat=".003"/>
            <way id="10"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
              <tag k="man_made" v="bridge"/><tag k="name" v="桥面名称"/></way>
            """);
        var view = new View(Pt.Project(0,0),12,256,256);
        var renderer = new Renderer();
        using var before = renderer.Render(map,view with { Zoom = 11.99 });
        Assert.Empty(renderer.Labels);
        using var rendered = renderer.Render(map,view);
        var label = Assert.Single(renderer.Labels);
        Assert.Equal("桥面名称",label.Text);
        Assert.Equal(11,label.Size);
        Assert.Equal(SKColors.Black,label.Color);
    }
}
