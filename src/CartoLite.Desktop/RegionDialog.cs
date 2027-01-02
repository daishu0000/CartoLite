using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CartoLite.Core;
using CartoLite.Tiles;

namespace CartoLite.Desktop;

internal sealed class RegionDialog : Window
{
    static readonly Region DefaultRegion = new(121.496, 31.231, 121.515, 31.243);
    readonly Cursor crosshair = new(StandardCursorType.Cross);
    readonly Cursor panCursor = new(StandardCursorType.Hand);
    readonly Canvas surface = new() { Background = Brushes.Gainsboro, ClipToBounds = true };
    readonly Border outline = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(51, 17, 108, 167)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(17, 108, 167)),
        BorderThickness = new Thickness(2),
        IsHitTestVisible = false, IsVisible = false, ZIndex = 1
    };
    readonly TextBox coordinates = new() { Watermark = "西经度, 南纬度, 东经度, 北纬度" };
    readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock mapStatus = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Button submit = new() { Content = "下载", IsDefault = true };
    readonly Button locate = new() { Content = "定位到范围" };
    readonly Dictionary<(int Z, int X, int Y), Image> images = new();
    View camera;
    Region? area;
    IPointer? pointer;
    Point start, last;
    bool selecting;
    CancellationTokenSource? refresh;

    public RegionDialog(Region? initial)
    {
        Title = "打开在线地图 · 下载 OSM";
        Width = 900;
        Height = 620;
        MinWidth = 620;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var viewport = new Button { Content = "使用当前视野" };
        var cancel = new Button { Content = "取消", IsCancel = true };
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8),
            Children = { mapStatus }
        };
        var credit = new TextBlock
        {
            Text = "© OpenStreetMap contributors · openstreetmap.org/copyright",
            Foreground = Brushes.Black, Background = Brushes.White, Padding = new Thickness(6, 3),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false
        };
        var map = new Grid { Children = { surface, credit } };
        var footer = new StackPanel
        {
            Spacing = 7, Margin = new Thickness(12, 8),
            Children =
            {
                new TextBlock { Text = "左键拖动框选，右键拖动平移，滚轮缩放。" },
                feedback,
                new Expander
                {
                    Header = "范围设置",
                    Content = new StackPanel
                    {
                        Spacing = 6,
                        Children =
                        {
                            coordinates,
                            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                                Children = { viewport, locate } }
                        }
                    }
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { submit, cancel } }
            }
        };

        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Children = { toolbar, footer, map } };
        surface.Children.Add(outline);
        surface.Cursor = crosshair;
        coordinates.Text = initial?.ToString() ?? DefaultRegion.ToString();
        coordinates.TextChanged += (_, _) => Validate();
        submit.Click += (_, _) => { if (area is { Allowed: true } region) Close(region); };
        cancel.Click += (_, _) => Close(null);
        locate.Click += (_, _) => { if (area is { } region) Fit(region); };
        viewport.Click += (_, _) =>
        {
            if (camera.Width < 1) return;
            var size = surface.Bounds.Size;
            coordinates.Text = RegionBetween(new(0, 0), new(size.Width, size.Height)).ToString();
        };
        surface.SizeChanged += (_, _) =>
        {
            var size = surface.Bounds.Size;
            if (size.Width < 1 || size.Height < 1) return;
            if (camera.Width == 0) Fit(area ?? DefaultRegion);
            else UpdateCamera(camera with { Width = size.Width, Height = size.Height });
        };
        surface.PointerPressed += StartDrag;
        surface.PointerMoved += MoveDrag;
        surface.PointerReleased += EndDrag;
        surface.PointerCaptureLost += (_, _) =>
        {
            pointer = null;
            surface.Cursor = crosshair;
            selecting = false;
            DrawOutline();
            QueueTiles();
        };
        surface.PointerWheelChanged += (_, e) =>
        {
            if (pointer is not null || camera.Width < 1) return;
            var point = e.GetPosition(surface);
            double zoom = Math.Clamp(camera.Zoom + Math.Sign(e.Delta.Y), 2, TileGenerator.MaximumZoom);
            UpdateCamera(camera.ZoomAt(point.X, point.Y, zoom - camera.Zoom));
            e.Handled = true;
        };
        Closed += (_, _) =>
        {
            refresh?.Cancel();
            surface.Cursor = null;
            crosshair.Dispose();
            panCursor.Dispose();
            foreach (var key in images.Keys.ToArray()) Remove(key);
        };
        Validate();
    }

    void Validate()
    {
        bool parsed = Region.TryParse(coordinates.Text ?? "", out var region);
        area = parsed ? region : null;
        locate.IsEnabled = parsed;
        submit.IsEnabled = parsed && region.Allowed;
        feedback.Text = parsed
            ? $"选区 {region.Km2:F2} km² · " + (region.Allowed ? "可下载" : "请缩小选区")
            : "请框选区域，或输入西、南、东、北四个十进制度数。";
        if (!submit.IsEnabled)
            feedback.Text += " 单次最多 25 km²，经度跨度最多 1°、纬度跨度最多 0.25°。";
        DrawOutline();
    }

    void Fit(Region region)
    {
        var size = surface.Bounds.Size;
        if (size.Width < 1 || size.Height < 1) return;
        var fitted = View.Fit(region.Bounds, size.Width, size.Height);
        UpdateCamera(fitted with { Zoom = Math.Clamp(Math.Floor(fitted.Zoom), 2, TileGenerator.MaximumZoom) });
    }

    void UpdateCamera(View value, bool requestTiles = true)
    {
        camera = value with { Center = new(Math.Clamp(value.Center.X, 0, 1), Math.Clamp(value.Center.Y, 0, 1)) };
        foreach (var (key, image) in images) Place(key, image);
        DrawOutline();
        if (requestTiles) QueueTiles();
    }

    void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (pointer is not null || camera.Width < 1) return;
        var kind = e.GetCurrentPoint(surface).Properties.PointerUpdateKind;
        if (kind is not (PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.RightButtonPressed)) return;
        refresh?.Cancel();
        pointer = e.Pointer;
        selecting = kind == PointerUpdateKind.LeftButtonPressed;
        start = last = e.GetPosition(surface);
        pointer.Capture(surface);
        surface.Cursor = selecting ? crosshair : panCursor;
        e.Handled = true;
    }

    void MoveDrag(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != pointer) return;
        var point = e.GetPosition(surface);
        if (selecting)
        {
            var delta = point - start;
            if (delta.X * delta.X + delta.Y * delta.Y < 9) return;
            var region = RegionBetween(start, point);
            if (region.Valid) coordinates.Text = region.ToString();
        }
        else
            UpdateCamera(camera.Pan(point.X - last.X, point.Y - last.Y), requestTiles: false);
        last = point;
        e.Handled = true;
    }

    void EndDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != pointer ||
            e.InitialPressMouseButton != (selecting ? MouseButton.Left : MouseButton.Right)) return;
        MoveDrag(sender, e);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    Region RegionBetween(Point a, Point b)
    {
        Pt Project(Point point)
        {
            var world = camera.World(Math.Clamp(point.X, 0, camera.Width), Math.Clamp(point.Y, 0, camera.Height));
            return new(Math.Clamp(world.X, 0, 1), Math.Clamp(world.Y, 0, 1));
        }
        return Region.Between(Project(a), Project(b));
    }

    void DrawOutline()
    {
        outline.IsVisible = camera.Width > 0 && area.HasValue;
        if (!outline.IsVisible) return;
        var region = area!.Value;
        var bounds = region.Bounds;
        var a = camera.Screen(new(bounds.Left, bounds.Top));
        var b = camera.Screen(new(bounds.Right, bounds.Bottom));
        outline.BorderBrush = region.Allowed ? Brushes.Teal : Brushes.Firebrick;
        Canvas.SetLeft(outline, Math.Min(a.X, b.X));
        Canvas.SetTop(outline, Math.Min(a.Y, b.Y));
        outline.Width = Math.Abs(a.X - b.X);
        outline.Height = Math.Abs(a.Y - b.Y);
    }

    async void QueueTiles()
    {
        refresh?.Cancel();
        using var request = refresh = new CancellationTokenSource();
        try
        {
            await Task.Delay(220, request.Token);
            int z = (int)camera.Zoom;
            var a = camera.World(0, 0);
            var b = camera.World(camera.Width, camera.Height);
            var range = TileRange.Cover(new(a.X, a.Y, b.X, b.Y), z);
            foreach (var key in images.Keys.ToArray())
                if (key.Z != z || key.X < range.Left || key.X > range.Right || key.Y < range.Top || key.Y > range.Bottom)
                    Remove(key);

            mapStatus.Text = $"z{z} · 正在加载底图…";
            var jobs = new List<Task<bool>>();
            for (int x = range.Left; x <= range.Right; x++)
            for (int y = range.Top; y <= range.Bottom; y++)
                if (!images.ContainsKey((z, x, y))) jobs.Add(LoadTile((z, x, y), request.Token));

            var results = await Task.WhenAll(jobs);
            request.Token.ThrowIfCancellationRequested();
            mapStatus.Text = results.All(ok => ok) ? $"z{z}" : $"z{z} · 部分底图不可用";
        }
        catch (OperationCanceledException) { }
        finally { if (refresh == request) refresh = null; }
    }

    async Task<bool> LoadTile((int Z, int X, int Y) key, CancellationToken token)
    {
        try
        {
            var bytes = await OnlineBasemap.GetTile(key.Z, key.X, key.Y, token);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(bytes);
            var image = new Image { Source = new Bitmap(stream), Stretch = Stretch.Fill, IsHitTestVisible = false };
            images.Add(key, image);
            surface.Children.Add(image);
            Place(key, image);
            return true;
        }
        catch (Exception)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    void Place((int Z, int X, int Y) key, Image image)
    {
        double n = 1 << key.Z;
        var screen = camera.Screen(new(key.X / n, key.Y / n));
        Canvas.SetLeft(image, screen.X);
        Canvas.SetTop(image, screen.Y);
        image.Width = image.Height = camera.Scale / n;
    }

    void Remove((int Z, int X, int Y) key)
    {
        var image = images[key];
        surface.Children.Remove(image);
        (image.Source as Bitmap)?.Dispose();
        images.Remove(key);
    }
}
