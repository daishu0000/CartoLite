using System.Text;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using Xunit;

public class M2Tests
{
    const string Courtyard = """
        <osm version="0.6">
          <relation id="90">
            <member type="way" ref="10" role="outer"/>
            <member type="way" ref="12" role="inner"/>
            <member type="way" ref="11" role="outer"/>
            <tag k="type" v="multipolygon"/><tag k="building" v="yes"/>
            <tag k="name" v="School"/><tag k="name:zh" v="教学楼"/>
          </relation>
          <way id="10"><nd ref="1"/><nd ref="2"/><nd ref="3"/><tag k="highway" v="path"/></way>
          <way id="11"><nd ref="1"/><nd ref="4"/><nd ref="3"/></way>
          <way id="12"><nd ref="5"/><nd ref="6"/><nd ref="7"/><nd ref="8"/><nd ref="5"/></way>
          <node id="1" lat="0" lon="0"/><node id="2" lat="0" lon=".004"/>
          <node id="3" lat=".004" lon=".004"/><node id="4" lat=".004" lon="0"/>
          <node id="5" lat=".001" lon=".001"/><node id="6" lat=".001" lon=".003"/>
          <node id="7" lat=".003" lon=".003"/><node id="8" lat=".003" lon=".001"/>
        </osm>
        """;

    static Map Read(string xml) => Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    static readonly View Camera = new(Pt.Project(.002,.002),17,512,512);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BridgeDeckRendersAboveWaterAndBelowRoads(bool relation)
    {
        var bridgeTag = """<tag k="man_made" v="bridge"/>""";
        var deckTags = relation ? "" : bridgeTag;
        var deckRelation = relation
            ? $"""<relation id="20"><member type="way" ref="11" role="outer"/><tag k="type" v="multipolygon"/>{bridgeTag}</relation>"""
            : "";
        var map = Read($"""
            <osm version="0.6">
              <node id="1" lon="-.02" lat="-.02"/><node id="2" lon=".02" lat="-.02"/>
              <node id="3" lon=".02" lat=".02"/><node id="4" lon="-.02" lat=".02"/>
              <node id="5" lon="-.02" lat="0"/><node id="6" lon=".02" lat="0"/>
              <way id="10"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/><tag k="natural" v="water"/></way>
              <way id="11"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>{deckTags}</way>
              <way id="12"><nd ref="5"/><nd ref="6"/><tag k="highway" v="residential"/><tag k="bridge" v="yes"/></way>
              {deckRelation}
            </osm>
            """);
        var deck = Assert.Single(map.Query(new(0,0),new(1,1)),f => f.Kind == "bridge");
        Assert.Equal(relation,deck.FromRelation);

        var view = new View(Pt.Project(0,0),12,256,256);
        var renderer = new Renderer();
        var water = SKColor.Parse("#aad3df");
        using var early = renderer.Render(map,view with { Zoom = 11.99 });
        Assert.Equal(water,early.GetPixel(128,100));
        using var frame = renderer.Render(map,view);
        Assert.Equal(SKColor.Parse("#b8b8b8"),frame.GetPixel(128,100));
        using var road = renderer.Render(map,view with { Zoom = 17 });
        Assert.Equal(SKColors.White,road.GetPixel(128,128));
        using var withoutRoads = renderer.Render(map,view,layers: Layers.Water);
        Assert.Equal(water,withoutRoads.GetPixel(128,100));
    }

    [Fact]
    public void ReversedSegmentsLeaveRealHole()
    {
        var map = Read(Courtyard);
        Assert.Empty(map.InvalidRelations);
        var all = map.Query(new(0,0),new(1,1)).ToArray();
        Assert.Contains(all,f => f.Kind=="path");
        var building = Assert.Single(all,f => f.FromRelation);
        Assert.Single(building.Holes);
        Assert.Equal("School",building.Name);
        var anchor = building.Anchor!.Value.Degrees();
        Assert.True(anchor.X < .001 || anchor.X > .003 || anchor.Y < .001 || anchor.Y > .003);
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera,1,Layers.Buildings);
        Assert.Equal(SKColor.Parse("#f2efe9"),frame.GetPixel(256,256));
        Assert.Equal(SKColor.Parse("#d9d0c9"),frame.GetPixel(115,256));
        using var labeled = renderer.Render(map,Camera);
        Assert.Equal("School",Assert.Single(renderer.Labels).Text);
    }

    [Theory]
    [InlineData("銀座駅","银座站","銀座駅")]
    [InlineData(null,"银座站","银座站")]
    [InlineData(" ","银座站","银座站")]
    [InlineData("銀座駅",null,"銀座駅")]
    public void NamePrefersLocalNameOverChinese(string? name,string? chinese,string expected)
    {
        var tags = new Dictionary<string,string>();
        if (name != null) tags["name"] = name;
        if (chinese != null) tags["name:zh"] = chinese;
        Assert.Equal(expected,new Feature(1,"point",0,[new(0,0)],tags).Name);
    }

    [Fact]
    public void IncompleteRelationDoesNotHideIndependentLine()
    {
        var map = Read(Courtyard.Replace("ref=\"11\"","ref=\"99\""));
        Assert.Contains("99",Assert.Single(map.InvalidRelations));
        Assert.Equal("path",Assert.Single(map.Query(new(0,0),new(1,1))).Kind);
    }

    [Fact]
    public void MemberAreaDrawnOnlyOnce()
    {
        var xml = Courtyard.Replace("<nd ref=\"3\"/><tag k=\"highway\"",
            "<nd ref=\"3\"/><nd ref=\"4\"/><nd ref=\"1\"/><tag k=\"building\" v=\"yes\"/><tag k=\"highway\"")
            .Replace("<member type=\"way\" ref=\"11\" role=\"outer\"/>","");
        var map = Read(xml);
        var all = map.Query(new(0,0),new(1,1)).ToArray();
        Assert.Single(all,f => f.Kind=="building");
        Assert.Contains(all,f => f.Kind=="path");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void LayerChangesReachPng(double dpi)
    {
        var map = Read(Courtyard);
        var renderer = new Renderer();
        using var full = renderer.Render(map,Camera,dpi);
        Assert.Single(renderer.Labels);
        using var hidden = renderer.Render(map,Camera,dpi,Layers.All & ~Layers.Buildings);
        Assert.Empty(renderer.Labels);
        using var output = new MemoryStream();
        Renderer.Export(hidden,output);
        using var decoded = SKBitmap.Decode(output.ToArray());
        Assert.True(hidden.GetPixelSpan().SequenceEqual(decoded.GetPixelSpan()));
        Assert.False(full.GetPixelSpan().SequenceEqual(decoded.GetPixelSpan()));
        using var restored = renderer.Render(map,Camera,dpi);
        Assert.True(full.GetPixelSpan().SequenceEqual(restored.GetPixelSpan()));
    }

    [Fact]
    public void CollisionPrefersPlaceOverShop()
    {
        var map = Read("""
            <osm version="0.6">
              <node id="1" lat=".002" lon=".002"><tag k="name" v="商店"/></node>
              <node id="2" lat=".002" lon=".002"><tag k="name" v="社区"/><tag k="place" v="neighbourhood"/></node>
            </osm>
            """);
        var renderer = new Renderer();
        using var frame = renderer.Render(map,Camera);
        Assert.Equal("社区",Assert.Single(renderer.Labels).Text);
        Assert.Equal(0,renderer.MissingGlyphs);
    }
}
