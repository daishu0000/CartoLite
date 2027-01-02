using System.Globalization;
using CartoLite.Core;
using SkiaSharp;

namespace CartoLite.Rendering;

public sealed partial class Renderer
{
    // Keep the four unmodified Carto fonts alive across frames. SKFont is per frame.
    static class Faces
    {
        static SKTypeface Load(string name) =>
            SKTypeface.FromFile(Path.Combine(AppContext.BaseDirectory,"fonts",name))
                ?? throw new InvalidDataException($"无法加载地图字体 {name}");
        public static readonly SKTypeface Latin = Load("NotoSans-Regular.ttf");
        public static readonly SKTypeface Cjk = Load("NotoSansCJKjp-Regular.otf");
        public static readonly SKTypeface LatinBold = Load("NotoSans-Bold.ttf");
        public static readonly SKTypeface CjkBold = Load("NotoSansCJKjp-Bold.otf");
    }

    readonly record struct Glyph(string Text, SKFont Font, float Width);
    readonly record struct Positioned(Glyph Glyph, float X, float Y, float Angle = 0);

    sealed class Layout(SKCanvas canvas, SKBitmap bitmap, View view, SKRect credit) : IDisposable
    {
        readonly SKRect screen = new(0,0,(float)view.Width,(float)view.Height);
        static SKPath Symbol(string name)
        {
            var svg = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory,"symbols",name));
            return SKPath.ParseSvgPathData(svg.Root!.Elements().Single().Attribute("d")!.Value);
        }
        static readonly SKPath Arrow = Symbol("oneway.svg");
        readonly List<SKRect> markers = [];
        public bool IconAt(Pt p, CartoPoi.Marker marker, out SKRect rect)
        {
            var art = Artwork.Load(marker.Symbol);
            float width = marker.Width > 0 ? marker.Width :
                marker.Height > 0 ? art.Width * marker.Height / art.Height : art.Width;
            float height = marker.Height > 0 ? marker.Height : art.Height * width / art.Width;
            float cx = (float)p.X + marker.OffsetX, cy = (float)p.Y + marker.OffsetY;
            float left = cx-width/2, top = cy-height/2;
            rect = new(left-1,top-1,left+width+1,top+height+1);
            if (!ReserveMarker(rect,marker.AllowOverlap,marker.IgnorePlacement)) return false;

            canvas.Save();
            canvas.Translate(left,top);
            canvas.Scale(width/art.Width,height/art.Height);
            SKColor WithOpacity(SKColor color) => color.WithAlpha((byte)Math.Round(color.Alpha*marker.Opacity));
            foreach (var part in art.Parts)
            {
                if (part.Fill is SKColor fill)
                {
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = WithOpacity(marker.Color ?? fill);
                    canvas.DrawPath(part.Path,paint);
                }
                if (part.Stroke is SKColor stroke)
                {
                    float previousWidth = paint.StrokeWidth;
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = part.StrokeWidth;
                    paint.Color = WithOpacity(stroke);
                    canvas.DrawPath(part.Path,paint);
                    paint.StrokeWidth = previousWidth;
                }
            }
            canvas.Restore();
            if (marker.LineColor is SKColor outline && marker.LineWidth > 0)
            {
                float previousWidth = paint.StrokeWidth;
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = marker.LineWidth;
                paint.Color = WithOpacity(outline);
                canvas.DrawOval(cx,cy,width/2,height/2,paint);
                paint.StrokeWidth = previousWidth;
            }
            return true;
        }

        bool ReserveMarker(SKRect rect, bool allowOverlap = false, bool ignorePlacement = false)
        {
            if (!screen.IntersectsWith(rect) || credit.IntersectsWith(rect) ||
                (!allowOverlap && (markers.Any(m => m.IntersectsWith(rect)) ||
                    Placed.Any(l => l.Bounds.IntersectsWith(rect))))) return false;
            if (!ignorePlacement) markers.Add(rect);
            return true;
        }

        // Reject a covered carriageway at a flyover when another road fill is
        // visible at its center. Read the current CPU bitmap in physical pixels.
        public bool ShowsRoad(double x, double y, SKColor fill)
        {
            if (x < 0 || y < 0 || x >= view.Width || y >= view.Height) return true;
            var pixel = bitmap.GetPixel((int)(x*bitmap.Width/view.Width),(int)(y*bitmap.Height/view.Height));
            return Math.Abs(pixel.Red-fill.Red)+Math.Abs(pixel.Green-fill.Green)+Math.Abs(pixel.Blue-fill.Blue) < 45;
        }
        public bool Direction(Pt point, float angle, SKColor color, bool trail) => Marker(point,Arrow,6,2.5f,angle,color,trail);
        bool Marker(Pt point, SKPath path, float x, float y, float angle, SKColor color, bool trail)
        {
            float cx = (float)point.X, cy = (float)point.Y;
            float dx = angle == 0 ? x+1 : 7, dy = angle == 0 ? y+1 : 7;
            var rect = new SKRect(cx-dx,cy-dy,cx+dx,cy+dy);
            if (!ReserveMarker(rect)) return false;
            paint.Style = SKPaintStyle.Fill;
            paint.Color = color;
            canvas.Save();
            canvas.Translate(cx,cy);
            canvas.RotateRadians(angle);
            canvas.Translate(-x,-y);
            if (trail)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 3;
                paint.Color = new SKColor(255,255,255,153);
                canvas.DrawPath(path,paint);
                paint.StrokeWidth = 2;
                paint.Style = SKPaintStyle.Fill;
                paint.Color = color;
            }
            canvas.DrawPath(path,paint);
            canvas.Restore();
            return true;
        }
        readonly Dictionary<(SKTypeface,int,bool),SKFont> fonts = new();
        readonly SKPaint paint = new() { IsAntialias = true, StrokeJoin = SKStrokeJoin.Round, StrokeWidth = 2 };
        public List<Label> Placed { get; } = [];
        public int Missing { get; private set; }

        SKFont Font(SKTypeface face, int size, bool oblique)
        {
            if (!fonts.TryGetValue((face,size,oblique),out var font))
                fonts[(face,size,oblique)] = font = new SKFont(face,size) {
                    SkewX = oblique ? -.2f : 0,
                    Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None, Edging = SKFontEdging.Antialias
                };
            return font;
        }

        public List<Glyph> Measure(string text, int size, bool bold = false, bool oblique = false)
        {
            var latin = Font(bold ? Faces.LatinBold : Faces.Latin,size,oblique);
            var cjk = Font(bold ? Faces.CjkBold : Faces.Cjk,size,false);
            var result = new List<Glyph>();
            var elements = StringInfo.GetTextElementEnumerator(text);
            while (elements.MoveNext())
            {
                var s = elements.GetTextElement();
                var font = latin.ContainsGlyphs(s) ? latin : cjk;
                if (!font.ContainsGlyphs(s)) { Missing++; return []; }
                result.Add(new(s,font,font.MeasureText(s)));
            }
            return result;
        }

        // Chinese breaks are allowed between ideographs. Keep numbers, Latin words
        // and closing punctuation together, preferring balanced lines over orphans.
        static List<List<Glyph>> Wrap(List<Glyph> glyphs, int width, bool compact)
        {
            static bool Word(string s) => CharUnicodeInfo.GetUnicodeCategory(s,0) is
                UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or
                UnicodeCategory.TitlecaseLetter or UnicodeCategory.DecimalDigitNumber;
            var lines = new List<List<Glyph>>();
            float remaining = glyphs.Sum(g => g.Width);
            int start = 0;
            while (start < glyphs.Count)
            {
                int count = Math.Max(1,(int)Math.Ceiling(remaining/(width + .85f*glyphs[0].Font.Size)));
                bool fixedWrap = compact || width == 2*glyphs[0].Font.Size;
                float target = remaining/count;
                float used = 0;
                int end = start;
                do
                {
                    used += glyphs[end++].Width;
                    if (end == glyphs.Count || (!fixedWrap && count == 1)) continue;
                    var prev = glyphs[end-1].Text;
                    var next = glyphs[end].Text;
                    if ((Word(prev) && Word(next)) || "（【《(".Contains(prev) || "，。】》）)、/".Contains(next)) continue;
                    if (fixedWrap ? used > width+.01f : used >= target - .45f*glyphs[end].Width) break;
                } while (end < glyphs.Count);
                var line = glyphs.GetRange(start,end-start);
                while (line.Count > 0 && line[^1].Text == " ") line.RemoveAt(line.Count-1);
                if (line.Count > 0) lines.Add(line);
                remaining -= used;
                start = end;
                while (start < glyphs.Count && glyphs[start].Text == " ") remaining -= glyphs[start++].Width;
            }
            return lines;
        }

        public void Place(string text, Pt anchor, TypeStyle style)
        {
            if (anchor.X < -150 || anchor.Y < -150 || anchor.X > view.Width+150 || anchor.Y > view.Height+150) return;
            int wrapWidth = style.WrapWidth ?? style.Size*style.WrapEm;
            var lines = new List<List<Glyph>>();
            foreach (var line in text.Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                var glyphs = Measure(line,style.Size,style.Bold,style.Oblique);
                if (glyphs.Count == 0) return;
                if (style.KeepShortNamesTogether && glyphs.Sum(g => g.Width) <= 2*wrapWidth)
                    lines.Add(glyphs);
                else
                    lines.AddRange(Wrap(glyphs,wrapWidth,style.Offset > 0));
            }
            if (lines.Count == 0) return;
            float step = style.Size*1.24f + style.LineSpacing - (style.BusStop ? 1.5f : 0);
            float y = (float)anchor.Y + (style.Offset == 0 ? -(lines.Count-1)*step/2 : style.Offset + style.Size/2f);
            var positions = new List<Positioned>();
            foreach (var line in lines)
            {
                float x = (float)anchor.X - line.Sum(g => g.Width)/2;
                foreach (var glyph in line)
                {
                    positions.Add(new(glyph,x+glyph.Width/2,y));
                    x += glyph.Width;
                }
                y += step;
            }
            var halo = style.HaloRadius > 0 ? new SKColor(255,255,255,153) : SKColors.Transparent;
            TryDraw(text,positions,SKColor.Parse(style.Ink),halo,lines.Count,padding: style.BusStop ? 0 : style.Margin,
                opacity: style.Opacity ?? (style.BusStop ? (byte)205 : style.Size <= 11 && !style.Bold ? (byte)220 : (byte)255),
                haloRadius:style.HaloRadius);
        }

        public bool TryDraw(string text, List<Positioned> run, SKColor ink, SKColor halo, int lines, float repeat = 0,
            float padding = 1.5f, byte opacity = 255, float haloRadius = 1, bool alongRoad = true)
        {
            float size = run[0].Glyph.Font.Size;
            var bounds = new SKRect(float.MaxValue,float.MaxValue,float.MinValue,float.MinValue);
            foreach (var p in run)
            {
                float c = Math.Abs(MathF.Cos(p.Angle)), s = Math.Abs(MathF.Sin(p.Angle));
                float dx = (c*p.Glyph.Width+s*size)/2+padding, dy = (s*p.Glyph.Width+c*size)/2+padding;
                bounds.Left = Math.Min(bounds.Left,p.X-dx);
                bounds.Right = Math.Max(bounds.Right,p.X+dx);
                bounds.Top = Math.Min(bounds.Top,p.Y-dy);
                bounds.Bottom = Math.Max(bounds.Bottom,p.Y+dy);
            }
            if (!screen.IntersectsWith(bounds) || credit.IntersectsWith(bounds) ||
                markers.Any(m => m.IntersectsWith(bounds))) return false;
            foreach (var other in Placed)
            {
                if (bounds.IntersectsWith(other.Bounds)) return false;
                if (other.Text == text && double.Hypot(bounds.MidX-other.Bounds.MidX,
                    bounds.MidY-other.Bounds.MidY) < repeat) return false;
            }
            // Small point labels rasterize darker than Carto. Keep road ink and halos at full strength.
            var fill = ink.WithAlpha((byte)((ink.Alpha*opacity+127)/255));
            // Paint every outline first so adjoining halos never obscure a glyph.
            paint.StrokeWidth = 2*haloRadius;
            foreach (var pass in new[]{SKPaintStyle.Stroke,SKPaintStyle.Fill})
            {
                if (pass == SKPaintStyle.Stroke && halo.Alpha == 0) continue;
                paint.Style = pass;
                paint.Color = pass == SKPaintStyle.Stroke ? halo : fill;
                foreach (var p in run)
                {
                    canvas.Save();
                    canvas.Translate(p.X,p.Y);
                    if (p.Angle != 0) canvas.RotateRadians(p.Angle);
                    canvas.DrawText(p.Glyph.Text,-p.Glyph.Width/2,size*.37f,SKTextAlign.Left,p.Glyph.Font,paint);
                    canvas.Restore();
                }
            }
            paint.StrokeWidth = 2;
            Placed.Add(new(text,bounds,size,ink,lines,alongRoad && lines == 0));
            return true;
        }

        public void Dispose()
        {
            paint.Dispose();
            foreach (var font in fonts.Values) font.Dispose();
        }
    }
}
