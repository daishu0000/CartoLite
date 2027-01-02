# 地图数据与瓦片对比

- 生成或复查 CartoLite 瓦片时，使用与桌面应用相同的下载入口 `CartoLite.Core.OnlineMap.CreateClient()` 和 `OnlineMap.DownloadAsync(...)`（见 `src/CartoLite.Core/Download.cs`）。命令行审查可用临时 .NET 程序引用 `CartoLite.Core` 并直接调用这两个方法。
- 应用在 Overpass 中先查找选区内的 `type=multipolygon` 关系，再取回这些关系引用的成员 way 和这些 way 的全部节点，包括选区外的引用。用于对比的 `.osm` 必须保留这些引用。禁止用仅按 bbox 截取的 Overpass 查询、OSM `/api/0.6/map` 下载或来源未经核实的旧 `source.osm` 替代应用快照。
- 对比时按相同 XYZ 渲染，并记录输入快照与参考瓦片来源。发现水面、用地或建筑区域缺失时，先核对相关关系的 `outer`、`inner` 成员 way 及其节点引用是否齐全，再判断渲染行为。
