# 扇贝的开源仓库 · Unity 2D 源码拆解合集 (Scallop-OpenSource)

面向 Unity 2D / URP 2D（像素风、俯视角模拟经营、RPG、沙盒建造）的**零业务耦合、可直接接入的底层技术模块合集**。  
所有模块均已剥离具体游戏业务逻辑与美术资源，仅保留泛用的核心算法、Shader/HLSL 与极简数据接口。

> 🔗 **姊妹开源项目（自制开源中文像素字体）**：[萌豆像素字体 CutePixel Font (16×16 & 12×12 平面版 + 原生 COLR/CPAL 3D 立体阴影版)](https://github.com/ASMALLSHELL/CutePixel-Font)

---

## 模块目录索引

| 编号与目录 | 核心解决痛点 | 关键算法与文件 |
| :--- | :--- | :--- |
| **[00-Common-Abstractions](./00-Common-Abstractions)** | 渲染层与游戏地图存档强耦合 | `IGrid2D` 只读网格接口 + `ArrayGrid2D` 开箱即用数组适配器 |
| **[01-DualGrid-Tilemap](./01-DualGrid-Tilemap)** | 传统 Autotile 需画 47 张转角图且接缝僵硬 | `(-0.5, -0.5)` 半格世界偏移双网格 + `SW/SE/NW/NE` 4 位掩码（仅需 15 张图） |
| **[02-Floor-Transitions-And-Normal](./02-Floor-Transitions-And-Normal)** | 2D 铺地砖像剪纸贴片、压草压岸石、平涂死光 | `4×4` 相位锁定与质数哈希、`0.5` 半格 `1/4` 象限掏空、`RGBA32` 水沙崖连通图、次级法线斜阳受光 |
| **[03-2D-Pixel-Water-Shader](./03-2D-Pixel-Water-Shader)** | 海/河/湖各自建网格浪费性能、倒影锯齿破碎 | 零额外网格同源像素水面（焦散/推进白沫/平静内湖自动分流）+ 整数纹素正弦折光倒影 |
| **[04-2D-SunMoon-Shadows-And-RoofLight](./04-2D-SunMoon-Shadows-And-RoofLight)** | 大量 `ShadowCaster2D` 掉帧、日夜切换影子瞬移 | 日/月双轨平滑投影求解器、零 `Light2D` 地面阴影、2.5D 立面宏法线与高度图软遮挡 |
| **[05-2D-Rain-And-Puddles](./05-2D-Rain-And-Puddles)** | 粒子系统下大雨几百个 DrawCall 与 GC 抖动 | 零 GC 动态网格批处理：全视口斜雨丝 + 双环透视椭圆涟漪严格固定 **2 DrawCall** |
| **[06-URP2D-TiltShift-DoF](./06-URP2D-TiltShift-DoF)** | 正交 2D 相机没有深度图，常规景深失效或糊成马赛克 | ~70 行 URP `ScriptableRendererFeature` + 艺术像素密度自适应 16-Tap 双环移轴散景 |
| **[07-PixelCamera-SmoothPan](./07-PixelCamera-SmoothPan)** | 点采样像素地面在慢速/斜向平移时纹理闪烁蠕动 | 亚像素连续位移累加器 + 渲染目标像素步长对齐 + 外部切镜自动重锚定 |
| **[08-Chunked-DirtyRect-Tracker](./08-Chunked-DirtyRect-Tracker)** | 大地图每帧全图扫描刷新耗时数十毫秒、暂停丢事件 | `16×16` 分块多游标版本号追踪器 `ChunkVersionTracker` + 写入自动标脏数组 `TrackedGridArray<T>` |
| **[09-URP2D-WorldAtmosphere](./09-URP2D-WorldAtmosphere)** | 2D 昼夜交替线性调暗像“蒙灰黑纱”、黄昏平淡、夜灯无光晕 | 上下午 10 节点钟表环境光梯度、`<35°` 晚霞暖阳与 `_WorldShadowTint` 阴影染色、4 重零资产运行时 URP Global Volume + `0.95` 低阈值路灯 Bloom |
| **[10-Procedural-2D-World-Gen](./10-Procedural-2D-World-Gen)** | 柏林噪声切出数十个碎孤岛、细胞自动机无海河、WFC 大图死锁 | 纯 C# 五步确定性世界管线：整数雪崩哈希 + 最大堆边界生长、东海岸渐宽大河双木桥与极坐标镜湖、干道寻优 + 高台落子 BFS 回滚、零存档分海河湖与五项出厂强校验 |
| **[11-2D-Pixel-Tree-Wind](./11-2D-Pixel-Tree-Wind)** | 像素树风场分带撕裂、整像素突跳、摆大被网格切平、挂果悬空与落叶无受光 | ~95 行 `PixelTreeWind.hlsl`：底部 25% 锁根 + `h²` 连续弯曲 + 跨树行进阵风、`±4px` 顶点外扩防切边、果簇同源偏移 + 零 `Update` GPU 阻尼采摘震动、动态宏法线受光飘叶 |
| **[12-2D-Pixel-Fish-Swim](./12-2D-Pixel-Fish-Swim)** | 2D 水下鱼影左右拉锯机械感强、转向穿过南北翻转穿帮、无摆尾弹性且多 DrawCall | 单 DrawCall 2D 流体脊柱波系统：5 大生物学原型（巡航/冲刺/慢游/鳗鱼/滑翔）、爆发-滑行-悬停推进、5 射线避岸与同屏避让、360° 无翻转俯视对称融合、HLSL 脊柱行进 S 波 + 转向 C 弯 + 浅滩水底投影 |
| **[13-2.5D-CharacterShadow-And-Occlusion](./13-2.5D-CharacterShadow-And-Occlusion)** | 零 `Light2D` 建筑影子盖错屋顶、主角移动像贴纸片、阴天地面物体发飘 | GPU `BlendOp Max` 2.5D `RHalf` 高度遮挡缓冲 + 4-Tap PCF、正交基底实时压扁角色影（走入建筑遮挡自动隐去）、16×16 分块 `1/16` 像素级接地接触阴影 |
| **[14-2D-Pixel-Meadow-Ecosystem](./14-2D-Pixel-Meadow-Ecosystem)** | 像素草地拼接发飘生硬、单调大绿块、草刺穿石板、静态不随风或夜晚无生气 | 四代演进完整管线：双网格南沿 `2px` 压暗、蓝通道枯荣偏色保高光、`16×16` 分块退让草花、`Alpha 1..128` 根部同频微风与昼夜蝴蝶萤火虫 |
| **[15-Safe-Binary-Save-System](./15-Safe-Binary-Save-System)** | JSON 存档臃肿、改 1 字节崩档、保存断电同时毁掉主档与备份、大地图存档掉帧 | 44B 防篡改包头（Magic+Version+Length+SHA256）、`DecodeBudget` 防 OOM、`Write→Flush→回读验证→File.Replace` 永不污染 `.bak` 原子落盘、毫秒级分离快照后台异步写盘 |

---

## 两种使用方式

### 方式一：直接拷贝所需文件夹（最简单）
每个编号目录都是独立命名空间（`Unity2DGems.*`）：
1. 如果你只需要单个独立模块（如 `05-2D-Rain-And-Puddles`、`06-URP2D-TiltShift-DoF`、`07-PixelCamera-SmoothPan`、`08-Chunked-DirtyRect-Tracker`、`09-URP2D-WorldAtmosphere`、`10-Procedural-2D-World-Gen`、`11-2D-Pixel-Tree-Wind`、`12-2D-Pixel-Fish-Swim`、`13-2.5D-CharacterShadow-And-Occlusion`、`14-2D-Pixel-Meadow-Ecosystem`、`15-Safe-Binary-Save-System`），直接把该文件夹拖进你的 Unity `Assets/` 目录即可编译。
2. 如果使用 `01-DualGrid-Tilemap` 或 `02-Floor-Transitions-And-Normal`，同时拖入 `00-Common-Abstractions` 即可。

### 方式二：Unity Package Manager (UPM) 按子目录安装
打开 Unity `Window -> Package Manager -> + -> Add package from git URL...`，填入仓库地址加 `?path=/子目录名`，例如：
```text
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/06-URP2D-TiltShift-DoF
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/09-URP2D-WorldAtmosphere
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/10-Procedural-2D-World-Gen
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/11-2D-Pixel-Tree-Wind
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/12-2D-Pixel-Fish-Swim
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/13-2.5D-CharacterShadow-And-Occlusion
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/14-2D-Pixel-Meadow-Ecosystem
https://github.com/ASMALLSHELL/Scallop-OpenSource.git?path=/15-Safe-Binary-Save-System
```

---

## 环境要求与开源协议
- **推荐引擎版本**：Unity `2022.3 LTS` 或更高版本（Shader 模块基于 **Universal Render Pipeline (URP) 2D**）。
- **开源协议**：[MIT License](./LICENSE) — 可自由用于个人或商业游戏项目。
