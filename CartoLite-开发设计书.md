# CartoLite 开发设计书

版本 0.1 ｜ 方案 B 已选定 ｜ 状态为设计交接，尚无可运行程序

## 1. 项目目标与边界

为 Windows x64 开发一个离线桌面地图渲染器。用户解压发布包，双击 CartoLite.exe，拖入本地 OSM 文件即可浏览地图并导出图片。普通用户无需管理员权限，无需安装 .NET、WSL、Docker、数据库或启动本地服务。首次运行也应允许断网。

**已决定采用方案 B**。程序自行解析 OSM、构建几何、匹配样式并绘图。以 OpenStreetMap Carto 为视觉参考，优先还原中国城区和校园的道路层次、建筑、水域、绿地和中文标注。允许与原版在标注位置、低缩放级别概化和细节上有差异。

首版只承诺打开未压缩的 OSM 0.6 XML 快照（.osm）、交互浏览、图层开关、基础中文标注和当前视口 PNG 导出。后续加入 .osm.pbf、磁盘缓存和批量瓦片。首版不做 OSM 编辑、在线底图、全球海岸线、完整 CartoCSS 解释器或原版 SQL 兼容层。不要把原版渲染服务作为回退依赖。

## 2. 在 Windows 新项目启动

建议新仓库为 D:\dev\CartoLite，盘符可换。把本文放在新项目根目录。原仓库只作开发参考，发布包中不能有硬编码的开发机路径。

原仓库在 Ubuntu 下的路径为 /home/kangaroo/dev/openstreetmap-carto，交接时 master 分支指向 0e52579ce1640ef48303ac54213a5a11edd03413。该提交经上游标签核对为 OpenStreetMap Carto v6.1.0，后续开发以该发布版为参考。tmp 中的本地数据可能不随 Git 克隆提供，请从现有工作区复制。

在 Windows 新项目根目录运行以下 PowerShell 可准备两个样本和一个对照瓦片。仅开发时复制需要访问 WSL。若新项目无法访问该目录，可通过资源管理器复制同名文件。

```powershell
$source = '\\wsl.localhost\Ubuntu\home\kangaroo\dev\openstreetmap-carto'
New-Item -ItemType Directory -Force -Path samples, reference | Out-Null
Copy-Item -LiteralPath "$source\tmp\caihong.osm", "$source\tmp\wuhanligong.osm" -Destination samples
Copy-Item -LiteralPath "$source\tmp\tiles-hubei-261002\17\107167\53857.png" -Destination reference\17-107167-53857.png
dotnet --list-sdks
```

开发机需要能构建 WPF 的 .NET SDK。建议使用 .NET 10，先在 Windows 确认 SDK 和 NuGet 包兼容性，记录实际版本。不要在最终用户电脑上执行开发环境安装。将 samples/、reference/、artifacts/、bin/、obj/ 和生成缓存加入 .gitignore，自动化测试的小型自制样本单独提交。

### 给新项目 Codex 的首个任务

> 阅读根目录的 CartoLite-开发设计书.md，按方案 B 在当前 Windows 仓库实现 M1。先检查 SDK、样本和依赖，创建解决方案、WPF 主窗口、解析与渲染模块和测试。用 wuhanligong.osm 打通从拖入到地图显示、缩放平移和导出 PNG 的完整流程。运行测试并发布 win-x64 自包含目录。说明运行方式、实测结果和未验证项。只读参考原 WSL 仓库，保留其现有文件。若样本暂不可用，用自制最小 OSM 样本继续实现。

## 3. 技术选型与工程结构

以下是推荐实现，依赖版本和性能以 Windows 原型测试为准。

