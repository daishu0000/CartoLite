using CartoLite.Tiles;
using CartoLite.Core;
using System.Globalization;

internal static class Tiles
{
    public static async Task<int> Run(string[] args, string usage)
    {
        int Invalid()
        {
            Console.Error.WriteLine("Invalid tile arguments.\n"+usage);
            return 2;
        }
        if (args.Length < 2 || !args[1].EndsWith(".osm",StringComparison.OrdinalIgnoreCase)) return Invalid();
        var options = new Dictionary<string,string>();
        for (int i=2; i<args.Length; i++)
        {
            string key = args[i];
            if (key is "--resume" or "--dry-run")
            {
                if (!options.TryAdd(key,"")) return Invalid();
            }
            else if (key is not ("--min-zoom" or "--max-zoom" or "--output" or "--bbox") ||
                ++i >= args.Length || args[i].StartsWith("--") || !options.TryAdd(key,args[i])) return Invalid();
        }
        bool Zoom(string key,out int z) => int.TryParse(options.GetValueOrDefault(key),
            NumberStyles.None,CultureInfo.InvariantCulture,out z) && z <= TileGenerator.MaximumZoom;
        if (!Zoom("--min-zoom",out int min) || !Zoom("--max-zoom",out int max) || min > max ||
            !options.TryGetValue("--output",out var output) || string.IsNullOrWhiteSpace(output)) return Invalid();
        Box? bounds = null;
        if (options.TryGetValue("--bbox",out var bbox))
        {
            if (!Region.TryParse(bbox,out var region)) return Invalid();
            bounds = region.Bounds;
        }

        using var cancel = new CancellationTokenSource();
        void Stop(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; cancel.Cancel(); }
        Console.CancelKeyPress += Stop;
        try
        {
            await TileGenerator.GenerateAsync(args[1], output, min, max, bounds,
                options.ContainsKey("--dry-run"), options.ContainsKey("--resume"),
                onPlan: ranges =>
                {
                    foreach (var range in ranges)
                        Console.WriteLine($"z{range.Zoom}: x={range.Left}..{range.Right} y={range.Top}..{range.Bottom} ({range.Count})");
                    Console.WriteLine($"Total: {ranges.Sum(range => range.Count)} tiles");
                },
                onProgress: progress => Console.Error.WriteLine(
                    $"{progress.Written + progress.Skipped}/{progress.Total} tiles, written {progress.Written}, skipped {progress.Skipped}"),
                token: cancel.Token);
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled. Run again with --resume to continue.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Tile generation failed: {ex.Message}");
            return 1;
        }
        finally { Console.CancelKeyPress -= Stop; }
    }
}
