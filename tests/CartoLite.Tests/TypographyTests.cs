using System.Text;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using Xunit;

public class TypographyTests
{
    static Map Parse(string body) => Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(
        "<osm version='0.6'>" + body + "</osm>")));
    static readonly View Camera = new(Pt.Project(0,0),17,512,384);
    const string Building = """
        <node id="1" lat="-.0002" lon="-.0002"/><node id="2" lat=".0002" lon="-.0002"/>
        <node id="3" lat=".0002" lon=".0002"/><node id="4" lat="-.0002" lon=".0002"/>
        <way id="8"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
          <tag k="building" v="yes"/><tag k="name" v="西23栋"/></way>
        """;

    [Theory]
    [InlineData(16,null,0)]
    [InlineData(17,"12a",10)]
    [InlineData(18,"12a 2",10)]
    [InlineData(20,"12a 2",11)]
    public void AddressNodeUsesCartoZoomRules(int zoom, string? text, int size)
    {
        var map = Parse("""
            <node id="1" lon="0" lat="0">
              <tag k="addr:housenumber" v="12a"/><tag k="addr:unit" v="2"/>
            </node>
            """);
        var renderer = new Renderer();
        using var tile = renderer.Render(map,Camera with { Zoom=zoom },attribution:false);
        if (text == null) Assert.Empty(renderer.Labels);
        else
        {
            var label = Assert.Single(renderer.Labels);
            Assert.Equal(text,label.Text);
            Assert.Equal(size,label.Size);
            Assert.Equal(SKColor.Parse("#666666"),label.Color);
        }
    }

    [Fact]
    public void UnnamedBuildingUsesAddressAtInteriorPoint()
    {
        var map = Parse(Building.Replace("""<tag k="name" v="西23栋"/>""",
            """<tag k="addr:housenumber" v="12"/><tag k="addr:housename" v="Haus"/>"""));
        var renderer = new Renderer();
        using var tile = renderer.Render(map,Camera,attribution:false);
        var label = Assert.Single(renderer.Labels);
        Assert.Equal("12\nHaus",label.Text);
        Assert.Equal(2,label.Lines);
        Assert.True(label.Bounds.Contains((float)Camera.Width/2,(float)Camera.Height/2));
    }

    [Theory]
    [InlineData(17,4)]
    [InlineData(18,10)]
    public void FountainNameClearsItsMarkerAtCartoZoomAndOffset(int zoom, int offset)
    {
        var map = Parse("""
            <node id="1" lon="-.0002" lat="-.0002"/><node id="2" lon=".0002" lat="-.0002"/>
            <node id="3" lon=".0002" lat=".0002"/><node id="4" lon="-.0002" lat=".0002"/>
            <way id="8"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
              <tag k="natural" v="water"/><tag k="amenity" v="fountain"/><tag k="name" v="Brunnen"/>
            </way>
            """);
        var renderer = new Renderer();
        using var below = renderer.Render(map,Camera with { Zoom=16 },attribution:false);
        Assert.Empty(renderer.Labels);
        using var tile = renderer.Render(map,Camera with { Zoom=zoom },attribution:false);
        var label = Assert.Single(renderer.Labels);
        Assert.Equal("Brunnen",label.Text);
        Assert.Equal(SKColor.Parse("#576ddf"),label.Color);
        Assert.InRange(label.Bounds.Top,(float)Camera.Height/2+offset-2,(float)Camera.Height/2+offset);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void CartoBuildingThresholdAndWrap(double dpi)
    {
        var map = Parse(Building);
        var renderer = new Renderer();
        using var small = renderer.Render(map,Camera with { Zoom=16 },dpi);
        Assert.Empty(renderer.Labels);
        using var large = renderer.Render(map,Camera,dpi);
        var label = Assert.Single(renderer.Labels);
        Assert.Equal(2,label.Lines);
        Assert.Equal(11,label.Size);
        Assert.Equal(SKColor.Parse("#444444"),label.Color);
        Assert.Equal(0,renderer.MissingGlyphs);
        using var edge = renderer.Render(map,Camera.Pan(-250,0),dpi);
        Assert.True(Assert.Single(renderer.Labels).Bounds.Left < 0);
    }

    [Fact]
    public void RailwayStationLabelTakesPriorityOverTramStopAndHalt()
    {
        var map = Parse("""
            <node id="1" lon="0" lat="0"><tag k="railway" v="tram_stop"/><tag k="name" v="Tram Stop"/></node>
            <node id="2" lon="0" lat="0"><tag k="railway" v="halt"/><tag k="name" v="Rail Halt"/></node>
            <node id="3" lon="0" lat="0"><tag k="railway" v="station"/><tag k="name" v="Rail Station"/></node>
            """);
        var renderer = new Renderer();
        using var tile = renderer.Render(map,Camera with { Zoom=16 });
        Assert.Equal("Rail Station",Assert.Single(renderer.Labels).Text);
    }

    [Fact]
    public void GermanTramStopNameWrapsWithoutSplittingStrasse()
    {
        var map = Parse("""
            <node id="1" lon="0" lat="0"><tag k="railway" v="tram_stop"/>
              <tag k="name" v="S+U Alexanderplatz/Dircksenstraße"/></node>
            """);
        var renderer = new Renderer();
        using var tile = renderer.Render(map,Camera with { Zoom=16 });
        Assert.Equal(2,Assert.Single(renderer.Labels).Lines);
    }

    [Fact]
    public void ReversedRoadReadsInSameDirection()
    {
        const string line = """
            <node id="1" lon="-.0009" lat="-.0008"/><node id="2" lon=".0009" lat=".0008"/>
            <way id="7"><nd ref="1"/><nd ref="2"/><tag k="highway" v="primary"/><tag k="name" v="光谷大道"/></way>
            """;
        var reverse = line.Replace("<nd ref=\"1\"/><nd ref=\"2\"/>","<nd ref=\"2\"/><nd ref=\"1\"/>");
        var renderer = new Renderer();
        using var forward = renderer.Render(Parse(line),Camera);
        var label = Assert.Single(renderer.Labels);
        Assert.True(label.AlongRoad && label.Bounds.Height > 30);
        using var backward = renderer.Render(Parse(reverse),Camera);
        Assert.Equal(label,Assert.Single(renderer.Labels));
        // Compare the visible black glyphs independently of road antialiasing.
        Assert.Equal(forward.Pixels.Select(p => p.Red < 120),backward.Pixels.Select(p => p.Red < 120));
    }

    [Fact]
    public void SharpCornerRejectsLabel()
    {
        var map = Parse("""
            <node id="1" lon="-.00028" lat="0"/><node id="2" lon="0" lat="0"/>
            <node id="3" lon="0" lat=".00028"/>
            <way id="8"><nd ref="1"/><nd ref="2"/><nd ref="3"/>
              <tag k="name" v="光谷大道"/><tag k="highway" v="primary"/></way>
            """);
        var renderer = new Renderer();
        using var image = renderer.Render(map,Camera);
        Assert.Empty(renderer.Labels);
    }

    [Fact]
    public void TwoShortWaysJoinAcrossReversedEndpoint()
    {
        var map = Parse("""
            <node id="1" lon="-.00035" lat="0"/><node id="2" lon="0" lat="0"/>
            <node id="3" lon=".00035" lat="0"/>
            <way id="1"><nd ref="1"/><nd ref="2"/><tag k="name" v="珞狮路"/><tag k="highway" v="trunk"/></way>
            <way id="2"><nd ref="3"/><nd ref="2"/><tag k="name" v="珞狮路"/><tag k="highway" v="trunk"/></way>
            """);
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera);
        Assert.Equal("珞狮路",Assert.Single(renderer.Labels).Text);
    }

    [Fact]
    public void OppositeBusStopsKeepBothNames()
    {
        var map = Parse("""
            <node id="1" lon="0" lat="0"><tag k="highway" v="bus_stop"/><tag k="name" v="珞狮路黄家湾"/></node>
            <node id="2" lon=".0004356" lat="0"><tag k="highway" v="bus_stop"/><tag k="name" v="珞狮路黄家湾"/></node>
            """);
        var renderer = new Renderer();
        using var small = renderer.Render(map,Camera with {Zoom=16});
        Assert.Empty(renderer.Labels);
        using var frame = renderer.Render(map,Camera);
        Assert.Equal(2,renderer.Labels.Count);
        Assert.All(renderer.Labels,l => Assert.Equal(2,l.Lines));
        Assert.False(renderer.Labels[0].Bounds.IntersectsWith(renderer.Labels[1].Bounds));
    }

    [Fact]
    public void RoundaboutDefaultsToForwardUnlessExplicitlyOverridden()
    {
        var renderer = new Renderer();
        SKColor[] Pixels(string value,int zoom = 17)
        {
            var map = Parse($"""
                <node id="1" lon="-.0006" lat="0"/><node id="2" lon=".0006" lat="0"/>
                <way id="3"><nd ref="1"/><nd ref="2"/><tag k="highway" v="primary"/>
                  <tag k="junction" v="roundabout"/>{value}</way>
                """);
            using var image = renderer.Render(map,Camera with {Zoom=zoom},attribution:false);
            return image.Pixels;
        }
        const string no = "<tag k='oneway' v='no'/>";
        var forward = Pixels("");
        Assert.Equal(forward,Pixels("<tag k='oneway' v='yes'/>"));
        Assert.NotEqual(forward,Pixels(no));
        Assert.NotEqual(forward,Pixels("<tag k='oneway' v='-1'/>"));
        Assert.Equal(Pixels("",15),Pixels(no,15));
    }
}
