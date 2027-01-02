using SkiaSharp;

namespace CartoLite.Rendering;

public static class PngFile
{
    public static void Write(SKBitmap bitmap, string destination)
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
}