| 部分 | 建议 | 约束 |
|---|---|---|
| 桌面 | C#、WPF、MVVM | 界面只负责输入、状态和展示 |
| 数据 | 首版用 XmlReader，PBF 阶段验证 OsmSharp | 流式读取，保留 64 位 ID 和 UTF-8 标签 |
| 几何 | NetTopologySuite、STRtree | 世界坐标建索引，视口裁剪后绘制 |
| 绘图 | SkiaSharp、SkiaSharp.Views.WPF | 先验证 CPU 绘制、原生库打包和中文字体 |
| 样式 | JSON、System.Text.Json | 默认样式随包发布，加载时校验 |
| 大文件 | Microsoft.Data.Sqlite、RTree | 延后引入，数据库完全由程序管理 |

```text
CartoLite.sln 或 CartoLite.slnx
src/
  CartoLite.App/          WPF 窗口、命令、进度、视口交互
  CartoLite.Core/         读取、几何、投影、空间查询
  CartoLite.Rendering/    样式、绘制顺序、标注、PNG
assets/
  styles/default.json
  symbols/  patterns/  fonts/
tests/
  CartoLite.Tests/        单元测试、合成 OSM、离屏渲染测试
samples/                  本机真实数据
reference/                本机对照图和原始样式
artifacts/                发布结果
```

App 引用 Core 和 Rendering，Rendering 引用 Core。Core 不依赖 WPF。预览、PNG 和后续瓦片共用同一绘制入口。建议明确以下接口职责。

- LoadAsync(path, progress, cancellationToken) 返回只读地图快照、范围和导入诊断。
- Query(worldBounds, zoom, visibleLayers) 返回候选要素。内存索引和后续磁盘索引共用此约定。
- Render(canvas, viewport, features, style, options) 绘制完整画面。禁止在绘制中读取原始 OSM 文件或访问网络。

## 4. 数据与渲染流程

### 4.1 从 XML 到几何

1. 检查根元素和版本，禁用 DTD 与外部实体。按 node、way、relation 和 ID 联合标识元素，ID 用 long。坐标按固定文化解析为 double。忽略与制图无关的用户、版本历史等元数据。
2. 保存节点坐标、带标签的点、路径节点引用和关系成员。文件读完后解析引用，兼容元素乱序。保留 name、name:zh、ref、layer、bridge、tunnel 等制图标签。
3. 按标签和几何联合分类。闭合的环岛道路仍为线，area=no 排除面。建筑、湖泊、公园等面需闭合且至少有三个不同顶点。缺点的线可分段，禁止跨缺口直连。残缺面跳过并计数。
4. M1 处理简单面。M2 按成员端点 ID 拼接 multipolygon，必要时反转方向，按包含关系将 inner 分配给最小的包含它的 outer。避免重复绘制成员的同类面，保留独立线要素。无效环记录原因。
5. 投影后建立要素包围盒和只读空间索引。初始视图优先使用有效的文件 bounds，缺失时用可绘制要素范围，四周留白。单点限制最大缩放，空数据给出提示。切勿用所有引用节点扩大已有有效 bounds。

### 4.2 投影与视口

统一使用 Web Mercator 和 XYZ，北朝上，左上角为原点。索引中存储归一化世界坐标，纬度限制在 ±85.05112878°。经度 lon 用度，纬度 φ 在公式中用弧度。

```text
u = (lon + 180) / 360
v = (1 - asinh(tan(φ)) / π) / 2
worldSize = 256 × 2^zoom
screenX = (u - centerU) × worldSize + width / 2
screenY = (v - centerV) × worldSize + height / 2
tileX = floor(u × 2^z)
tileY = floor(v × 2^z)
```

瓦片使用整数 z，索引限制在 0 到 2^z−1。先用 double 减去中心再转换为绘图库浮点数。用鼠标位置对应的世界坐标作为滚轮缩放锚点。WPF 逻辑单位与实际像素统一在绘制入口换算，避免高 DPI 下鼠标漂移。导出 2 倍分辨率时保留地理范围，同步放大线宽和文字。

### 4.3 样式与绘制顺序

