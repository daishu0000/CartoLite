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
    const int DefaultMinZoom = 14;
    string? tileLocation;
    static readonly HttpClient DownloadClient = OnlineMap.CreateClient();
    readonly Cursor crosshair = new(StandardCursorType.Cross);
    readonly Cursor panCursor = new(StandardCursorType.Hand);
    Map? map;
    View view;
    Box? selection;
    Renderer? renderer;
    Bitmap? frame;
    CancellationTokenSource? operation;
    IPointer? pointer;
    Point dragStart;
    Point last;
    bool selecting;
    bool showSelection;
    bool renderQueued;
    bool closing;

    public MainWindow() : this(null) { }

    public MainWindow(string? input)
    {
        InitializeComponent();
        Surface.Cursor = crosshair;
        MinZoom.ValueChanged += (_, _) => UpdateEstimate();
        MaxZoom.ValueChanged += (_, _) => UpdateEstimate();
        OutputPath.TextChanged += (_, _) => UpdateEstimate();
        Closed += (_, _) =>
        {
            closing = true;
            operation?.Cancel();
            Preview.Source = null;
            Surface.Cursor = null;
            crosshair.Dispose();
            panCursor.Dispose();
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
            Status.Text = $"已加载 {loaded.Count:N0} 个要素。左键框选，右键平移，滚轮缩放。";
        }
        catch (OperationCanceledException) { Status.Text = "已取消读取。"; }
        catch (Exception ex) { Status.Text = $"打开失败：{ex.Message}"; }
        finally { EndOperation(); }
    }

    void DisplayMap(Map data, string path)
    {
        map = data;
        selection = null;
        showSelection = false;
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

        using var current = BeginOperation("正在下载地图…");
        bool generating = false;
        var progress = new Progress<string>(message =>
        {
            if (!closing && !generating && operation == current && !current.IsCancellationRequested)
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
            showSelection = true;
            UpdateOutline();

            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents))
                documents = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string output = Path.Combine(documents, "CartoLite", "Tiles", Path.GetFileNameWithoutExtension(result.File));
            MinZoom.Value = DefaultMinZoom;
            MaxZoom.Value = TileGenerator.MaximumZoom;
            OutputPath.Text = output;
            ResumeBox.IsChecked = false;
            generating = true;
            await WriteTiles(result.Data, output, DefaultMinZoom, TileGenerator.MaximumZoom, selection, false, current);
        }
        catch (OperationCanceledException)
        {
            if (generating) HandleGenerationCancellation();
            else Status.Text = current.IsCancellationRequested ? "已取消下载。" : "下载超时，请缩小范围或稍后再试。";
        }
        catch (Exception ex)
        {
            if (generating) HandleGenerationFailure(ex);
            else Status.Text = $"下载失败：{ex.Message}";
        }
        finally { EndOperation(); }
    }

    async void BrowseTiles(object? sender, RoutedEventArgs e)
    {
        if (operation is not null) return;
        if (tileLocation is { } path && Directory.Exists(path)) await ShowTiles(path);
        else await PickTilesToView();
    }

    async void BrowseOtherTiles(object? sender, RoutedEventArgs e)
    {
        if (operation is null) await PickTilesToView();
    }

    async Task PickTilesToView()
    {
        try
        {
            var options = new FolderPickerOpenOptions { Title = "打开 XYZ 瓦片目录" };
            if (tileLocation is { } output && Directory.Exists(output))
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(output);
            var folders = await StorageProvider.OpenFolderPickerAsync(options);
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path && !closing && operation is null)
                await ShowTiles(path);
        }
        catch (Exception ex) { Status.Text = $"打开瓦片失败：{ex.Message}"; }
    }

    async void OpenTileLocation(object? sender, RoutedEventArgs e)
    {
        if (tileLocation is not { } path || !Directory.Exists(path))
        {
            LocationButton.IsEnabled = false;
            Status.Text = "瓦片目录不存在。";
            return;
        }

        try
        {
            if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)))
                Status.Text = $"无法打开文件夹：{path}";
        }
        catch (Exception ex) { Status.Text = $"打开瓦片位置失败：{ex.Message}"; }
    }

    async Task ShowTiles(string path)
    {
        using var current = BeginOperation("正在读取瓦片目录…");
        try
        {
            var tiles = await Task.Run(() => RasterTiles.Open(path, current.Token), current.Token);
            if (!closing)
            {
                tileLocation = tiles.Root;
                new RasterWindow(tiles).Show(this);
            }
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

    void ToggleOutline(object? sender, RoutedEventArgs e)
    {
        showSelection = !showSelection;
        UpdateOutline();
        UpdateEstimate();
    }

    void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (map is null || pointer is not null || view.Width < 1) return;
        var kind = e.GetCurrentPoint(Surface).Properties.PointerUpdateKind;
        if (kind != PointerUpdateKind.RightButtonPressed &&
            (kind != PointerUpdateKind.LeftButtonPressed || operation is not null)) return;
        selecting = kind == PointerUpdateKind.LeftButtonPressed;
        dragStart = last = e.GetPosition(Surface);
        pointer = e.Pointer;
        pointer.Capture(Surface);
        Surface.Cursor = selecting ? crosshair : panCursor;
        e.Handled = true;
    }

    void MoveDrag(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != pointer) return;
        var point = e.GetPosition(Surface);
        if (selecting)
        {
            var delta = point - dragStart;
            if (delta.X * delta.X + delta.Y * delta.Y < 9) return;
            var a = view.World(dragStart.X, dragStart.Y);
            var b = view.World(Math.Clamp(point.X, 0, view.Width), Math.Clamp(point.Y, 0, view.Height));
            var region = Region.Between(new(Math.Clamp(a.X, 0, 1), Math.Clamp(a.Y, 0, 1)),
                new(Math.Clamp(b.X, 0, 1), Math.Clamp(b.Y, 0, 1)));
            if (!region.Valid) return;
            selection = region.Bounds;
            showSelection = true;
            UpdateOutline();
            UpdateEstimate();
        }
        else
        {
            view = view.Pan(point.X - last.X, point.Y - last.Y);
            QueueRender();
        }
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

    void LoseDrag(object? sender, PointerCaptureLostEventArgs e)
    {
        pointer = null;
        selecting = false;
        Surface.Cursor = crosshair;
    }

    void ZoomMap(object? sender, PointerWheelEventArgs e)
    {
        if (map is null || pointer is not null) return;
        var point = e.GetPosition(Surface);
        view = view.ZoomAt(point.X, point.Y, e.Delta.Y * .5);
        QueueRender();
        e.Handled = true;
    }

    void ClearSelection(object? sender, RoutedEventArgs e)
    {
        selection = null;
        showSelection = false;
        UpdateOutline();
        UpdateEstimate();
    }

    void UpdateOutline()
    {
        if (!showSelection || selection is not { } bounds)
        {
            SelectionShape.IsVisible = false;
            return;
        }

        var a = view.Screen(new(bounds.Left, bounds.Top));
        var b = view.Screen(new(bounds.Right, bounds.Bottom));
        Canvas.SetLeft(SelectionShape, a.X);
        Canvas.SetTop(SelectionShape, a.Y);
        SelectionShape.Width = Math.Max(1, b.X - a.X);
        SelectionShape.Height = Math.Max(1, b.Y - a.Y);
        SelectionShape.IsVisible = true;
    }

    void SetOutlineVisible(bool visible)
    {
        showSelection = visible;
        UpdateOutline();
        UpdateEstimate();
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
        SelectButton.IsEnabled = selection.HasValue && operation is null;
        SelectButton.Content = showSelection ? "隐藏选框" : "显示选框";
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

        using var current = BeginOperation("正在准备瓦片…");
        try { await WriteTiles(map, output.Trim(), min, max, selection, ResumeBox.IsChecked == true, current); }
        catch (OperationCanceledException) { HandleGenerationCancellation(); }
        catch (Exception ex) { HandleGenerationFailure(ex); }
        finally { EndOperation(); }
    }

    async Task WriteTiles(Map data, string output, int min, int max, Box? bounds, bool resume,
        CancellationTokenSource current)
    {
        Status.Text = "正在生成瓦片…";
        TileProgress final = default;
        await TileGenerator.GenerateAsync(data, output, min, max, bounds, resume: resume,
            onProgress: progress =>
            {
                final = progress;
                Dispatcher.UIThread.Post(() =>
                {
                    if (closing || operation != current || current.IsCancellationRequested) return;
                    Progress.IsIndeterminate = false;
                    Progress.Value = 100d * (progress.Written + progress.Skipped) / progress.Total;
                    Status.Text = $"正在生成瓦片 · {progress.Written + progress.Skipped:N0}/{progress.Total:N0} 张";
                });
            },
            token: current.Token);
        tileLocation = Path.GetFullPath(output);
        Progress.IsIndeterminate = false;
        Progress.Value = 100;
        Status.Text = $"瓦片已就绪 · {final.Written + final.Skipped:N0} 张";
        SetOutlineVisible(false);
    }

    void HandleGenerationCancellation()
    {
        SetOutlineVisible(true);
        ResumeBox.IsChecked = true;
        Status.Text = "已取消生成。可在「更多设置」中续跑。";
    }

    void HandleGenerationFailure(Exception ex)
    {
        SetOutlineVisible(true);
        Status.Text = $"生成失败：{ex.Message}。可在「更多设置」中重试。";
    }

    CancellationTokenSource BeginOperation(string message)
    {
        operation = new CancellationTokenSource();
        OpenButton.IsEnabled = DownloadButton.IsEnabled = BrowseButton.IsEnabled = LocationButton.IsEnabled = SelectButton.IsEnabled = TilePanel.IsEnabled = false;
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
        LocationButton.IsEnabled = tileLocation is { } path && Directory.Exists(path);
        FitButton.IsEnabled = TilePanel.IsEnabled = map is not null;
        CancelButton.IsVisible = Progress.IsVisible = false;
        UpdateEstimate();
    }
}
