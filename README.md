# CartoLite M2.7

Windows x64 OSM 0.6 XML 地图浏览器，支持离线打开文件和按需联网下载。克隆后按[构建与测试](#构建与测试)生成本地发布包。仓库不包含样本、参考数据或发布产物，文中 `artifacts/` 和 `reference/` 链接指向本地文件。

将 `artifacts/CartoLite-M2.7-win-x64.zip` 解压到本地，双击 win-x64/CartoLite.exe。请保留全部 DLL 以及 styles、fonts、symbols、patterns、poi 目录。无需单独安装 SDK 或运行时。

用「打开地图」选择 .osm 文件，或把文件拖进窗口。也可将文件路径作为唯一命令行参数。滚轮以指针为中心缩放，按住左键平移，「全图」回到文件范围。「导出 PNG」保存当前地图像素及署名，不含工具栏。读取期间可取消，读取失败保留上一张地图。底栏显示缺失引用和残缺面统计。

工具栏下方可分别开关用地、绿地与跑道、水系、建筑、道路、兴趣点图标及标注。关闭面图层同时隐藏该类面的名称，独立点名称受标注开关控制。图层选择在本次运行中保留。底栏显示当前标注数，鼠标悬停在导入统计上可查看跳过的关系 ID 和原因。

## M2.6 框选下载

点击「下载地图」或按 Ctrl+Shift+↓。有地图时从当前视野开始，空窗口默认定位上海陆家嘴。滚轮缩放、右键平移、左键拖动框选，也可使用「选择当前视野」。支持输入 WGS84 西、南、东、北四个边界值，例如 `121.495,31.230,121.516,31.244`，按 Enter 定位。

点击「下载并打开」获取当前选区的 OSM 数据，默认保存在 Windows 文档目录下的 CartoLite 文件夹，可更改保存目录。每次生成独立 .osm 文件，验证成功后打开。沿用本地渲染、图层和 PNG 导出。网络失败或取消时保留旧地图。下载上限为 25 平方公里、宽 1°、高 0.25°、解压后 64 MiB，建议从较小范围开始。

仅打开下载窗口时请求 [OSM 预览瓦片](https://operations.osmfoundation.org/policies/tiles/)，瓦片坐标体现浏览位置，按需缓存在 %LOCALAPPDATA%/CartoLite/Tiles，7 天后再次访问时更新。提交下载时向 [Overpass](https://overpass-api.de/) 发送选区边界，查询节点、路径、multipolygon 和相关成员。不会上传本地文件。服务可能限流或超时，跨界要素可能不完整。离线打开文件无需访问这些服务。

本机运行 52 项自动化测试，包含边界解析、错误响应、取消和重开。实际通过窗口下载上述选区并自动打开，显示 32 个要素和 7 条标注。发布目录为 artifacts/M2.6/win-x64。

## M2.7 批量生成 XYZ 栅格瓦片

在发布包的 `win-x64` 目录下运行。先预估数量，再写入瓦片。

```powershell
.\cartolite-cli.exe tiles .\lujiazui.osm --min-zoom 12 --max-zoom 18 --output .\tiles --dry-run
.\cartolite-cli.exe tiles .\lujiazui.osm --min-zoom 12 --max-zoom 18 --output .\tiles
```

- 从本地 OSM XML 离线渲染。默认使用文件声明的范围，缺省时按要素范围计算。可加 `--bbox "121.495,31.230,121.516,31.244"` 指定西、南、东、北。选区决定输出哪些完整瓦片，边缘不裁切。源文件范围外可能缺少地物。
- 层级为 0 至 22 的整数，包含起止层级。数量随层级快速增长，`--dry-run` 只统计，不创建目录。
- 输出为 Web Mercator XYZ 格式的 `{z}/{x}/{y}.png`，每张 256×256，Y 从北向南递增。按全球网格对齐的 4×4 大瓦片绘制，四周各留 128 像素缓冲区。相邻大瓦片独立排版，边界处文字仍可能重复或截断。
- 默认创建目录或使用空目录。按 Ctrl+C 取消后，在原命令末尾加 `--resume` 续生成。已有 PNG 按路径跳过，不核对内容。更换源数据、样式或版本后请使用新目录。
- 瓦片不叠印署名。展示地图时请在地图上清晰显示 `attribution.txt` 中的 [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright) 署名和链接。
- 退出码 0 表示成功，1 表示执行失败，2 表示参数错误，130 表示取消。

## 命令行导出 PNG

在 Windows x64 发布包的 `win-x64` 目录下运行：

```powershell
.\cartolite-cli.exe render .\lujiazui.osm --bbox "121.495,31.230,121.516,31.244" --width 1200 --height 900 --output .\lujiazui.png
```

选区按 WGS84 西、南、东、北输入，输出尺寸单位为像素，最多 6400 万像素。范围与图片比例不同时，用透明边距补齐尺寸。输出目录须已存在，程序会保留已有同名文件。此命令从本地未压缩的 `.osm` 读取数据，可离线运行。使用 `--help` 查看用法。

## Carto 样式基准

CartoLite 以 OpenStreetMap Carto **v6.1.0**（2026-09-10，提交 `0e52579ce1640ef48303ac54213a5a11edd03413`）为样式参考。后续移植以该标签的 CartoCSS 和图层配置为准。 [v6.1.0 上游源码](https://github.com/openstreetmap-carto/openstreetmap-carto/tree/v6.1.0)

开发时可将 [v6.1.0 源码归档](https://codeload.github.com/openstreetmap-carto/openstreetmap-carto/tar.gz/refs/tags/v6.1.0) 解压到仓库根目录下的 `reference/`，得到 `reference/openstreetmap-carto-6.1.0/`。

## 点符号

当前点符号使用 259 个原版 Carto SVG。缩放阈值、低缩放圆点或方块及分类图标来自本地 Carto 参考样式。图标和标注仍由 CartoLite 的排版器避让。

如需从本地 v6.1.0 参考样式重新导入点符号，在仓库根目录运行 `node scripts/import-carto-poi.mjs`。日常构建直接使用仓库内的 `assets/styles/poi.json` 和 `assets/poi/`。

## M2.5.2 绿地和兴趣点

参照 landcover.mss、amenity-points.mss、stations.mss 和 project.mml，按面积从大到小画用地。森林 #add19e、草地 #cdebb0、公园 #c8facc、灌木 #c8d7ab。z13 起按世界像素坐标平铺纹理，林地按 leaf_type 区分阔叶、针叶、混合、无叶及未知。z16 起显示单株树和树列，z18 增加树干。花园、果园、葡萄园和苗圃等使用各自图案。

新增 54 个原版 POI SVG、10 个纹理资源。支持无名点和面内图标。普通餐饮、商店从 z17 的圆点变为 z18 的分类图标。查看武汉商圈细节建议放大到 z18。图标与文字共用避让区域，分别开关，关闭图标后文字可能重新排布。关联建筑或用地关闭后该面图标也隐藏。底栏计数不含道路箭头。尚未覆盖全部分类、复杂访问权限及 Mapnik 放置规则。

共 44 项测试通过。最终 ZIP 在本机中文目录解压，启动两个样本并操作兴趣点开关。武汉理工在 z15.68 的图标数为 2 → 0 → 2，彩虹在 z16.72 为 8 → 0 → 8。发布包内样式、字体、纹理和图标与源文件哈希一致。未在无运行时的干净断网系统中测试。

[武汉理工](artifacts/preview-m2.5.2/wuhanligong.png) · [彩虹](artifacts/preview-m2.5.2/caihong.png) · [彩虹自行车租赁点](artifacts/preview-m2.5.2/caihong-detail.png) · [原版与当前版本](artifacts/preview-m2.5.2/green-poi.png)

对照图依次为 17/107170/53857、18/214340/107712、18/214339/107708。首张原版瓦片中有 17,599 个像素为森林、草地或公园的纯色，17,304 个在本地渲染同位置颜色相同，此结果只衡量这三种底色。第三张的顶部约 79 像素超出武汉样本声明的北界，因此商场内部分 POI 不在 XML 里。彩虹位于杭州，湖北参考瓦片不覆盖该地区。

[保留的 M2.5.1 发布包](artifacts/CartoLite-M2.5.1-win-x64.zip)

## M2.5.1 步道修正

按 roads.mss 和 functions.sql 区分 footway、path、steps、pedestrian。从 z14 开始按缩放和路面材质绘制虚线，台阶采用平头短划，步行街改用浅灰紫色路面。特殊桥隧描边及未铺装步行街纹理仍简化。28 项测试通过，覆盖两个样本以及 z17 虚线周期和低缩放隐藏。

[步道并排对照](artifacts/preview-m2.5.1/walking.png) 的三行依次为 17/107170/53857、17/107168/53856、17/107169/53854。原版湖北数据与 XML 裁剪范围不同，边缘地物可能缺失。[M2.5 原包](artifacts/CartoLite-M2.5-win-x64.zip) 已保留。

## M2.5 标注与对照

- 使用 Carto 随附的 Noto Sans 和 Noto Sans CJK JP 常规及粗体四个字体文件。中文优先 name:zh，其次 name。原字体和 OFL 1.1 文本在 assets/fonts，发布时原样复制。系统字体用于界面和署名。
- 参照 addressing.mss 和 project.mml，建筑从 z14 开始按扣除孔洞的屏幕面积过滤，z17 放开 3000 平方像素下限。建筑字色 #444、11 像素、22 像素换行阈值，使用 1 像素半透明光晕。按字素断行，数字和拉丁单词尽量保持完整。标注会跨越视口边缘。
- 参照 roads.mss，按路级选择字号、屏幕间距与光晕，拼接连续同名路段。按弧长逐字旋转，避让急弯和已有文字，平行道路抑制同名重复。z16 增加单行箭头和公交站方块，z17 使用公交站图标和蓝色站名。运动场颜色调整为原版 #88e0be。
- 当前使用 SkiaSharp 和手工移植的常用规则。与 Mapnik 的分词、行距、角度、标签优先级、同名间隔和跨瓦片布局仍有差异。高架遮挡按可见路面颜色近似判断，同色道路有局限。未覆盖全部 POI 和道路编号盾牌。更早版本的限制见下方历史记录。

### M2.5 实测

23 项测试通过。1000 × 720 逻辑像素、1 倍离屏渲染，两个样本均无缺字，图层切换恢复后像素一致。标注数包含路名，不计箭头和图标。

|样本|标注|沿线路名|多行标注|加载 ms|绘制 ms|
|---|---:|---:|---:|---:|---:|
|武汉理工|70|45|20|122.6|88.0|
|彩虹|26|20|3|15.2|15.3|
|武汉理工再次打开|70|45|20|63.9|13.2|

最终自包含 ZIP 解压到中文路径后分别打开两个中文文件名样本，1718 × 958 物理像素下标注开关将武汉理工从 64 条切换到 0 条，彩虹从 29 条切换到 0 条。未在无运行时的干净断网系统中验证。

[武汉理工全图](artifacts/preview-m2.5/wuhanligong.png) · [彩虹全图](artifacts/preview-m2.5/caihong.png) · [原版并排对照](artifacts/preview-m2.5/comparison.png)

对照图左侧为本地 reference/tiles-hubei-261002 的 16/53583/26928、17/107167/53857、18/214334/107714，右侧使用武汉理工 XML 在同一 XYZ 中心渲染 768 × 768 后裁出中间 256 × 256。建筑名和体育场换行接近，珞狮路和二环线标注位置、公交站名显示数量仍有区别。彩虹样本位于杭州，本地湖北参考瓦片不覆盖该地。运行下方测试即可重新生成对照图。

![Carto 与 M2.5 对照](artifacts/preview-m2.5/comparison.png)

## M2 实现与限制（历史记录）

[保留的 M2 发布包](artifacts/CartoLite-M2-win-x64.zip)

- Core 用 XmlReader 按元素读取 XML，保留节点、制图标签和关系成员。缺失引用会将道路分段。优先按 bounds 定位，缺失时按可绘制要素定位。以 Web Mercator 世界坐标构建 NetTopologySuite STRtree。
- Rendering 用 SkiaSharp CPU 绘制校园、绿地、水系、建筑、分级道路。分类在 Osm.cs，配色、z17 基准宽度、最低级别与顺序在 assets/styles/default.json。颜色参考本地 Carto，宽度和缩放简化。道路按层分别画外描边和内芯，部分跨层接头可见圆头。预览和导出共享 SKBitmap。
- App 用 WPF 处理交互与展示，合并重绘请求。数据只驻留内存，加载和索引在后台执行。无联网底图。暂不支持 PBF、磁盘缓存和批量瓦片。
- 多边形按节点 ID 连接路径，允许反向和多个外环，内环分配给面积最小的包含外环。对有效关系抑制成员重复面，保留独立线。缺失成员、无法闭合或拓扑无效时跳过整个关系。暂不展开嵌套子关系。
- 标注优先 name:zh，其次 name。使用点或面内点、中文字体、浅色光晕和屏幕矩形避让。地名及校园优先，缩小后按级别隐藏次要文字。需要 Windows 可用的中文字体，缺字会跳过并统计。暂不做沿道路排字或同名去重。
- 第三方说明见 THIRD-PARTY.txt。ZIP 不含数据、参考图或系统字体。示例地图数据 © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright)。

## 构建与测试

Windows x64，PowerShell 7，.NET SDK 10.0.405，SkiaSharp 3.119.1，NetTopologySuite 2.6.0。本机 SDK 仅解压到 .sdk，其他机器可直接用已安装的同版本 SDK。首次还原依赖需访问 NuGet。

```powershell
if (Test-Path .sdk/dotnet.exe) {
    $env:DOTNET_ROOT = "$PWD\.sdk"
    $env:Path = "$env:DOTNET_ROOT;$env:Path"
    $env:DOTNET_CLI_HOME = "$PWD\.cache"
    $env:NUGET_PACKAGES = "$PWD\.cache\packages"
}
dotnet restore -r win-x64
dotnet restore src/CartoLite.App -r win-x64 -p:SelfContained=true
dotnet restore src/CartoLite.Cli -r win-x64 -p:SelfContained=true
dotnet test -c Release --no-restore -m:1 -p:UseSharedCompilation=false
./package.ps1
```

打包脚本读取仓库内的 licenses/Carto.txt 和还原的运行时包许可，升级 SDK 后需核对脚本中的运行时版本。测试用自制 XML 内嵌在 MapTests.cs，存在 samples 目录时额外读取两个真实文件并生成下方预览。

## M2 本机验证

Windows x64 10.0.26300，Intel Core Ultra 7 251HX，17 项测试通过。合成样本覆盖反向拼环、孔洞像素、独立线保留、重复面抑制、缺失成员、中文优先与碰撞。两份真实样本分别切换六类图层，恢复后像素一致。合成场景在 1、1.5、2 倍下验证隐藏建筑后的 PNG 与预览逐像素一致。

下表为一次 1000 × 720 离屏绘制。要素数含命名点，峰值为测试进程累计工作集。首测可能包含初始化开销。

|文件|要素|标注|跳过关系|加载 ms|绘制 ms|峰值 MiB|
|---|---:|---:|---:|---:|---:|---:|
|wuhanligong.osm|1487|112|4|106.4|23.4|112|
|caihong.osm|233|18|0|14.8|6.1|117|
|wuhanligong.osm 再次打开|1487|112|4|61.4|10.2|127|

武汉理工样本的关系 7728026、10717504、20382959、20384775 缺少成员路径。彩虹样本的跑道内环可见。发布版窗口以 1718 × 958 像素显示，关闭标注后武汉理工从 101 条降至 0 条，彩虹从 20 条降至 0 条。彩虹使用最终 ZIP 解压后的中文路径验证。尚未在无运行时的干净断网系统中验收，未手动验证拖放、保存对话框或多显示器切换。

![武汉理工 M2](artifacts/preview-m2/wuhanligong.png)
![彩虹 M2](artifacts/preview-m2/caihong.png)

## M1 本机验证（历史记录）

[保留的 M1 发布包](artifacts/CartoLite-M1-win-x64.zip)

Windows x64 10.0.26300，Intel Core Ultra 7 251HX。10 项测试通过。以下为一次 Release 测试进程中按顺序测得的 1000 × 720 离屏结果，峰值为测试进程累计工作集。首测含初始化开销，未清空系统文件缓存，没有测量系统冷启动。

|文件|要素|加载 ms|绘制 ms|峰值 MiB|
|---|---:|---:|---:|---:|
|wuhanligong.osm|1264|87.8|37.4|101|
|caihong.osm|186|10.3|4.7|104|
|wuhanligong.osm 再次打开|1264|47.7|8.3|111|

发布版通过命令行加载武汉理工。最终 ZIP 解压到中文目录后加载彩虹.osm。两个窗口均响应，地图区域为 1718 × 1014，缺失引用与残缺面均为零。离屏测试在 1、1.5、2 倍比例检查导出尺寸及 PNG 解码像素与原帧一致。未实测资源管理器拖放、连续手动操作、保存对话框、多显示器切换及无运行时的干净断网系统。

[武汉理工预览](artifacts/preview/wuhanligong.png) · [彩虹预览](artifacts/preview/caihong.png) · [z17 同范围渲染](artifacts/preview/17-107167-53857.png) · [原版参考](reference/17-107167-53857.png)

![武汉理工](artifacts/preview/wuhanligong.png)
![彩虹](artifacts/preview/caihong.png)