首版手工提取常用规则。原版 project.mml 有 80 个图层，许多条件依赖 SQL 派生字段，不能仅靠解析颜色变量重现。每条规则记录来源、匹配标签、几何类型、缩放范围、绘制顺序和画笔。颜色按原值保存，线宽按缩放级别插值。以下仅为最小配置示意，建筑低缩放颜色已简化。

```json
{
  "version": 1,
  "background": "#f2efe9",
  "rules": [
    { "id": "water", "geometry": "polygon", "match": { "natural": "water" }, "fill": "#aad3df", "order": 20 },
    { "id": "building", "geometry": "polygon", "has": "building", "exclude": { "building": "no" }, "minZoom": 14, "fill": "#d9d0c9", "order": 30 }
  ]
}
```

| 原仓库文件 | 提取内容 |
|---|---|
| style/style.mss、style/buildings.mss | 陆地、水域、建筑色值和缩放条件 |
| style/landcover.mss、style/water.mss | 绿地、水面、水系分类和纹理 |
| style/roads.mss、style/road-colors-generated.mss、road-colors.yaml | 道路分级、描边、宽度、桥隧 |
| style/placenames.mss、style/fonts.mss、style/amenity-points.mss | 地名、字体、兴趣点优先级 |
| project.mml、openstreetmap-carto-flex.lua、functions.sql | 图层顺序和派生属性逻辑，按需改写为 C# |
| symbols/、patterns/、fonts/ | 按需引入，记录来源和许可，先验证 SVG 和字体支持 |

建议先画陆地、用地和绿地，再画水系、建筑、交通、图标和文字。交通按 layer 与桥隧属性分组，同层相连道路先批量画外描边，再画内芯，避免交叉口出现横线。不同层分别完成描边与内芯。固定排序键，确保重复导出稳定。

基础标注优先 name:zh，其次 name。先支持点和面内点，避免凹多边形质心落到面外。按重要性放置文字，维护屏幕碰撞框，添加浅色光晕。首版使用 Windows 可用中文字体并检测缺字。沿线文字、重复间距和跨瓦片避让留到后续。

### 4.4 响应、错误与缓存

- 读取和建索引在后台执行。展示当前阶段和计数，允许取消。新文件成功后再换掉旧地图，防止旧任务覆盖新结果。
- 平移缩放只查询带缓冲的视口，缓冲覆盖最大笔宽和标注。合并连续重绘请求，释放不用的 Skia 原生资源。
- 错误提示区分文件损坏、格式暂不支持、部分引用缺失和导出失败。诊断提供数量和少量元素 ID。导出覆盖已有文件前确认。
- PBF 阶段先测内存峰值，再决定切换磁盘模式的条件。缓存位于用户 LocalAppData 下的 CartoLite 目录，按源文件指纹、导入规则版本和缓存结构版本失效。临时库构建成功后再替换，允许清除和重建。仅修改颜色无需重新导入。

## 5. 里程碑与验收

| 阶段 | 交付内容 | 完成判据 |
|---|---|---|
| M1 最小闭环 | .osm 打开和拖放、自动定位、平移缩放、道路分级与描边、建筑、水域、绿地、PNG | 两个 XML 均可独立打开，视口导出与预览范围一致，断网可重开 |
| M2 首版发布 | 多边形孔洞、基础中文标注和避让、图层面板、取消与错误处理 | 合成内环无误填，中文可读，图层开关影响导出，干净 Windows 环境通过验收 |
| M3 扩大数据范围 | .osm.pbf、SQLite 缓存、索引与分级过滤 | 先验证武汉裁剪文件，再测湖北全省，记录首次导入、二次打开、内存和交互耗时 |
| M4 制图与输出 | 桥隧、铁路、POI、沿线标注、高清图、XYZ，按需增加 MBTiles | 多瓦片拼接检查道路和文字接缝，输出范围与级别可控 |

M4 的 XYZ 输出使用 z/x/y.png，先按多瓦片大图加边缘缓冲统一排版再切片。批量导出前显示预计瓦片数和空间占用，支持取消。若写入 MBTiles，注意将 XYZ 的 y 转为 TMS 行号。

