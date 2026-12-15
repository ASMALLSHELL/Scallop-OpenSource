# 15 · Safe Binary Save System (防坏档二进制存档架构)

面向 Unity / C# 独立游戏的**零第三方插件、零反序列化漏洞、防断电坏档**泛用二进制存读档方案。

---

## 一、核心 4 步工程架构

| 步骤 | 解决的核心痛点 | 关键类 / 方法 |
| :--- | :--- | :--- |
| **Step 01 · 44B 防篡改包头** | JSON 体积大且改 1 个字节就加载崩溃 | `BinarySaveEnvelope`（`4B Magic + 4B Version + 4B Length + 32B SHA-256`） |
| **Step 02 · 按序直写与内存预算** | 反射序列化重、恶意/损坏长度头撑爆内存 OOM | `IBinarySaveData` + `BinarySaveWriter/Reader` + `DecodeBudget` + 严格 `0/1` 布尔检验 |
| **Step 03 · 先写后换原子落盘** | 保存一半断电/崩溃同时毁掉旧存档与备份 | `SafeBinaryStore<T>`（`.tmp` -> `Flush(true)` 刷盘 -> 回读校验 -> 坏档不覆盖 `.bak` -> `File.Replace`） |
| **Step 04 · 后台异步零卡顿** | 大地图存档卡死主线程导致画面掉帧 | `AsyncSaveCoordinator<T>`（主线程毫秒级纯数据快照 -> `Task.Run` 后台写盘与哈希校验） |

---

## 二、快速上手（3 分钟接入）

1. 让你的存档数据类实现 `IBinarySaveData`：
   - 在 `WriteBinary` 按顺序写出字段；
   - 在 `ReadBinary` 按**完全相同的顺序**读回字段，新版本字段加一条 `if (version >= 2)` 即可平滑兼容老档。
2. 创建 `SafeBinaryStore<MySave>`，调用 `Write(slot, data)` 与 `Load(slot)`：
   - 主档任意 1 字节被破坏或写入中途崩溃时，会自动回退读取 `.bak` 完整备份，且绝不会拿损坏的主档顶替健康的 `.bak`。
3. 挂接 `AsyncSaveCoordinator<MySave>`，主线程调用 `RequestSave` 拍照后即可继续跑 60fps，在 `Update()` 中调用 `Poll()` 即可。
4. 直接运行 `Demo/BinarySaveDemoBootstrap` 即可在空场景中实测 JSON vs 二进制体积对比、1 字节篡改自愈与断电故障注入验证。
