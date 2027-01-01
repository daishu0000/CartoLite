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
    [InlineData("man_made","pier","pier_line",12)]
    [InlineData("man_made","breakwater","breakwater_line",12)]
    [InlineData("man_made","groyne","groyne_line",12)]
    [InlineData("waterway","dam","dam_line",13)]
    [InlineData("waterway","weir","weir_line",13)]
    [InlineData("waterway","lock_gate","lock_gate_line",13)]
    [InlineData("railway","rail","railway_line",8)]
    [InlineData("railway","tram","railway_line",12)]
    [InlineData("aerialway","gondola","aerialway_line",12)]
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
