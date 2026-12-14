# 14 · 2D Pixel Meadow Ecosystem（四代像素草地立体生态管线）

面向 Unity 2D / URP 2D 像素风项目的**零业务耦合四代草原演变完整实现**，从“纯平重复地砖”一步步演进为会随地形、肥沃度、地板建设与昼夜交替呼吸的活生态：

---

## 一、四代核心演进拆解

| 代次 | 解决什么视觉痛点 | 本模块工程解法 | 核心源码 |
| :--- | :--- | :--- | :--- |
| **GEN 1 · 双网格与 2px 立体唇边** | 普通平铺地砖接缝方正生硬，草坪贴地发飘无厚度 | `-0.5` 半格错位 Dual-Grid `16` 掩码拼图 + `MeadowBevelCompose2D`：北沿 `1.14x` 受光亮缘，南沿相邻土沙精确 `0.42 / 0.58 / 0.76 / 0.90` 四阶暗影压边（图集内边界防串色） | `MeadowBevelCompose2D.cs` |
| **GEN 2 · 蓝通道枯荣与高光锁定** | 大片草地绿得发假单一，传统叠加脏贴图容易弄糊手绘高光 | `MeadowNoise2D.DryGrassWeight` 双尺度确定性噪声写入 `_MeadowOccupancyMap.b`（复用蓝通道，零额外贴图槽），Shader 内 `LinearToSRGB` 后按 `w` 与微噪点向暖黄自然偏移并保高光 | `MeadowSurfaceController2D.cs` + `MeadowSurface2D.hlsl` |
| **GEN 3 · 16×16 分块花草与铺路退让** | 手工摆草进存档文件爆炸；铺石板或建房时草刺穿地板 | `MeadowDetailSpawner2D` 按 `Lushness` 为每格纯表现层生成 `3~5` 棵 `16px` 扎根小草与 `9` 种偏转噪声同色野花群（零存档消耗）；`16×16` 脏块刷新配合 `CanShow` 四角检测与沿坡内缩 `ScatterGrass`，铺石板即刻稳稳收起 | `MeadowDetailSpawner2D.cs` + `MeadowGridMap.cs` |
| **GEN 4 · Alpha 1..128 微风与昼夜生态** | 静态批处理草不会随风晃、晃动后采样错地色、夜晚缺生气 | `GroundFoliageWind2D` 将草根像素高度编码进顶点色 Alpha 字节 `1..128`（非植被保持 `255` 刚性）；顶点受大树同频阵风摆动，片元 `EvaluateMeadowSpriteAlbedo` 逆算草根坐标保根部同色；`MeadowAmbientLife2D` 白天蝴蝶访花(`TryPickFlower`)、入夜萤火虫荧光 | `GroundFoliageWind2D.cs` + `MeadowAmbientLife2D.cs` + `MeadowTerrainAndFoliage2D.shader` |

---

## 二、文件结构与职责

| 文件 | 职责 |
| :--- | :--- |
| `Shaders/MeadowSurface2D.hlsl` | 蓝通道枯荣偏色 `MeadowGrassAlbedo`、顶点 `1..128` 阵风弯折 `BendGroundFoliage2D`、逆算草根坐标 `EvaluateMeadowSpriteAlbedo` |
| `Shaders/MeadowTerrainAndFoliage2D.shader` | 零 `Light2D` 依赖的通用 URP 2D 地面/花草接收着色器（内置昼夜太阳辐射与法线计算） |
| `Runtime/MeadowNoise2D.cs` | 确定性雪崩哈希、两尺度 `ValueNoise`、肥沃度 `Lushness` 与蓝通道权重 `DryGrassWeight` |
| `Runtime/MeadowBevelCompose2D.cs` | 64×64 双网格图集南沿 `2px` 透视暗边合成器 + 零资产程序化双网格图集生成器 |
| `Runtime/MeadowGridMap.cs` | 抽象地形与占格接口 `IMeadowTerrainQuery` 及开箱即用 `16×16` 脏块追踪地图 `SimpleMeadowGrid` |
| `Runtime/MeadowSurfaceController2D.cs` | GPU `_MeadowOccupancyMap` 生成与全局风场/日照参数推送组件（支持 `[ExecuteAlways]`） |
| `Runtime/MeadowFoliagePiece.cs` | `MeadowPieceKind` 与 `MeadowSpriteBank2D`（支持挂载美术图集或程序化生成 `192×128` 完整花草与小动物表） |
| `Runtime/MeadowDetailSpawner2D.cs` | `16×16` 分块零存档草地野花散布器（含 `PickGrassCell` 岸边内缩、`CanShow` 让位与 `TryPickFlower`） |
| `Runtime/GroundFoliageWind2D.cs` | 将草根原生像素位置编码为顶点 Alpha `1..128` 并绑定 `_MeadowGroundWindBasis` |
| `Runtime/MeadowAmbientLife2D.cs` | 池化像素 Grid 对齐小动物（蝴蝶、蜻蜓、萤火虫、飞鸟群） |
| `Demo/MeadowEcosystemBootstrap.cs` | 零资源空场景自举演示脚本，一秒验证 4 代演进、铺石板自动退让与昼夜蝴蝶萤火虫 |

---

## 三、3 分钟快速接入

### 方式一：零资源空场景秒跑 Demo
1. 在任意 URP 2D 空场景建一个空物体，挂载 `MeadowEcosystemBootstrap`。
2. 点击 Play，即可看到自带 `2px` 立体暗边、肥沃枯荣分区、微风拂动花草以及飞舞蝴蝶的像素草原；调用 `SetFloorPlaza(true)` 或运行时把任意格设为 `SetOccupied(x, y, true)` 即可看到 `16×16` 分块实时收起草花。

### 方式二：接入你自己的游戏项目
1. 为现有地形实现 `IMeadowTerrainQuery` 接口（或直接使用 `SimpleMeadowGrid`），将道路、地板、建筑占格接入 `IsOccupied(x, y)`。
2. 挂载 `MeadowSurfaceController2D` 与 `MeadowDetailSpawner2D`，依次调用 `BindGrid` 与 `Initialize`（可将你项目的 `12×8` 花草精灵表传入 `CustomSpriteSheet`）。
3. 地面与花草材质统一选用 `Unity2DGems/2D/Meadow Terrain & Foliage`（或在现有 Shader 中 `#include "MeadowSurface2D.hlsl"` 调用 `BendGroundFoliage2D` 与 `MeadowGrassAlbedo`）。
4. 挂上 `MeadowAmbientLife2D` 并每帧调用 `Step(Camera.main, Time.deltaTime, solarHour)`，蝴蝶就会自动寻找 `TryPickFlower` 返回的真实野花坐标翩翩起舞。
