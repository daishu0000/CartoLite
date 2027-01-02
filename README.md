# CartoLite v0.1.0-beta.1

CartoLite 是一个 Windows x64 地图浏览器，可离线打开 OpenStreetMap 0.6 XML（`.osm`）文件，也可以联网框选下载数据。桌面端支持交互浏览与 PNG 导出，命令行支持按范围渲染 PNG 和批量生成 XYZ 栅格瓦片。

## 构建与启动

需要 Windows x64、PowerShell 7 和 .NET SDK 10.0.405。首次还原依赖需要访问 NuGet。在仓库根目录运行：

```powershell
dotnet restore -r win-x64
dotnet restore src/CartoLite.App -r win-x64 -p:SelfContained=true
dotnet restore src/CartoLite.Cli -r win-x64 -p:SelfContained=true
dotnet test -c Release --no-restore -m:1 -p:UseSharedCompilation=false
./package.ps1
```

解压生成的 `artifacts/CartoLite-v0.1.0-beta.1-win-x64.zip`，打开其中的 `win-x64/CartoLite.exe`。发布包包含运行时，请保留同目录下的 DLL、样式、字体、符号和纹理资源。

## 浏览地图

- 点击「打开地图」、将 `.osm` 文件拖入窗口，或启动时传入文件路径。支持未压缩的 OSM XML。
- 滚轮以指针为中心缩放，按住左键平移，「全图」回到数据范围。
- 可分别切换用地、绿地与跑道、水系、建筑、道路、兴趣点图标和标注。底栏显示导入统计及当前标注数。
- 「导出 PNG」保存当前地图视图和署名。

## 框选下载

点击「下载地图」或按 `Ctrl+Shift+↓`。在预览中使用滚轮缩放、右键平移、左键拖动框选，也可选择当前视野，或按西、南、东、北的顺序输入 WGS84 边界。点击「下载并打开」，程序会将数据保存为独立的 `.osm` 文件，并在验证成功后打开。

预览从 OpenStreetMap 请求瓦片，提交下载时向 Overpass 发送选区边界。单次下载上限为 25 平方公里、东西跨度 1°、南北跨度 0.25°，以及解压后的 64 MiB。离线打开和渲染本地文件无需连接这些服务。 [OSM 瓦片使用政策](https://operations.osmfoundation.org/policies/tiles/) · [Overpass API](https://overpass-api.de/)

## Avalonia 桌面端

使用 .NET 10 SDK 在仓库根目录启动：

```powershell
dotnet run --project src/CartoLite.Desktop
```

如果系统的 `dotnet` 提示找不到 SDK，而仓库根目录已有本地 SDK，可在 Windows PowerShell 中运行：

```powershell
.\.sdk\dotnet.exe run --project src/CartoLite.Desktop
```

打开本地 `.osm` 文件后，拖动平移，滚轮缩放。点击「框选范围」后在地图上拖出选区；清除选区后使用地图范围。在右侧选择缩放级别和输出目录，再点击「生成 XYZ 瓦片」。取消后保留已写入的瓦片，使用相同选区、级别和目录勾选「续跑」即可继续。

「在线下载」打开 OpenStreetMap 在线底图。拖动平移、滚轮缩放，点击「框选范围」后拖出区域，再点击「下载」通过 Overpass 下载选区的 OSM 数据。也可输入西、南、东、北坐标并定位到该范围。下载文件保存在用户的本地应用数据目录 `CartoLite/Downloads` 下。生成完成后会自动打开离线瓦片浏览窗口，也可用「查看瓦片」重新打开已有 XYZ 目录。栅格瓦片生成支持 0–18 级。

在 Windows 上生成自包含的 x64 发布目录：

```powershell
.\package-desktop.ps1
```

启动 `artifacts/CartoLite-Desktop-win-x64/CartoLite.Desktop.exe`。分发时请保留发布目录中的资源与运行时文件。

## 命令行

在发布包的 `win-x64` 目录运行。将下面的路径和边界参数替换成自己的输入。

```powershell
$inputFile = 'C:\path\to\your-map.osm'
$bounds = '<west>,<south>,<east>,<north>'
.\cartolite-cli.exe --version
.\cartolite-cli.exe render $inputFile --bbox $bounds --width 1200 --height 900 --output .\map.png
.\cartolite-cli.exe tiles $inputFile --min-zoom 12 --max-zoom 18 --output .\tiles --dry-run
.\cartolite-cli.exe tiles $inputFile --min-zoom 12 --max-zoom 18 --output .\tiles
```

- `render` 按 WGS84 边界渲染，宽高以像素为单位，最多 6400 万像素。选区与输出比例不同时以透明边距补齐。输出文件的父目录须已存在。
- `tiles` 输出 256 × 256 像素的 Web Mercator XYZ 瓦片，路径为 `{z}/{x}/{y}.png`，缩放层级支持 0 至 18。默认使用地图范围，可通过 `--bbox` 指定选区。
- `--dry-run` 仅统计瓦片数量。正式生成时使用新目录或空目录，按 `Ctrl+C` 可取消。使用相同参数加 `--resume` 可跳过已有瓦片。
- 展示导出的 XYZ 瓦片时，请在地图上清晰显示 `attribution.txt` 中的署名。 [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright)

## 开发与第三方资源

项目使用 WPF、SkiaSharp 和 NetTopologySuite。地图样式参考 OpenStreetMap Carto v6.1.0。CartoLite 使用自己的渲染和排版实现，样式覆盖与标注布局会与原版有所不同。 [OpenStreetMap Carto 上游源码](https://github.com/openstreetmap-carto/openstreetmap-carto/tree/v6.1.0) · [第三方资源说明](THIRD-PARTY.txt)

本地开发资料可放在 `.local/`，地图数据、参考资源和构建产物可分别放在 `samples/`、`reference/` 和 `artifacts/`。这些目录由 Git 忽略。
