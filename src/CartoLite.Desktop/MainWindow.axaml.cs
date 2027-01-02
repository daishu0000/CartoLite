using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CartoLite.Core;
using CartoLite.Rendering;
using CartoLite.Tiles;

namespace CartoLite.Desktop;

public partial class MainWindow : Window
{
    static readonly HttpClient DownloadClient = OnlineMap.CreateClient();
    Map? map;
    View view;
    Box? selection;
    Renderer? renderer;
    Bitmap? frame;
    CancellationTokenSource? operation;
    IPointer? pointer;
    Point dragStart;
    Point dragEnd;
    Point last;
    bool selecting;
    bool renderQueued;
    bool closing;

    public MainWindow() : this(null) { }

    public MainWindow(string? input)
    {
        InitializeComponent();
        MinZoom.ValueChanged += (_, _) => UpdateEstimate();
        MaxZoom.ValueChanged += (_, _) => UpdateEstimate();
        OutputPath.TextChanged += (_, _) => UpdateEstimate();
        Closed += (_, _) =>
        {
            closing = true;
            operation?.Cancel();
            Preview.Source = null;
            frame?.Dispose();
        };
        if (input is not null)
            Opened += async (_, _) => await LoadMap(input);
    }

    async void OpenFile(object? sender, RoutedEventArgs e)
    {
        OpenButton.IsEnabled = false;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "打开 OSM 地图",
                FileTypeFilter = [new FilePickerFileType("OSM XML") { Patterns = ["*.osm"] }]
            });
            if (files.Count == 0 || closing) return;
            if (files[0].TryGetLocalPath() is { } path)
                await LoadMap(path);
            else
                Status.Text = "请选择本地 .osm 文件。";
        }
        catch (Exception ex) { Status.Text = $"打开失败：{ex.Message}"; }
        finally { OpenButton.IsEnabled = operation is null; }
    }

    async Task LoadMap(string path)
    {
        using var current = BeginOperation("正在读取地图…");
        try
        {
            var loaded = await Osm.LoadAsync(path, null, current.Token);
            current.Token.ThrowIfCancellationRequested();
            DisplayMap(loaded, path);
            Status.Text = $"已加载 {loaded.Count:N0} 个要素。拖动平移，滚轮缩放。";
        }
        catch (OperationCanceledException) { Status.Text = "已取消读取。"; }
        catch (Exception ex) { Status.Text = $"打开失败：{ex.Message}"; }
        finally { EndOperation(); }
    }

    void DisplayMap(Map data, string path)
    {
        map = data;
        selection = null;
        FileLabel.Text = Path.GetFileName(path);
        ToolTip.SetTip(FileLabel, path);
        EmptyHint.IsVisible = false;
        Fit();
    }

    async void DownloadRegion(object? sender, RoutedEventArgs e)
    {
        if (operation is not null) return;
        var bounds = selection ?? map?.Bounds;
        var initial = bounds is { } box
            ? Region.Between(new(box.Left, box.Top), new(box.Right, box.Bottom))
            : (Region?)null;
        var dialog = new RegionDialog(initial);
        var area = await dialog.ShowDialog<Region?>(this);
        if (area is not { } region || closing) return;

        using var current = BeginOperation("正在向 Overpass 下载 OSM 数据…");
        var progress = new Progress<string>(message =>
        {
            if (!closing && operation == current && !current.IsCancellationRequested)
                Status.Text = message;
        });
        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CartoLite", "Downloads");
            var result = await OnlineMap.DownloadAsync(DownloadClient, region, directory, progress, current.Token);
            current.Token.ThrowIfCancellationRequested();
            DisplayMap(result.Data, result.File);
            selection = region.Bounds;
            UpdateOutline();
            Status.Text = "下载完成。选择输出目录后即可为下载范围生成瓦片。";
        }
        catch (OperationCanceledException)
        {
            Status.Text = current.IsCancellationRequested ? "已取消下载。" : "下载超时，请缩小范围或稍后再试。";
        }
        catch (Exception ex) { Status.Text = $"下载失败：{ex.Message}"; }
        finally { EndOperation(); }
    }

    async void BrowseTiles(object? sender, RoutedEventArgs e)
    {
        if (operation is not null) return;
        try
        {
            var options = new FolderPickerOpenOptions { Title = "打开 XYZ 瓦片目录" };
            if (OutputPath.Text is { } output && Directory.Exists(output))
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Path.GetFullPath(output));
            var folders = await StorageProvider.OpenFolderPickerAsync(options);
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path && !closing)
                await ShowTiles(path);
        }
        catch (Exception ex) { Status.Text = $"打开瓦片失败：{ex.Message}"; }
    }

    async Task ShowTiles(string path)
    {
        using var current = BeginOperation("正在读取瓦片目录…");
        try
        {
            var tiles = await Task.Run(() => RasterTiles.Open(path, current.Token), current.Token);
            if (!closing) new RasterWindow(tiles).Show(this);
            Status.Text = "已打开离线瓦片。";
        }
        catch (OperationCanceledException) { Status.Text = "已取消读取瓦片。"; }
        catch (Exception ex) { Status.Text = $"打开瓦片失败：{ex.Message}"; }
        finally { EndOperation(); }
    }

    void FitMap(object? sender, RoutedEventArgs e) => Fit();

    void Fit()
    {
        if (map is null || Surface.Bounds.Width < 1 || Surface.Bounds.Height < 1) return;
        view = View.Fit(map.Bounds, Surface.Bounds.Width, Surface.Bounds.Height);
        QueueRender();
    }

    void ResizeMap(object? sender, SizeChangedEventArgs e)
    {
        if (map is null || e.NewSize.Width < 1 || e.NewSize.Height < 1) return;
        if (view.Width == 0)
            Fit();
        else
        {
            view = view with { Width = e.NewSize.Width, Height = e.NewSize.Height };
            QueueRender();
        }
    }

    void QueueRender()
    {
        UpdateOutline();
        if (renderQueued) return;
        renderQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            renderQueued = false;
            if (closing || map is null) return;
            try
            {
                renderer ??= new Renderer();
                using var bitmap = renderer.Render(map, view);
                using var png = new MemoryStream();
                Renderer.Export(bitmap, png);
                png.Position = 0;
                var next = new Bitmap(png);
                Preview.Source = next;
                frame?.Dispose();
                frame = next;
                ZoomLabel.Text = $"z{view.Zoom:F2}";
            }
            catch (Exception ex) { Status.Text = $"绘制失败：{ex.Message}"; }
        }, DispatcherPriority.Background);
    }

    void ChangeMode(object? sender, RoutedEventArgs e)
    {
        Surface.Cursor = SelectButton.IsChecked == true ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
    }

    void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (map is null || pointer is not null || !e.GetCurrentPoint(Surface).Properties.IsLeftButtonPressed) return;
        selecting = SelectButton.IsChecked == true && operation is null;
        dragStart = dragEnd = last = e.GetPosition(Surface);
        pointer = e.Pointer;
        pointer.Capture(Surface);
        e.Handled = true;
    }

    void MoveDrag(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != pointer) return;
        var point = e.GetPosition(Surface);
        if (selecting)
        {
            dragEnd = ClampToSurface(point);
            UpdateOutline();
        }
        else
        {
            view = view.Pan(point.X - last.X, point.Y - last.Y);
            QueueRender();
        }
        last = point;
    }

    void EndDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != pointer) return;
        if (selecting)
        {
            dragEnd = ClampToSurface(e.GetPosition(Surface));
            if (Math.Abs(dragStart.X - dragEnd.X) >= 4 && Math.Abs(dragStart.Y - dragEnd.Y) >= 4)
            {
                var a = view.World(dragStart.X, dragStart.Y);
                var b = view.World(dragEnd.X, dragEnd.Y);
                var bounds = new Box(Math.Clamp(Math.Min(a.X, b.X), 0, 1), Math.Clamp(Math.Min(a.Y, b.Y), 0, 1),
                    Math.Clamp(Math.Max(a.X, b.X), 0, 1), Math.Clamp(Math.Max(a.Y, b.Y), 0, 1));
                if (bounds.Left < bounds.Right && bounds.Top < bounds.Bottom)
                    selection = bounds;
            }
            SelectButton.IsChecked = false;
            ChangeMode(null, e);
            UpdateEstimate();
        }
        selecting = false;
        pointer = null;
        e.Pointer.Capture(null);
        UpdateOutline();
    }

    void LoseDrag(object? sender, PointerCaptureLostEventArgs e)
    {
        pointer = null;
        selecting = false;
        UpdateOutline();
    }

    Point ClampToSurface(Point point) => new(Math.Clamp(point.X, 0, Surface.Bounds.Width),
        Math.Clamp(point.Y, 0, Surface.Bounds.Height));

    void ZoomMap(object? sender, PointerWheelEventArgs e)
    {
        if (map is null || selecting) return;
        var point = e.GetPosition(Surface);
        view = view.ZoomAt(point.X, point.Y, e.Delta.Y * .5);
        QueueRender();
        e.Handled = true;
    }

    void ClearSelection(object? sender, RoutedEventArgs e)
    {
        selection = null;
        UpdateOutline();
        UpdateEstimate();
    }

    void UpdateOutline()
    {
        if (!selecting && selection is null)
        {
            SelectionShape.IsVisible = false;
            return;
        }

        Point a, b;
        if (selecting)
        {
            a = dragStart;
            b = dragEnd;
        }
        else
        {
            var bounds = selection!.Value;
            var p = view.Screen(new(bounds.Left, bounds.Top));
            var q = view.Screen(new(bounds.Right, bounds.Bottom));
            a = new(p.X, p.Y);
            b = new(q.X, q.Y);
        }
        Canvas.SetLeft(SelectionShape, Math.Min(a.X, b.X));
        Canvas.SetTop(SelectionShape, Math.Min(a.Y, b.Y));
        SelectionShape.Width = Math.Abs(a.X - b.X);
        SelectionShape.Height = Math.Abs(a.Y - b.Y);
        SelectionShape.IsVisible = true;
    }

    bool TryZooms(out int min, out int max)
    {
        min = (int)(MinZoom.Value ?? -1);
        max = (int)(MaxZoom.Value ?? -1);
        return min >= 0 && max <= TileGenerator.MaximumZoom && min <= max && MinZoom.Value == min && MaxZoom.Value == max;
    }

    void UpdateEstimate()
    {
        if (map is null) return;
        ClearButton.IsEnabled = selection.HasValue;
        if (selection is { } box)
        {
            var nw = new Pt(box.Left, box.Top).Degrees();
            var se = new Pt(box.Right, box.Bottom).Degrees();
            RangeLabel.Text = $"选区经度 {nw.X:F5} 至 {se.X:F5}\n选区纬度 {se.Y:F5} 至 {nw.Y:F5}";
        }
        else
            RangeLabel.Text = "范围：整个地图";

        bool valid = TryZooms(out int min, out int max);
        EstimateLabel.Text = valid
            ? $"预计 {TileGenerator.Plan(selection ?? map.Bounds, min, max).Sum(r => r.Count):N0} 张瓦片"
            : "请填写 0–18 内的整数级别，最小级别须小于或等于最大级别。";
        GenerateButton.IsEnabled = operation is null && valid && !string.IsNullOrWhiteSpace(OutputPath.Text);
    }

    async void PickFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "选择瓦片输出目录" });
            if (folders.Count == 0 || closing || operation is not null) return;
            if (folders[0].TryGetLocalPath() is { } path)
                OutputPath.Text = path;
            else
                Status.Text = "请选择本地输出目录。";
        }
        catch (Exception ex) { Status.Text = $"选择目录失败：{ex.Message}"; }
    }

    async void GenerateTiles(object? sender, RoutedEventArgs e)
    {
        if (map is null || operation is not null || !TryZooms(out int min, out int max) ||
            OutputPath.Text is not { } output || string.IsNullOrWhiteSpace(output)) return;
        var bounds = selection;
        bool resume = ResumeBox.IsChecked == true;
        TileProgress final = default;
        bool completed = false;
        using var current = BeginOperation("正在准备瓦片…");
        try
        {
            await TileGenerator.GenerateAsync(map, output.Trim(), min, max, bounds, resume: resume,
                onProgress: progress =>
                {
                    final = progress;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (closing || operation != current || current.IsCancellationRequested) return;
                        Progress.IsIndeterminate = false;
                        Progress.Value = 100d * (progress.Written + progress.Skipped) / progress.Total;
                        Status.Text = $"{progress.Written + progress.Skipped:N0}/{progress.Total:N0} 张 · 写入 {progress.Written:N0} · 跳过 {progress.Skipped:N0}";
                    });
                },
                token: current.Token);
            Progress.IsIndeterminate = false;
            Progress.Value = 100;
            Status.Text = $"生成完成：写入 {final.Written:N0} 张，跳过 {final.Skipped:N0} 张。";
            completed = true;
        }
        catch (OperationCanceledException)
        {
            ResumeBox.IsChecked = true;
            Status.Text = "已取消。可用相同范围、级别和目录续跑。";
        }
        catch (Exception ex) { Status.Text = $"生成失败：{ex.Message}"; }
        finally { EndOperation(); }
        if (completed && !closing) await ShowTiles(output.Trim());
    }

    CancellationTokenSource BeginOperation(string message)
    {
        operation = new CancellationTokenSource();
        OpenButton.IsEnabled = DownloadButton.IsEnabled = BrowseButton.IsEnabled = SelectButton.IsEnabled = TilePanel.IsEnabled = false;
        Status.Text = message;
        CancelButton.IsVisible = CancelButton.IsEnabled = true;
        Progress.Value = 0;
        Progress.IsVisible = Progress.IsIndeterminate = true;
        return operation;
    }

    void CancelWork(object? sender, RoutedEventArgs e)
    {
        operation?.Cancel();
        CancelButton.IsEnabled = false;
        Status.Text = "正在取消…";
    }

    void EndOperation()
    {
        operation = null;
        if (closing) return;
        OpenButton.IsEnabled = DownloadButton.IsEnabled = BrowseButton.IsEnabled = true;
        SelectButton.IsEnabled = FitButton.IsEnabled = TilePanel.IsEnabled = map is not null;
        CancelButton.IsVisible = Progress.IsVisible = false;
        UpdateEstimate();
    }
}