建议先给 M1 预留约一周原型时间。首版排期在 M1 后结合实测修订。省级性能、安装包大小和视觉还原度均未实测，不能作为现有能力承诺。

## 6. 测试数据与对照方法

以下路径相对原 WSL 仓库。文件大小为交接时的字节数。

| 文件 | 字节 | 用途 |
|---|---:|---|
| tmp/caihong.osm | 600142 | 小范围快速回归，验证自动定位 |
| tmp/wuhanligong.osm | 2572050 | 校园、建筑、道路和中文标注 |
| tmp/myosm/hubei-261002-bbox-114.33_30.50_114.46_30.56.osm.pbf | 1540735 | 武汉局部 PBF，检查与对照瓦片的差异 |
| tmp/myosm/hubei-261002.osm.pbf | 55806861 | 省级压力测试，压缩大小不能代表运行内存 |

武汉理工 XML 声明的范围是西界 114.3336800°E、南界 30.5152200°N、东界 114.3546300°E、北界 30.5287800°N。以东经 114.344°、北纬 30.522° 为测试点，z17 应落在 XYZ 17/107167/53857。已确认原仓库存在 tmp/tiles-hubei-261002/17/107167/53857.png。更多瓦片范围见 tmp/render-hubei-tiles.sh，脚本只供参考。

做对照时按瓦片边界渲染，不能直接把测试点当瓦片中心。先对齐道路和建筑，再比较颜色、线宽和文字。XML 与湖北瓦片的数据时间和裁剪范围可能不同，先排查源数据差异。固定样式、字体、DPI 和输入文件后再做像素回归。

### 最低测试清单

- [ ] 投影原点 (0°, 0°) 映射到 (0.5, 0.5)，正反投影、极限纬度、武汉瓦片编号和缩放锚点通过测试。
- [ ] 合成 XML 覆盖乱序节点、超出 32 位的 ID、缺失节点、闭合道路、带孔面、空文件和损坏 XML。
- [ ] 连续切换两个样本、快速缩放、取消导入，旧结果不会覆盖新地图，界面可继续操作。
- [ ] 100%、150% 和 200% 显示缩放下检查文字、鼠标位置和导出尺寸。
- [ ] 记录测试机器、文件、加载时间、峰值内存、视口大小和重绘耗时。分别记录冷启动和热缓存。
- [ ] 在没有 SDK、.NET 运行时、WSL 和数据库的 Windows x64 环境，以普通用户断网测试中文路径、只读程序目录、打开与导出。

## 7. 构建、发布与交接

按上述工程名建好项目后，在解决方案根目录执行。以下为计划命令，本次交接尚未执行。

```powershell
dotnet restore
dotnet test -c Release
dotnet publish .\src\CartoLite.App\CartoLite.App.csproj -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -p:PublishSingleFile=false -o .\artifacts\win-x64
```

在 App 项目中将 AssemblyName 设为 CartoLite，配置样式及必要资源复制到发布目录。通过 AppContext.BaseDirectory 定位资源。确认发布目录包含 CartoLite.exe、Skia 原生库、所需字体和样式。先交付完整目录 ZIP，避免遗漏 DLL。运行时只在用户目录写配置、日志和缓存，导出写到用户指定位置。

发布前检查原仓库 LICENSE.txt、所选字体、图标、依赖和数据各自的许可条件，维护第三方清单。样本 XML 含贡献者元数据，默认不随程序分发。地图预览和 PNG 为 OSM 来源数据预留“© OpenStreetMap contributors”和来源链接，批量瓦片附来源说明。新项目保持离线，不上传文件或坐标。

每个里程碑在新仓库 README 记录实际构建命令、已支持要素、已知差异和样本截图。首次交付以用户能在 Windows 上独立打开自己的 .osm 并导出一张地图为准。
