using System.Reflection;
using System.Text;
using System.Text.Json;
using CartoLite.Core;
using CartoLite.Rendering;
using Xunit;

public class PoiTests
{
    static Map Parse(string elements) => Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(
        "<osm version='0.6'>" + elements + "</osm>")));

    static View Camera(double zoom) => new(Pt.Project(0,0),zoom,256,256);

    [Theory]
    [InlineData("amenity","fire_station","firestation",16)]
    [InlineData("amenity","bicycle_repair_station","bicycle_repair_station",19)]
    [InlineData("amenity","bench","bench",19)]
    [InlineData("leisure","playground","playground",17)]
    [InlineData("tourism","picnic_site","picnic",16)]
    [InlineData("tourism","alpine_hut","alpinehut",13)]
    [InlineData("barrier","lift_gate","lift_gate",17)]
    [InlineData("railway","tram_stop","square",14)]
    [InlineData("railway","halt","square",13)]
    [InlineData("aerialway","station","square",13)]
    [InlineData("power","tower","power_tower_small",14)]
    [InlineData("waterway","lock_gate","dot",17)]
    public void ImportsUnnamedPointsAtTheCartoThreshold(string key, string value, string symbol, int zoom)
    {
        var map = Parse($"""<node id="1" lat="0" lon="0"><tag k="{key}" v="{value}"/></node>""");
        var renderer = new Renderer();
        using var previous = renderer.Render(map,Camera(zoom-.01),layers: Layers.Poi);
        Assert.Empty(renderer.Icons);
        using var actual = renderer.Render(map,Camera(zoom),layers: Layers.Poi);
        Assert.Equal(symbol,Assert.Single(renderer.Icons).Symbol);
    }

    [Theory]
    [InlineData("highway","bus_stop",16,"square",6,17,"bus_stop")]
    [InlineData("shop","butcher",17,"dot",4,18,"butcher")]
    [InlineData("shop","motorcycle_repair",17,"dot",4,18,"motorcycle_repair")]
    [InlineData("railway","station",12,"square",4,13,"square")]
    public void ReplacesLowZoomMarkers(string key, string value, int low, string before, float width,
        int high, string after)
    {
        var map = Parse($"""<node id="1" lat="0" lon="0"><tag k="{key}" v="{value}"/></node>""");
        var renderer = new Renderer();
        using var previous = renderer.Render(map,Camera(low),layers: Layers.Poi);
        var icon = Assert.Single(renderer.Icons);
        Assert.Equal(before,icon.Symbol);
        Assert.Equal(width+2,icon.Bounds.Width);
        using var actual = renderer.Render(map,Camera(high),layers: Layers.Poi);
        Assert.Equal(after,Assert.Single(renderer.Icons).Symbol);
    }

    [Theory]
    [InlineData("", "christian")]
    [InlineData("<tag k='denomination' v='mormon'/>","place_of_worship")]
    public void UsesReligiousVariants(string extraTags, string symbol)
    {
        var map = Parse($"""
            <node id="1" lat="0" lon="0"><tag k="amenity" v="place_of_worship"/>
              <tag k="religion" v="christian"/>{extraTags}</node>
            """);
        var renderer = new Renderer();
        using var actual = renderer.Render(map,Camera(16),layers: Layers.Poi);
        Assert.Equal(symbol,Assert.Single(renderer.Icons).Symbol);
    }

    [Fact]
    public void ElevatorWayIsNotARoadAndElevatorNodeKeepsItsIcon()
    {
        var map = Parse("""
            <node id="1" lat="0" lon="0"><tag k="highway" v="elevator"/></node>
            <node id="2" lat=".0001" lon=".0001"/>
            <node id="4" lat=".0002" lon=".0002"/>
            <node id="5" lat=".0003" lon=".0002"/>
            <node id="6" lat=".0003" lon=".0003"/>
            <way id="3"><nd ref="1"/><nd ref="2"/><tag k="highway" v="elevator"/></way>
            <way id="7"><nd ref="4"/><nd ref="5"/><nd ref="6"/><nd ref="4"/>
              <tag k="highway" v="elevator"/><tag k="area" v="yes"/></way>
            """);
        Assert.DoesNotContain(map.Query(new(0,0),new(1,1)),f => f.Id == 3);
        var renderer = new Renderer();
        using var actual = renderer.Render(map,Camera(18),layers: Layers.Poi);
        var icon = Assert.Single(renderer.Icons);
        Assert.Equal("elevator",icon.Symbol);
        Assert.Equal(1,icon.Id);
    }

    [Theory]
    [InlineData("<tag k='tourism' v='information'/><tag k='information' v='office'/>",17)]
    [InlineData("<tag k='amenity' v='ferry_terminal'/>",15)]
    [InlineData("<tag k='tourism' v='information'/><tag k='information' v='map'/>",19)]
    [InlineData("<tag k='historic' v='monument'/>",16)]
    [InlineData("<tag k='historic' v='memorial'/><tag k='memorial' v='bust'/>",18)]
    [InlineData("<tag k='historic' v='memorial'/><tag k='memorial' v='plaque'/>",19)]
    public void UsesCartoTextThresholds(string tags,int zoom)
    {
        var map = Parse($"""<node id="1" lat="0" lon="0"><tag k="name" v="Test POI"/>{tags}</node>""");
        var renderer = new Renderer();
        using var early = renderer.Render(map,Camera(zoom-1),layers: Layers.Labels);
        Assert.Empty(renderer.Labels);
        using var actual = renderer.Render(map,Camera(zoom),layers: Layers.Labels);
        Assert.Equal("Test POI",Assert.Single(renderer.Labels).Text);
    }

    [Fact]
    public void ToiletsKeepTheirIconWithoutANameLabel()
    {
        var map = Parse("""
            <node id="1" lat="0" lon="0"><tag k="name" v="Restroom"/><tag k="amenity" v="toilets"/></node>
            """);
        var renderer = new Renderer();
        using var actual = renderer.Render(map,Camera(19),layers: Layers.Poi | Layers.Labels);
        Assert.Equal("toilets",Assert.Single(renderer.Icons).Symbol);
        Assert.Empty(renderer.Labels);
    }

    [Fact]
    public void UsesWayMidpointForLinearFord()
    {
        var map = Parse("""
            <node id="1" lat="0" lon="-.001"/><node id="2" lat="0" lon=".001"/>
            <way id="3"><nd ref="1"/><nd ref="2"/><tag k="highway" v="path"/><tag k="ford" v="yes"/></way>
            """);
        var renderer = new Renderer();
        using var actual = renderer.Render(map,Camera(16),layers: Layers.Poi);
        var icon = Assert.Single(renderer.Icons);
        Assert.Equal("ford",icon.Symbol);
        Assert.Equal(128,icon.Bounds.MidX,3);
    }

    [Fact]
    public void MainLineCrossingHonorsTheCartoLayerMinimum()
    {
        var map = Parse("""
            <node id="1" lat="0" lon="0"><tag k="railway" v="level_crossing"/></node>
            <node id="2" lat="0" lon=".001"/>
            <way id="3"><nd ref="1"/><nd ref="2"/><tag k="railway" v="rail"/></way>
            """);
        var renderer = new Renderer();
        using var early = renderer.Render(map,Camera(13),layers: Layers.Poi);
        Assert.Empty(renderer.Icons);
        using var actual = renderer.Render(map,Camera(14),layers: Layers.Poi);
        Assert.Equal("level_crossing",Assert.Single(renderer.Icons).Symbol);
        using var detailed = renderer.Render(map,Camera(16),layers: Layers.Poi);
        Assert.Equal("level_crossing2",Assert.Single(renderer.Icons).Symbol);
    }

    [Fact]
    public void LoadsEverySvgReferencedByTheImportedCartoRules()
    {
        var rules = JsonSerializer.Deserialize<Dictionary<string,string[][]>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"styles","poi.json")))!;
        var assets = rules.Where(entry => !entry.Key.StartsWith('$'))
            .SelectMany(entry => entry.Value).Where(rule => rule[3] == "file").Select(rule => rule[4]).Distinct();
        // Load through the same SVG reader as the renderer to detect unsupported asset geometry.
        var load = typeof(Renderer).GetNestedType("Artwork",BindingFlags.NonPublic)!.GetMethod("Load")!;
        foreach (var asset in assets)
        {
            var error = Record.Exception(() => load.Invoke(null,[asset]));
            Assert.True(error == null,$"{asset}: {error}");
        }
    }
}
