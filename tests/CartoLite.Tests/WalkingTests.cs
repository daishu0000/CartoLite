using System.Text;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using Xunit;

public class WalkingTests
{
    [Theory]
    [InlineData("corridor", "#f2efe9")]
    [InlineData("living_street", "#ededed")]
    [InlineData("residential", "#ffffff")]
    public void OutdoorRoadFillFollowsTheHighwayType(string highway, string color)
    {
        var xml = $"""
            <osm version="0.6">
              <node id="1" lon="-.004" lat="0"/><node id="2" lon=".004" lat="0"/>
              <node id="3" lon="0" lat=".001"/><node id="4" lon="0" lat=".002"/>
              <way id="1"><nd ref="1"/><nd ref="2"/><tag k="highway" v="{highway}"/></way>
              <way id="2"><nd ref="3"/><nd ref="4"/><tag k="highway" v="residential"/></way>
            </osm>
            """;
        var map = Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        using var image = new Renderer().Render(map,new(Pt.Project(0,0),16,256,101),attribution:false);
        Assert.Equal(SKColor.Parse(color),image.GetPixel(128,50));
    }

    [Fact]
    public void PlazaFillCoversPedestrianCasingWithinItsBoundary()
    {
        const string xml = """
            <osm version="0.6">
              <node id="1" lon="-.00025" lat="-.00025"/><node id="2" lon=".00025" lat="-.00025"/>
              <node id="3" lon=".00025" lat=".00025"/><node id="4" lon="-.00025" lat=".00025"/>
              <node id="5" lon="-.001" lat="0"/><node id="6" lon=".001" lat="0"/>
              <node id="7" lon=".0001" lat=".0001"><tag k="natural" v="tree"/></node>
              <way id="1"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="1"/>
                <tag k="highway" v="pedestrian"/><tag k="area" v="yes"/></way>
              <way id="2"><nd ref="5"/><nd ref="6"/><tag k="highway" v="pedestrian"/></way>
            </osm>
            """;
        var map = Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        using var image = new Renderer().Render(map,new(Pt.Project(0,0),18,256,256),attribution:false);
        var fill = SKColor.Parse("#dddde8");
        Assert.True(image.GetPixel(81,100).Red < fill.Red);
        Assert.All(Enumerable.Range(120,16),y => Assert.InRange(image.GetPixel(128,y).Red,fill.Red-1,fill.Red));
        Assert.Contains(Enumerable.Range(120,16),y => image.GetPixel(32,y).Red < fill.Red-10);
        var tree = image.GetPixel(146,109);
        Assert.True(tree.Green > tree.Red && tree.Green > tree.Blue);
    }

    static bool[] Scan(string kind, string surface, int zoom = 17, string extraTags = "", int row = 50,
        string key = "highway", int greenThreshold = 200)
    {
        var xml = $"""
            <osm version="0.6">
              <node id="1" lon="-.004" lat="0"/><node id="2" lon=".004" lat="0"/>
              <way id="1"><nd ref="1"/><nd ref="2"/><tag k="{key}" v="{kind}"/>
                <tag k="surface" v="{surface}"/>{extraTags}</way>
            </osm>
            """;
        var map = Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        using var image = new Renderer().Render(map,new(Pt.Project(0,0),zoom,256,101));
        return Enumerable.Range(0,256).Select(x => image.GetPixel(x,row).Green < greenThreshold).ToArray();
    }

    [Theory]
    [InlineData("footway","",10)]
    [InlineData("footway","asphalt",6)]
    [InlineData("path","gravel",5)]
    [InlineData("steps","",3)]
    [InlineData("cycleway","",10)]
    [InlineData("cycleway","asphalt",6)]
    [InlineData("cycleway","gravel",5)]
    public void DashPeriod(string kind,string surface,int period)
    {
        var pixels = Scan(kind,surface);
        Assert.Contains(true,pixels);
        Assert.Contains(false,pixels);
        Assert.Equal(pixels[..^period],pixels[period..]);
    }

    [Fact]
    public void HiddenBeforeZoom14() => Assert.DoesNotContain(true,Scan("footway","",13));

    [Fact]
    public void ConstructionPedestrianUsesCartoDashLengths()
    {
        const string pedestrian = """<tag k="construction" v="pedestrian"/>""";
        Assert.DoesNotContain(true,Scan("construction","",13,pedestrian));
        foreach (var (zoom,period) in new[] { (15,10), (16,14), (18,14) })
        {
            var pixels = Scan("construction","",zoom,pedestrian)[64..192];
            Assert.Contains(true,pixels);
            Assert.Contains(false,pixels);
            Assert.Equal(pixels[..^period],pixels[period..]);
        }
    }

    [Fact]
    public void CyclewayVisibilityUsesBicycleAccess()
    {
        const string denied = """<tag k="bicycle" v="no"/>""";
        Assert.DoesNotContain(true,Scan("cycleway","",12));
        Assert.Contains(true,Scan("cycleway","",13));
        Assert.DoesNotContain(true,Scan("cycleway","",14,denied));
        Assert.Contains(true,Scan("cycleway","",15,denied));
    }

    [Fact]
    public void DesignatedBicyclePathUsesCyclewayStyle() =>
        Assert.Equal(Scan("cycleway","asphalt"),
            Scan("path","asphalt",extraTags: """<tag k="bicycle" v="designated"/>"""));

