using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CartoLite.Core;
using Microsoft.Win32;

namespace CartoLite.App;

public partial class DownloadWindow : Window
{
    static readonly HttpClient client = OnlineMap.CreateClient();
    static readonly string root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"CartoLite");
    static string directory = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.MyDocuments),"CartoLite");
    static readonly SemaphoreSlim slots = new(2);
    static readonly Region DefaultRegion = new(121.495,31.230,121.516,31.244);
    readonly Region initial;
    View camera;
    Region selection;
    Point start, last;
    bool drawing, writing;
    CancellationTokenSource? refresh, download;
    public (Map Data,string File)? Result { get; private set; }

    public DownloadWindow(View? current)
    {
        InitializeComponent();
        WindowPlacement.FitOnStartup(this);
        initial = current is View v ? Region.Between(v.World(0,0),v.World(v.Width,v.Height))
            : DefaultRegion;
        if (!initial.Valid) initial = DefaultRegion;
        Loaded += (_,_) => { FolderLabel.Text = directory; SelectRegion(initial); Fit(); };
        Closing += (_,e) =>
        {
            if (download != null) { e.Cancel = true; download.Cancel(); }
            else refresh?.Cancel();
        };
    }

    void SelectRegion(Region region)
    {
        writing = true;
        Coordinates.Text = region.ToString();
        writing = false;
        UpdateSelection();
    }

    void UpdateSelection()
    {
        bool valid = Region.TryParse(Coordinates.Text,out selection);
        Fetch.IsEnabled = valid && selection.Allowed && download == null;
        if (download == null)
        {
            Info.Foreground = Fetch.IsEnabled ? Brushes.DarkSlateGray : Brushes.Firebrick;
            Info.Text = !valid ? "请按西侧经度、南侧纬度、东侧经度、北侧纬度输入有效范围。" :
                $"选区约 {selection.Km2:N3} 平方公里" + (selection.Allowed ? "　·　下载完成后自动显示" :
                    "　·　请缩小选区，最多 25 平方公里，宽度 ≤ 1°，高度 ≤ 0.25°。");
        }
        ShowSelection();
    }

    void ShowSelection()
    {
        Selection.Visibility = selection.Valid ? Visibility.Visible : Visibility.Hidden;
        if (!selection.Valid) return;
        var b = selection.Bounds;
        var a = camera.Screen(new Pt(b.Left,b.Top));
        var c = camera.Screen(new Pt(b.Right,b.Bottom));
        Canvas.SetLeft(Selection,a.X);
        Canvas.SetTop(Selection,a.Y);
        Selection.Width = Math.Max(1,c.X-a.X);
        Selection.Height = Math.Max(1,c.Y-a.Y);
        Selection.Stroke = selection.Allowed ? Brushes.Teal : Brushes.Firebrick;
    }

    void Fit()
    {
        if (!selection.Valid) return;
        camera = View.Fit(selection.Bounds,PanelMap.ActualWidth,PanelMap.ActualHeight);
        camera = camera with { Zoom=Math.Clamp(Math.Floor(camera.Zoom),1,19) };
        Changed();
    }

    void Resize(object sender, SizeChangedEventArgs e)
    {
        if (camera.Width <= 0) return;
        camera = camera with { Width=e.NewSize.Width, Height=e.NewSize.Height };
        Changed();
    }

    void Back(object sender,RoutedEventArgs e) { SelectRegion(initial); Fit(); }
    void Locate(object sender,RoutedEventArgs e) => Fit();
    void Edit(object sender,TextChangedEventArgs e) { if (!writing && IsLoaded) UpdateSelection(); }
    void CoordinateKey(object sender,KeyEventArgs e) { if (e.Key == Key.Enter) Fit(); }
    void UseScreen(object sender,RoutedEventArgs e) =>
        SelectRegion(Region.Between(camera.World(0,0),camera.World(camera.Width,camera.Height)));

    void BeginGesture(object sender,MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right) || e.Handled) return;
        start = last = e.GetPosition(PanelMap);
        drawing = e.ChangedButton == MouseButton.Left;
        PanelMap.CaptureMouse();
        PanelMap.Cursor = drawing ? Cursors.Cross : Cursors.Hand;
    }

    void Drag(object sender,MouseEventArgs e)
    {
        if (!PanelMap.IsMouseCaptured) return;
        var p = e.GetPosition(PanelMap);
        if (drawing)
        {
            if ((p-start).Length < 3) return;
            SelectRegion(Region.Between(camera.World(start.X,start.Y),
                camera.World(Math.Clamp(p.X,0,camera.Width),Math.Clamp(p.Y,0,camera.Height))));
        }
        else
        {
            camera = camera.Pan(p.X-last.X,p.Y-last.Y);
            Changed();
        }
        last = p;
    }

    void EndGesture(object sender,MouseButtonEventArgs e)
    {
        if (!PanelMap.IsMouseCaptured) return;
        Drag(sender,e);
        PanelMap.ReleaseMouseCapture();
        PanelMap.Cursor = Cursors.Cross;
    }

    void Zoom(object sender,MouseWheelEventArgs e) => ChangeZoom(e.GetPosition(PanelMap),Math.Sign(e.Delta));
    void Plus(object sender,RoutedEventArgs e) => ChangeZoom(new(camera.Width/2,camera.Height/2),1);
    void Minus(object sender,RoutedEventArgs e) => ChangeZoom(new(camera.Width/2,camera.Height/2),-1);
    void ChangeZoom(Point p,int delta)
    {
        if (PanelMap.IsMouseCaptured) return;
        camera = camera.ZoomAt(p.X,p.Y,Math.Clamp(camera.Zoom+delta,1,19)-camera.Zoom);
        Changed();
    }

    // Reposition existing images immediately. Fetch only tiles still visible after the gesture.
    async void Changed()
    {
        camera = camera with { Center=new(Math.Clamp(camera.Center.X,0,1),Math.Clamp(camera.Center.Y,0,1)) };
        ShowSelection();
        foreach (Image image in Tiles.Children) Position(image);
        refresh?.Cancel();
        using var request = refresh = new CancellationTokenSource();
        var token = request.Token;
        try
        {
            await Task.Delay(240,token);
            int z = (int)camera.Zoom;
            var (left,top) = camera.World(0,0).Tile(z);
            var (right,bottom) = camera.World(camera.Width,camera.Height).Tile(z);
            var tasks = new List<Task<bool>>();
            Tiles.Children.Clear();
            TileStatus.Text = $"z{z}　正在载入底图…";
            for (int x=left;x<=right;x++)
            for (int y=top;y<=bottom;y++)
                tasks.Add(LoadTile(x,y,z,token));
            var results = await Task.WhenAll(tasks);
            token.ThrowIfCancellationRequested();
            TileStatus.Text = results.All(ok=>ok) ? $"z{z}" : $"z{z}　部分底图不可用，可输入坐标下载";
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!token.IsCancellationRequested) TileStatus.Text = "底图不可用，可输入坐标下载"; }
        finally { if (refresh == request) refresh = null; }
    }

    void Position(Image image)
    {
        var (x,y,z) = ((int,int,int))image.Tag;
        double n = 1<<z;
        var p = camera.Screen(new Pt(x/n,y/n));
        Canvas.SetLeft(image,p.X);
        Canvas.SetTop(image,p.Y);
        image.Width = image.Height = camera.Scale/n;
    }

    async Task<bool> LoadTile(int x,int y,int z,CancellationToken token)
    {
        await slots.WaitAsync(token);
        try
        {
            var folder = Path.Combine(root,"Tiles",z.ToString(),x.ToString());
            var path = Path.Combine(folder,y+".png");
            byte[] bytes;
            bool cached = File.Exists(path) && File.GetLastWriteTimeUtc(path)>DateTime.UtcNow.AddDays(-7);
            if (cached) bytes = await File.ReadAllBytesAsync(path,token);
            else
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                bytes = await client.GetByteArrayAsync($"https://tile.openstreetmap.org/{z}/{x}/{y}.png",deadline.Token);
            }
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(bytes);
            var bitmap = BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            bitmap.Freeze();
            var image = new Image { Source = bitmap, Tag=(x,y,z) };
            Position(image);
            Tiles.Children.Add(image);
            if (!cached)
            {
                Directory.CreateDirectory(folder);
                var temp = path+"."+Guid.NewGuid().ToString("N");
                try
                {
                    await File.WriteAllBytesAsync(temp,bytes,token);
                    File.Move(temp,path,true);
                }
                finally { File.Delete(temp); }
            }
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
                                   NotSupportedException or FormatException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
        finally { slots.Release(); }
    }

    void ChooseFolder(object sender,RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title="选择 OSM 文件保存目录",InitialDirectory=directory };
        if (picker.ShowDialog(this) == true) FolderLabel.Text = directory = picker.FolderName;
    }

    void Cancel(object sender,RoutedEventArgs e)
    {
        if (download != null) download.Cancel();
        else Close();
    }

    async void Start(object sender,RoutedEventArgs e)
    {
        if (!selection.Allowed || download != null) return;
        using var current = download = new CancellationTokenSource();
        Fetch.IsEnabled = PanelMap.IsEnabled = TopBar.IsEnabled = Inputs.IsEnabled = false;
        Busy.Visibility = Visibility.Visible;
        CancelButton.Content = "取消下载";
        Info.Foreground = Brushes.DarkSlateGray;
        Info.Text = "正在等待 Overpass 返回数据…";
        var progress = new Progress<string>(message => { if (download == current) Info.Text = message; });
        try { Result = await OnlineMap.DownloadAsync(client,selection,directory,progress,current.Token); }
        catch (Exception ex)
        {
            Info.Foreground = Brushes.Firebrick;
            Info.Text = ex switch {
                OperationCanceledException => current.IsCancellationRequested ? "已取消下载。" : "服务响应超时，请稍后重试或缩小范围。",
                HttpRequestException { StatusCode: null, InnerException: not null } => "无法连接 Overpass，请检查网络或稍后重试。",
                System.Xml.XmlException => "服务返回的数据不完整，请重试。",
                _ => ex.Message
            };
        }
        finally
        {
            download = null;
            Fetch.IsEnabled = PanelMap.IsEnabled = TopBar.IsEnabled = Inputs.IsEnabled = true;
            Busy.Visibility = Visibility.Collapsed;
            CancelButton.Content = "关闭";
        }
        if (Result != null) DialogResult = true;
    }
}
