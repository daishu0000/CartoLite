using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;

namespace CartoLite.App;

public partial class MainWindow : Window
{
    Map? map;
    View view;
    Renderer? renderer;
    SKBitmap? frame;
    CancellationTokenSource? loading;
    Point last;
    bool queued;
    Layers layers = Layers.All;

    void ToggleLayer(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not System.Windows.Controls.CheckBox { Tag: string tag } box) return;
        var layer = Enum.Parse<Layers>(tag);
        layers = box.IsChecked == true ? layers | layer : layers & ~layer;
        Schedule();
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = $"CartoLite v{CartoLiteVersion.Value}";
        WindowPlacement.FitOnStartup(this);
        PreviewKeyDown += (_,e) =>
        {
            if (e.Key == Key.Down && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                if (!e.IsRepeat) Download(this,e);
            }
        };
        Loaded += async (_,_) =>
        {
            if (Environment.GetCommandLineArgs() is [_, string path]) await Import(path);
        };
        Closed += (_,_) => { loading?.Cancel(); frame?.Dispose(); };
        DpiChanged += (_,_) => Schedule();
    }

    async void Open(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "OSM XML (*.osm)|*.osm" };
        if (dialog.ShowDialog(this) == true) await Import(dialog.FileName);
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
            await Import(paths[0]);
    }

    void Stop(object sender, RoutedEventArgs e) => loading?.Cancel();

    async Task Import(string path)
    {
        loading?.Cancel();
        using var current = loading = new CancellationTokenSource();
        Cancel.Visibility = Visibility.Visible;
        Status.ToolTip = null;
        Status.Text = "正在读取 " + Path.GetFileName(path);
        var progress = new Progress<string>(s => { if (loading == current) Status.Text = s; });
        try
        {
            var result = await Osm.LoadAsync(path, progress, current.Token);
            current.Token.ThrowIfCancellationRequested();
            Display(result,path);
        }
        catch (OperationCanceledException) { if (loading == current) Status.Text = "已取消读取"; }
        catch (Exception ex)
        {
            if (loading == current) Status.Text = (ex is System.Xml.XmlException ? "XML 损坏或包含禁用内容 · " : "打开失败 · ") + ex.Message;
        }
        finally
        {
            if (loading == current)
            {
                Status.ToolTip = Status.Text + Environment.NewLine +
                    string.Join(Environment.NewLine,map?.InvalidRelations.Take(8) ?? []);
                loading = null; Cancel.Visibility = Visibility.Collapsed;
            }
        }
    }

    void Download(object sender,RoutedEventArgs e)
    {
        loading?.Cancel();
        var dialog = new DownloadWindow(map == null ? null : view) { Owner=this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } result) return;
        try
        {
            Display(result.Data,result.File);
            Status.ToolTip = result.File + Environment.NewLine + Status.Text;
        }
        catch (Exception ex) { Status.Text = "下载成功，显示失败 · " + ex.Message; }
    }

    void Display(Map result,string path)
    {
        var initial = View.Fit(result.Bounds,Surface.ActualWidth,Surface.ActualHeight);
        Present(result,initial);
        map = result;
        view = initial;
        FileLabel.Text = Path.GetFileName(path);
        FileLabel.ToolTip = path;
        Hint.Visibility = Visibility.Collapsed;
        FitButton.IsEnabled = SaveButton.IsEnabled = true;
        Status.Text = $"{map.Count:N0} 个要素   ·   缺失引用 {map.Missing}   ·   跳过残缺面 {map.SkippedAreas}"
            + $"   ·   跳过关系 {map.InvalidRelations.Count}"
            + (map.Missing > 0 ? "   ·   节点 " + map.Examples : "");
    }

    void Present(Map data, View camera)
    {
        renderer ??= new Renderer();
        var dpi = VisualTreeHelper.GetDpi(Surface);
        var next = renderer.Render(data,camera,dpi.DpiScaleX,layers);
        Preview.Source = BitmapSource.Create(next.Width,next.Height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,
            PixelFormats.Pbgra32,null,next.GetPixels(),next.ByteCount,next.RowBytes);
        frame?.Dispose();
        frame = next;
        ZoomLabel.Text = (renderer.MissingGlyphs > 0 ? $"缺字跳过 {renderer.MissingGlyphs}   ·   " : "")
            + $"{renderer.Icons.Count} 个图标   ·   {renderer.Labels.Count} 条标注   ·   z{camera.Zoom:F2}    ·    {next.Width} × {next.Height} px";
    }

    void Schedule()
    {
        if (map == null || queued) return;
        queued = true;
        Dispatcher.InvokeAsync(() =>
        {
            queued = false;
            try { Present(map,view); SaveButton.IsEnabled = true; }
            catch (Exception ex) { SaveButton.IsEnabled = false; Status.Text = "绘制失败 · " + ex.Message; }
        }, DispatcherPriority.Background);
    }

    void ResizeMap(object sender, SizeChangedEventArgs e)
    {
        if (map == null || e.NewSize.Width < 1 || e.NewSize.Height < 1) return;
        view = view with { Width = e.NewSize.Width, Height = e.NewSize.Height };
        Schedule();
    }

    void Fit(object sender, RoutedEventArgs e)
    {
        if (map == null) return;
        view = View.Fit(map.Bounds,Surface.ActualWidth,Surface.ActualHeight);
        Schedule();
    }

    void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (map == null) return;
        var p = e.GetPosition(Surface);
        view = view.ZoomAt(p.X,p.Y,e.Delta / 240.0);
        Schedule();
    }

    void Down(object sender, MouseButtonEventArgs e)
    {
        last = e.GetPosition(Surface);
        Surface.CaptureMouse();
        Surface.Cursor = Cursors.Hand;
    }

    void Up(object sender, MouseButtonEventArgs e)
    {
        Surface.ReleaseMouseCapture();
        Surface.Cursor = null;
    }

    void MoveMap(object sender, MouseEventArgs e)
    {
        if (map == null || !Surface.IsMouseCaptured) return;
        var p = e.GetPosition(Surface);
        view = view.Pan(p.X-last.X,p.Y-last.Y);
        last = p;
        Schedule();
    }

    void Save(object sender, RoutedEventArgs e)
    {
        if (map == null) return;
        var dialog = new SaveFileDialog { Filter = "PNG 图片|*.png", OverwritePrompt = true,
            FileName = Path.GetFileNameWithoutExtension(FileLabel.Text) + ".png" };
        if (dialog.ShowDialog(this) != true || frame == null) return;
        try
        {
            if (queued) Present(map,view);
            using (var stream = dialog.OpenFile()) Renderer.Export(frame,stream);
            Status.Text = "已导出 " + dialog.FileName;
            Status.ToolTip = Status.Text;
        }
        catch (Exception ex) { Status.Text = "导出失败 · " + ex.Message; }
    }
}
