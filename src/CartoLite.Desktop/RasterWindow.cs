using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CartoLite.Core;
using CartoLite.Tiles;

namespace CartoLite.Desktop;

internal sealed class RasterWindow : Window
{
    readonly RasterTiles tiles;
    readonly Canvas surface = new() { Background = Brushes.Gainsboro, ClipToBounds = true };
    readonly TextBlock state = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Dictionary<(int Z, int X, int Y), Image> images = new();
    View view;
    IPointer? pointer;
    Point last;
    bool queued;
    bool closed;

    public RasterWindow(RasterTiles tiles)
    {
        this.tiles = tiles;
        Title = "CartoLite · 离线瓦片";
        Width = 900;
        Height = 620;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var fit = new Button { Content = "适应瓦片范围" };
        fit.Click += (_, _) => Fit();
        var footer = new DockPanel { Background = Brushes.White };
        var credit = new TextBlock
        {
            Text = "© OpenStreetMap contributors · openstreetmap.org/copyright",
            Margin = new Thickness(8), Foreground = Brushes.Black
        };
        DockPanel.SetDock(credit, Dock.Right);
        footer.Children.Add(credit);
        footer.Children.Add(new TextBlock { Text = "拖动平移 · 滚轮缩放", Margin = new Thickness(8),
            Foreground = Brushes.Black });
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8), Spacing = 10,
            Children = { fit, state } };
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Children = { toolbar, footer, surface } };
        surface.SizeChanged += (_, _) =>
        {
            if (view.Width == 0) Fit();
            else
            {
                view = view with { Width = surface.Bounds.Width, Height = surface.Bounds.Height };
                QueueRender();
            }
        };
        surface.PointerPressed += (_, e) =>
        {
            if (pointer is not null || !e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed) return;
            last = e.GetPosition(surface);
            pointer = e.Pointer;
            pointer.Capture(surface);
        };
        surface.PointerMoved += (_, e) =>
        {
            if (e.Pointer != pointer) return;
            var point = e.GetPosition(surface);
            view = view.Pan(point.X - last.X, point.Y - last.Y);
            last = point;
            QueueRender();
        };
        surface.PointerReleased += (_, e) =>
        {
            if (pointer == e.Pointer) e.Pointer.Capture(null);
        };
        surface.PointerCaptureLost += (_, _) => pointer = null;
        surface.PointerWheelChanged += (_, e) =>
        {
            var point = e.GetPosition(surface);
            double zoom = Math.Clamp(view.Zoom + e.Delta.Y * .5, tiles.Zooms[0], TileGenerator.MaximumZoom);
            view = view.ZoomAt(point.X, point.Y, zoom - view.Zoom);
            QueueRender();
            e.Handled = true;
        };
        Closed += (_, _) =>
        {
            closed = true;
            foreach (var key in images.Keys.ToArray()) Remove(key);
        };
    }

    void Fit()
    {
        if (surface.Bounds.Width < 1 || surface.Bounds.Height < 1) return;
        view = View.Fit(tiles.Bounds, surface.Bounds.Width, surface.Bounds.Height);
        view = view with { Zoom = Math.Clamp(view.Zoom, tiles.Zooms[0], TileGenerator.MaximumZoom) };
        QueueRender();
    }

    void QueueRender()
    {
        if (queued) return;
        queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            queued = false;
            if (!closed) Present();
        }, DispatcherPriority.Background);
    }

    void Present()
    {
        int z = tiles.Zooms[0];
        foreach (int available in tiles.Zooms)
        {
            if (available > view.Zoom) break;
            z = available;
        }

        var a = view.World(0, 0);
        var b = view.World(view.Width, view.Height);
        var range = TileRange.Cover(new(a.X, a.Y, b.X, b.Y), z);
        foreach (var key in images.Keys.ToArray())
            if (key.Z != z || key.X < range.Left || key.X > range.Right || key.Y < range.Top || key.Y > range.Bottom)
                Remove(key);

        int n = 1 << z;
        double size = view.Scale / n;
        for (int x = range.Left; x <= range.Right; x++)
        for (int y = range.Top; y <= range.Bottom; y++)
        {
            var key = (z, x, y);
            if (!images.TryGetValue(key, out var image))
            {
                string path = tiles.FilePath(z, x, y);
                if (!File.Exists(path)) continue;
                try { image = new Image { Source = new Bitmap(path), Stretch = Stretch.Fill, IsHitTestVisible = false }; }
                catch (Exception) { continue; }
                images.Add(key, image);
                surface.Children.Add(image);
            }
            var position = view.Screen(new((double)x / n, (double)y / n));
            Canvas.SetLeft(image, position.X);
            Canvas.SetTop(image, position.Y);
            image.Width = image.Height = size;
        }
        state.Text = images.Count > 0 ? $"z{view.Zoom:F1} · 瓦片 z{z}" : $"z{view.Zoom:F1} · 当前视口无瓦片";
    }

    void Remove((int Z, int X, int Y) key)
    {
        var image = images[key];
        surface.Children.Remove(image);
        (image.Source as Bitmap)?.Dispose();
        images.Remove(key);
    }
}