    [Theory]
    [InlineData("bridge", "boardwalk", 13, false)]
    [InlineData("bridge", "boardwalk", 14, true)]
    [InlineData("tunnel", "yes", 13, true)]
    [InlineData("covered", "yes", 13, true)]
    [InlineData("tunnel", "culvert", 13, false)]
    public void CyclewayStructureCasingStartsAtCartoZoom(string key, string value, int zoom, bool visible)
    {
        var tags = $"""<tag k="{key}" v="{value}"/>""";
        const string denied = """<tag k="bicycle" v="no"/>""";
        Assert.Equal(visible,Scan("cycleway","asphalt",zoom,tags,row: 48).Any(pixel => pixel));
        Assert.DoesNotContain(true,Scan("cycleway","asphalt",14,tags + denied,row: 48));
        if (visible) Assert.Contains(true,Scan("cycleway","asphalt",15,tags + denied,row: 48));
    }

    [Fact]
    public void CyclewayBridgeCasingIsSolidAndTunnelCasingRepeatsEverySixPixels()
    {
        var bridge = Scan("cycleway","asphalt",extraTags: """<tag k="bridge" v="yes"/>""",row: 48);
        Assert.DoesNotContain(false,bridge);
        var tunnel = Scan("cycleway","asphalt",extraTags: """<tag k="tunnel" v="yes"/>""",row: 48);
        Assert.Contains(true,tunnel);
        Assert.Contains(false,tunnel);
        Assert.Equal(tunnel[..^6],tunnel[6..]);
    }

    [Theory]
    [InlineData("footway",48)]
    [InlineData("path",48)]
    [InlineData("steps",47)]
    public void WalkingBridgeDrawsCasingAtCartoZoomAndHonorsAccess(string kind, int detailedRow)
    {
        const string bridge = """<tag k="bridge" v="boardwalk"/>""";
        const string restricted = """<tag k="foot" v="permit"/>""";
        Assert.DoesNotContain(true,Scan(kind,"asphalt",13,bridge,row: 48));
        Assert.Contains(true,Scan(kind,"asphalt",14,bridge,row: 48));
        Assert.DoesNotContain(true,Scan(kind,"asphalt",14,bridge + restricted,row: 48));
        Assert.Contains(true,Scan(kind,"asphalt",15,bridge + restricted,row: detailedRow));
    }

    [Fact]
    public void PedestrianStreetBridgeUsesBlackCasingAndPaintsAboveSurfaceRoad()
    {
        var bridge = Scan("pedestrian","asphalt",extraTags: """<tag k="bridge" v="yes"/>""",row: 44,greenThreshold: 150);
        Assert.DoesNotContain(false,bridge);
        Assert.DoesNotContain(true,Scan("pedestrian","asphalt",row: 44,greenThreshold: 150));
        const string xml = """
            <osm version="0.6">
              <node id="1" lon="-.004" lat="0"/><node id="2" lon=".004" lat="0"/>
              <node id="3" lon="0" lat="-.004"/><node id="4" lon="0" lat=".004"/>
              <way id="10"><nd ref="1"/><nd ref="2"/><tag k="highway" v="pedestrian"/>
                <tag k="bridge" v="yes"/><tag k="layer" v="0"/></way>
              <way id="11"><nd ref="3"/><nd ref="4"/><tag k="highway" v="motorway"/></way>
            </osm>
            """;
        var map = Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        using var frame = new Renderer().Render(map,new(Pt.Project(0,0),17,256,101));
        Assert.Equal(SKColor.Parse("#dddde8"),frame.GetPixel(128,50));
    }

    [Theory]
    [InlineData("trunk", "tunnel", "yes", 42)]
    [InlineData("residential", "covered", "yes", 44)]
    [InlineData("footway", "tunnel", "building_passage", 48)]
    [InlineData("steps", "tunnel", "yes", 47)]
    public void RoadTunnelCasingRepeatsEverySixPixels(string kind, string key, string value, int row)
    {
        var tags = $"""<tag k="{key}" v="{value}"/>""";
        var pixels = Scan(kind,"asphalt",extraTags: tags,row: row,greenThreshold: 220);
        Assert.Contains(true,pixels);
        Assert.Contains(false,pixels);
        Assert.Equal(pixels[..^6],pixels[6..]);
    }

    [Fact]
    public void SubwayTunnelRepeatsEveryEightPixels()
    {
        var pixels = Scan("subway","",extraTags: """<tag k="tunnel" v="yes"/>""",key: "railway");
        Assert.Contains(true,pixels);
        Assert.Contains(false,pixels);
        Assert.Equal(pixels[..^8],pixels[8..]);
    }

    [Theory]
    [InlineData("residential",16,"",6)]
    [InlineData("residential",17,"",12)]
    [InlineData("unclassified",19,"",17)]
    [InlineData("primary",17,"",18)]
    [InlineData("primary_link",17,"",12)]
    [InlineData("primary_link",14,"",4)]
    [InlineData("tertiary_link",15,"",7)]
    [InlineData("secondary_link",16,"",7)]
    [InlineData("motorway",22,"",33)]
    [InlineData("service",17,"",7)]
    [InlineData("service",15,"driveway",0)]
    [InlineData("service",16,"parking_aisle",2)]
    [InlineData("service",20,"drive-through",8.5)]
    [InlineData("yes",13,"",0)]
    [InlineData("yes",14,"",2)]
    [InlineData("yes",16,"",3.5)]
    public void StreetOuterWidth(string kind,int z,string service,double expected)
    {
        var xml = $"""
            <osm version="0.6">
              <node id="1" lon="-.004" lat="0"/><node id="2" lon=".004" lat="0"/>
              <way id="1"><nd ref="1"/><nd ref="2"/><tag k="highway" v="{kind}"/>
                <tag k="service" v="{service}"/></way>
            </osm>
            """;
        var map = Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        using var image = new Renderer().Render(map,new(Pt.Project(0,0),z,64,48),4,Layers.Roads,false);
        var background = image.GetPixel(128,0);
        Assert.Equal((int)(4*expected),Enumerable.Range(0,image.Height).Count(y => image.GetPixel(128,y) != background));
    }
}
