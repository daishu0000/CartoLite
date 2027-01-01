using System.Globalization;
using System.Xml;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;

const int maxPixels = 64_000_000;
const string usage = """
    cartolite-cli --version

    cartolite-cli render <input.osm> --bbox <west,south,east,north> --width <px> --height <px> --output <file.png>

    cartolite-cli tiles <input.osm> --min-zoom <0..22> --max-zoom <0..22> --output <directory> [--bbox <west,south,east,north>] [--resume] [--dry-run]

    tiles writes 256px XYZ PNGs. Default bounds come from the map.
    Use an empty directory or --resume to skip existing tiles. --dry-run only counts.
    Press Ctrl+C to cancel. Display the attribution from attribution.txt on your map.

    render: Bounds use WGS84 degrees. The full bounds are rendered without stretching.
    If the aspect ratios differ, transparent margins fill the remaining pixels.
    The output directory must exist. Existing output files are kept.
    """;

if (args is ["--version"])
{
    Console.WriteLine($"CartoLite v{CartoLiteVersion.Value}");
    return 0;
}

if (args.Length == 0 || args is ["--help" or "-h"] || args is ["render" or "tiles", "--help" or "-h"])
{
    Console.WriteLine(usage);
    return 0;
}

if (args[0] == "tiles")
    return await Tiles.Run(args,usage,WritePng);

if (!TryParse(args,out var input,out var output,out var region,out int width,out int height))
{
    Console.Error.WriteLine($"Invalid arguments. Use an .osm input, WGS84 bounds in west,south,east,north order, and positive PNG dimensions up to {maxPixels:N0} pixels.");
    Console.Error.WriteLine(usage);
    return 2;
}

var bounds = region.Bounds;
double spanX = bounds.Right-bounds.Left, spanY = bounds.Bottom-bounds.Top;
double scale = Math.Min(width/spanX,height/spanY);
double mapWidth = spanX*scale, mapHeight = spanY*scale;
if (!double.IsFinite(scale) || mapWidth < 1 || mapHeight < 1)
{
    Console.Error.WriteLine("The bounds cannot be represented at the requested dimensions.");
    return 2;
}

try
{
    var destination = Path.GetFullPath(output);
    if (File.Exists(destination)) throw new IOException($"Output file already exists: {destination}");
    var map = await Osm.LoadAsync(input,null,CancellationToken.None);
    var center = new Pt((bounds.Left+bounds.Right)/2,(bounds.Top+bounds.Bottom)/2);
    var view = new View(center,Math.Log2(scale)-8,mapWidth,mapHeight);
    using var rendered = new Renderer().Render(map,view);
    if (rendered.Width == width && rendered.Height == height)
        WritePng(rendered,destination);
    else
    {
        using var image = new SKBitmap(width,height,SKColorType.Bgra8888,SKAlphaType.Premul);
        using (var canvas = new SKCanvas(image))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(rendered,(width-rendered.Width)/2,(height-rendered.Height)/2);
        }
        WritePng(image,destination);
    }
    Console.WriteLine(destination);
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or ArgumentException)
{
    Console.Error.WriteLine($"Render failed: {ex.Message}");
    return 1;
}

static bool TryParse(string[] args, out string input, out string output, out Region region, out int width, out int height)
{
    input = output = "";
    region = default;
    width = height = 0;
    if (args.Length != 10 || args[0] != "render") return false;
    input = args[1];
    var options = new Dictionary<string,string>(StringComparer.Ordinal);
    for (int i = 2; i < args.Length; i += 2)
        if (!options.TryAdd(args[i],args[i+1])) return false;

    if (!options.TryGetValue("--output",out var destination) ||
        !".png".Equals(Path.GetExtension(destination),StringComparison.OrdinalIgnoreCase) ||
        !".osm".Equals(Path.GetExtension(input),StringComparison.OrdinalIgnoreCase)) return false;
    output = destination;
    return options.TryGetValue("--bbox",out var bbox) && Region.TryParse(bbox,out region) &&
        int.TryParse(options.GetValueOrDefault("--width"),NumberStyles.None,CultureInfo.InvariantCulture,out width) &&
        int.TryParse(options.GetValueOrDefault("--height"),NumberStyles.None,CultureInfo.InvariantCulture,out height) &&
        width > 0 && height > 0 && (long)width*height <= maxPixels;
}

static void WritePng(SKBitmap bitmap, string destination)
{
    var temporary = Path.Combine(Path.GetDirectoryName(destination)!,Path.GetRandomFileName());
    var stream = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write);
    try
    {
        using (stream) Renderer.Export(bitmap,stream);
        File.Move(temporary,destination);
    }
    finally { File.Delete(temporary); }
}
