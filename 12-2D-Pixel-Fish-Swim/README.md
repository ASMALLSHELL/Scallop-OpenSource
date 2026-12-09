# 12 · 2D Pixel Fish Fluid Swimming & Spine Wave

面向 Unity 2D / URP 2D 像素风游戏的**单 DrawCall、零 GC、生物学级 2D 水下鱼影真实游动系统**。  
彻底告别“左右水平折返轨道 + 僵硬贴图翻转”，用 **5 大鱼类游动原型 + 爆发/滑行/悬停流体动力学 + 5 射线避岸 + 360° 零翻转俯视对称融合 + HLSL 脊柱行进波与浅滩水底投影**，让湖泊、河流与海岸里的每一条像素鱼影都活起来。

---

## 一、传统 2D 像素鱼的四大硬伤与本方案解法

| 传统做法痛点 | 本模块核心解法 |
| :--- | :--- |
| **左右 1D 水平轨道来回拉锯**，机械感极强 | 3 态流体动力学状态机（`Burst` 甩尾爆发 → `Glide` 指数阻力滑行 → `Hover` 慢摆悬停）+ 摆尾冲程微脉冲 `surge = 1 + 0.09 * thrust * |sin(TailPhase)|` |
| **360° 自由转向穿过正北/正南时贴图瞬间上下翻转穿帮** | 当 `|cos(heading)| -> 0` 时平滑启用 `topDownBlend`：收窄鱼身宽度并在片元里对鱼脊两侧做镜像对称融合 `symCore`，横向波与 C 弯乘以 `flip` 保证物理位移 $C^\infty$ 连续 |
| **整体刚性平移或只硬切尾巴两帧**，像塑料玩具 | HLSL 沿脊柱从鼻尖 `s=0` 向尾尖 `s=1` 传播真实行进波 `amp * pow(s, envExp) * sin(phase - waveK * s)` + 转向 C 形脊柱弯曲 `turnBend * (2.2*(s-0.45)² - 0.28)` |
| **游进岸边穿墙、鱼群重叠打架、每条鱼一个 SpriteRenderer** | 5 射线水体触须（`0° / ±33° / ±71°`）+ 岸距梯度自动居中 + 同屏避让 `SeparationRadius` + 所有可见鱼合批进 **1 个动态 Mesh（1 DrawCall）** + 浅滩水底 3D 投射阴影 |

---

## 二、5 大内置生物学游动原型（`FishSwimProfiles.SwimArchetype`）

| 原型 | 适用鱼类 | 波数 `WaveNumber` | 尾幅指数 `WaveExponent` | 运动性格 |
| :--- | :--- | ---: | ---: | :--- |
| `Cruise` | 鲤鱼、鲷鱼、鳜鱼、黄颡鱼 | `4.0` | `1.65` | 鲹科稳健巡航，尾柄发力均匀 |
| `Dart` | 金枪鱼、鲭鱼、三文鱼、草鱼 | `3.6` | `1.85` | 远洋爆发冲刺 + 长距离低阻滑行 |
| `Leisure` | 锦鲤、金鱼、小丑鱼、神仙鱼 | `4.3` | `1.50` | 观赏池慢游，高概率优雅悬停 |
| `Eel` | 鳗鱼、泥鳅等长条鱼 | `6.4` | `1.15` | 鳗科全身连贯 S 型行进大波 |
| `Glider` | 鳐鱼、比目鱼、鲳鱼 | `4.6` | `1.35` | 宽翼低频滑翔，偏深水潜行 |

---

## 三、文件结构与职责

| 文件 | 职责 |
| :--- | :--- |
| `Runtime/IWaterHabitatQuery2D.cs` | 极简只读水体查询接口 `IWaterHabitatQuery2D` + 开箱即用 `GridWaterHabitat2D`（自动 BFS 计算精确岸距并生成 GPU 水体遮罩与岸距贴图） |
| `Runtime/FishSwimProfile.cs` | 5 大生物学游动参数表 + 鱼种图集配置 `Profile`（原生支持 45° 斜向摆放的经典像素鱼图标，通过 `HeadAxis / DorsalAxis` 自动正交投影） |
| `Runtime/PixelFishShadowRenderer2D.cs` | 单 DrawCall 动态 Mesh 批处理与 2D 流体仿真组件（分区按需生成、视野滞后防闪烁、亚步长物理推进、5 射线避岸、鱼群避让、360° 零翻转投影，并内置 `Legacy1DRailPreview` 对比开关） |
| `Shaders/PixelFishShadow2D.shader` | 零外部依赖 URP 2D 着色器：严格图块钳位柔边采样（零串格）、脊柱行进 S 波 + 转向 C 弯、水面折光微晃、南北朝向对称融合、浅滩水底投影与水深自动调色 |

---

## 四、3 分钟快速接入

1. **拷贝或 UPM 引入** `12-2D-Pixel-Fish-Swim` 文件夹至 Unity URP 2D 工程。
2. **准备图集材质**：新建材质选用 `Unity2DGems/2D/Pixel Fish Shadow`，将你的像素鱼剪影图集（按 `N×M` 均匀格子排列，例如 `16×16` 单格的 `8×4` 图集）赋给 `_FishAtlas`。
3. **挂载并绑定水体网格**：
   ```csharp
   using Unity2DGems.PixelFishSwim;
   using UnityEngine;

   public class WaterFishBootstrap : MonoBehaviour
   {
       [SerializeField] PixelFishShadowRenderer2D fishRenderer;

       GridWaterHabitat2D _habitat;

       void Start()
       {
           int w = 64, h = 64;
           var kinds = new WaterBodyKind[w * h];
           // 填充你自己的地图水体分类（Lake / River / Sea / None）
           for (int y = 10; y < 54; y++)
               for (int x = 10; x < 54; x++)
                   kinds[y * w + x] = WaterBodyKind.Lake;

           _habitat = new GridWaterHabitat2D(w, h, kinds, originWorld: Vector3.zero, cellSize: 1f, seed: 2026);
           fishRenderer.Bind(_habitat);
       }

       void OnDestroy() => _habitat?.Dispose();
   }
   ```
4. **自定义斜向像素鱼图标**：如果你的鱼素材是常见 45° 斜向摆放的像素图标，只需在 `FishSwimProfiles.Profile` 中传入 `headTiltDegrees`（例如 `42f`）即可自动校正游向与脊柱波轴线，无需美术重新重绘正侧视图！
5. **一键前后对比**：运行后在 Inspector 勾选 `Legacy 1D Rail Preview`，可实时对比传统 1D 水平轨道鱼影与本方案 2D 流体脊柱波的巨大观感差距。
