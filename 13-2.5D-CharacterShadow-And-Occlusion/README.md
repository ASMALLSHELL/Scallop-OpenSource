# 13 · 2.5D Character Shadow, Height Occlusion & Pixel Contact Shadows

面向 Unity 2D / URP 2D 像素风项目的**零 `Light2D`、零 `ShadowCaster2D` 完整 2.5D 日照遮挡与角色地面投影方案**。  
彻底解决俯视角 2D 游戏里的三大常见顽疾：**建筑影子错位盖住高屋顶、角色走动像“贴纸片”、物体在阴天或树荫下漂浮发飘**。

---

## 一、核心原理与解决痛点

| 核心难题 | 本模块工程解法 | 核心文件 |
| :--- | :--- | :--- |
| **建筑/大树影子“平铺纸片化”，矮墙把影子投到高屋顶上** | 仅 40 行的 GPU `BlendOp Max` 物理高度遮挡缓冲 (`RHalf`) + `Slope-Clip` 三角面预切分，高处永不被低处遮住 | `HeightOcclusionCaster2D.shader` + `SunVisibility25D.hlsl` |
| **手绘多方向角色影子费美术，且走进房檐阴影容易出现“黑上叠黑”** | 顶点按太阳正交基底 `across` 与 `_GemShadowSun` 直接把主角当前动画帧压扁斜投地面，片元里自动查 `EvaluateSunVisibility25D(foot)`，走进建筑阴影即刻隐去 | `CharacterGroundShadow2D.shader` + `CharacterShadow2D.cs` |
| **正午/阴天或室内外建筑与家具脱离地面“发飘”** | 16×16 空间分块批处理 `1/16` 格双阶像素级接触阴影（内紧实锚边 + 外过渡淡边），零模糊渐变、无每帧 GC | `ContactShadowBatch2D.cs` + `ContactShadow2D.shader` |
| **太阳转到黄昏水平角度时，影子无限拉长穿透屏幕** | `60%..100%` 二次柔化拐点钳位算法，黄昏柔和减速收尾，配合相机 `4`-单位对齐缓存，平缓移镜零闪烁 | `SunProjectionSolver2D` + `WorldSunOcclusion2D.cs` |

---

## 二、文件结构与职责

| 文件 | 职责 |
| :--- | :--- |
| `Shaders/HeightOcclusionCaster2D.shader` | 使用 `Blend One One` + `BlendOp Max` 把遮挡体 `(XY, heightZ)` 沿太阳方向投射到 `RHalf` 深度图中 |
| `Shaders/SunVisibility25D.hlsl` | `EvaluateSunVisibility25D(world, receiverLift)` 通用接收宏：依据 `_GemReceiverPlane` 算物理高度并做 4-Tap 双线性 PCF 比较 |
| `Shaders/CharacterGroundShadow2D.shader` | 零额外贴图的人物地面投影 Shader：正交基底侧向缩放 (`0.83`) + `EvaluateSunVisibility25D` 阴影区自动消隐 |
| `Shaders/ContactShadow2D.shader` | 像素风双阶接触影轻量材质，自动响应全局 `_GemShadowTint` 黄昏/月光色调 |
| `Shaders/SpriteLitOcclusion2D.shader` | 开箱即用 URP 2D Sprite 接收材质（支持法线强度、宏观底座法线旋转与 2.5D 日照遮挡，不依赖 `Light2D`） |
| `Runtime/SunProjection2D.cs` | 太阳轨迹/柔化投影求解器 `SunProjectionSolver2D` + 贴地到屋檐 `[0, Height]` 精灵三角面精确裁切 `OcclusionMeshBuilder` |
| `Runtime/OcclusionCaster2D.cs` | 挂在建筑、树木或障碍物 `SpriteRenderer` 上，提供物理高度、屋顶平面开关、接收器参数块与接触影底框 |
| `Runtime/CharacterShadow2D.cs` | 挂在任意主角/NPC `SpriteRenderer` 上，自动同步动画帧、脚底锚点与防裁切 `ExtrudedBounds` |
| `Runtime/ContactShadowBatch2D.cs` | `16×16` 世界区块合批静态接触阴影网孔生成器 |
| `Runtime/WorldSunOcclusion2D.cs` | 场景单点总控组件（支持 `[ExecuteAlways]` 编辑期实时预览） |
| `Demo/ShadowOcclusionDemoBootstrap.cs` | 零美术资产自举演示脚本，挂在空场景运行即可直接看到房子、木箱与走动小人的遮挡与接触影全套效果 |

---

## 三、3 分钟快速接入

### 方式一：空场景秒级看效果（Zero-Asset Demo）
1. 在空 URP 2D 场景新建一个空物体，挂载 `ShadowOcclusionDemoBootstrap`。
2. 点击 Play，即可看到程序化生成的像素小屋、木箱、草坪与漫步小人随太阳时刻转动投影，并在走入小屋阴影区时自动淡出地面影。

### 方式二：接入你自己的游戏场景
1. **放总控**：在场景中新建空物体，挂载 `WorldSunOcclusion2D`（可调节 `SolarHour` 看全天日照，或开启 `AutoAdvanceTime`）。
2. **给地面与场景精灵换接收材质**：为地面、建筑、树木选用 `Unity2DGems/2D/Sprite Lit Occlusion`（或在你的自定义 Shader 里 `#include "SunVisibility25D.hlsl"` 并调用 `EvaluateSunVisibility25D(worldPos)`）。
3. **标记建筑与树木**：在需要投射太阳影与接地影的物体上挂 `OcclusionCaster2D`，设置物理 `Height`（如平房墙高 `2.4`、矮箱 `0.8`）。
4. **给主角/NPC 加动态影**：在会走动的角色 `SpriteRenderer` 上直接挂 `CharacterShadow2D` 即可，支持任意步行序列帧自动贴地投射。
