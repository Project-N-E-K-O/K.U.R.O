# 加载优化指南（Loading & Performance Optimization）

> 场景切换 / 敌人生成时的卡顿问题说明与实施步骤。
> 相关现象：每次加载新地图、敌人生成时出现严重卡顿，但 profiler 平均负载正常（一次性主线程同步阻塞）。
> 楼层生成及节点职责的当前规范见 [HOTEL_FLOOR_SYSTEM.md](HOTEL_FLOOR_SYSTEM.md)。本文只规定加载与性能边界，不另设房间目录或生成流程。

---

## 0. 当前楼层加载链（2026-12-03）

原架构（Stage_2~5 整关场景，电梯/出租车 `ChangeSceneToPacked` 切换）→ 新链路（关卡推进体系，见 LEVEL_PROGRESSION_DESIGN.md）：

```
Stage_hotel.tscn（壳常驻：玩家/相机/管理器不重建）
  └─ StageGeneratorManager（统一 Catalog → StagePlan；装配/清理横向或网格楼层）
  └─ StageSession（候选缓存 → 校验网格已选场景或加载横版房间 → 提交同一方案）
  └─ ElevatorController（会话模式：选关 → 骑行 → 出舱 CommitPending——不再 ChangeScene）
```

**对加载模型的影响**：
- ✅ 关卡壳只加载一次（常驻），消除"整关重建"成本
- 加载对象是选定方案的 `RoomPaths`，不是整个目录。Grid 清单包含本次选中的样板、普通内容、首尾房和隐藏房；隐藏房不出现在电梯预览中。
- 后台资源加载不等于实例预热；Instantiate、入树、Spine 初始化及首次绘制仍可能产生主线程开销，需分别测量。
- 无 StageSession 场景可使用电梯的 ChangeScene 回退；酒店会话模式不得重复发起整场景切换。

**换关清场（ApplyStage 内,Regenerate 前）**：
- `StageGeneratorManager.ClearWorldRemnants()`：白名单整场清理 World 直属残留（房间/玩家/相机/P2 排除,其余 QueueFree）——覆盖所有**直连生成、未入组**的残留物（place 家具、OnThrowDestroy 效果物 HealItemA、家具破坏产物、敌人死亡家具体）,不依赖逐类追踪；`WorldItemSpawner.ClearStageWorldItems()`（组 `stage_world_items`）作全树兜底
- 玩家资产不回收（语义 = 关卡重置即清场）;全部为同步 QueueFree（帧末删除,不跨帧 await）——**不破坏 §3"生成是原子操作"原则**（相机/过场只依赖 Regenerate 后的就位状态）
- 注意：将来向 World 根新增持久对象须加入 `ClearWorldRemnants` 白名单

---

## 1. 卡顿根因

卡顿均为**一次性主线程同步阻塞**（非持续热点，profiler 平均负载看不出），按占比排列：

| 卡顿源 | 时机 | 机制 |
|---|---|---|
| **资源树首次加载**（大头） | 地图加载 / 敌人生成 | 房间场景、敌人 Spine 骨骼数据（1~3MB atlas）、家具纹理、材质 **首次实例化时才同步加载 + Shader 首次渲染才编译** |
| **建树 + C# _Ready** | 地图加载 | 数百节点一帧建树、各脚本 `_Ready` 初始化、物理注册 |
| **导航烘焙** | 地图加载后 1~2 帧 | 家具/屏障带 `navigation_polygon_source_geometry_group` → 防抖后**同步全场景 `BakeNavigationPolygon`**（主线程） |
| **运行时日志输出** | 全程 | 每家具/敌人生成打印多条（`RandomLitterPartDisplay`、`保存原始碰撞设置` 等）——日志 IO 本身有开销 |

---

## 2. 已完成的优化

### 2.1 启动预热：敌人 Spine + 材质 Shader（EnemyStageWarmer）

- 文件：`scripts/fx/EnemyStageWarmer.cs`（场景 Autoload：`scenes/managers/EnemyStageWarmer.tscn`）
- 机制：启动时静默实例化全部 14 个 `Enemy_*.tscn`（透明、渲染两帧后销毁）——把 Spine 数据解析 + 敌人材质 Shader 编译从"战斗中首次生成敌人"挪到开局
- 开关：`WarmOnReady`（默认 true）
- 注意：`GetViewport().GetCamera2D()` / `GetFirstNodeInGroup("player")` 在 Autoload（root）上下文不可靠——预热不依赖相机（无 Camera2D 时 CanvasItem 照常渲染，Shader 编译照常触发）

### 2.2 出租车进入酒店

呼叫时后台加载目标壳，壳就绪后由 StageSession 分帧预热网格首层的规划输入。缓存命中时直接复用，未命中时每帧最多同步读取一个房间，单个大资源仍可能造成帧耗时上升。网格规划需要从候选实例读取门位和占格，此时尚未产生选定的 RoomPaths。跳过演出仍等待资源就绪，等待期间云层保持覆盖。规划与装配仍由酒店在主线程完成，具体职责见 [酒店楼层规范](HOTEL_FLOOR_SYSTEM.md) 第 5 节。

### 2.3 旧 Stage_1~4 ChangeScene 链

- `ElevatorController` / `TaxiController` / `ChangeSceneStep`：切换前 `LoadThreadedRequest` 整关场景（后台线程）→ 等待 → `ChangeSceneToPacked`
- **缺口**：只预加载整关场景本身——房间池是**惰性解析**，房间资源树在运行时 Instantiate 才首次加载——卡顿大头未被覆盖（新链路下等同问题见 §5 Step 3）

---

## 3. 已撤回的优化（教训）

### 分帧生成房间（StageGeneratorManager `await ProcessFrame`）——已撤回

- 曾尝试每帧实例化 1 间房间摊平建树——**导致相机/过场异常**（A_begin 前相机停在原点、A_end 过场 zoom 失效）
- **根因**：`await` 把关卡生成从原子操作拆成跨帧流程——`CutsceneTrigger`（物理 `BodyEntered`）在生成期间触发 → 过场与生成并发 → 相机/区域/zoom 在中间状态被错误初始化；重定位提前 + `SnapToTarget` 的边界依赖也无法修复（Snap 会打断已接管相机的过场）
- **教训**：关卡生成是原子操作——相机/区域/过场依赖"生成完成 = 场景已就位"——**不要用跨帧 await 拆分生成流程**

---

## 4. 正确的加载优化原则

### 4.1 后台加载边界（Godot 官方模式）

| 操作 | 线程 | 说明 |
|---|---|---|
| 资源加载（PackedScene/纹理/Spine） | ✅ 后台 | `ResourceLoader.LoadThreadedRequest`（引擎内部线程池） |
| 实例化 / 建树 | ❌ 主线程 | 场景树操作非线程安全 |
| Shader 编译 | 主线程（首次渲染） | 后台加载不编译——需预热（渲染触发） |
| 手动开 Thread | ❌ 禁止 | 复用引擎的线程池，所有后台任务都要收尾 |

### 4.2 场景切换正确流程

```
1. 显示加载界面 / 遮罩（LoadingScreen）
2. LoadThreadedRequest(目标场景及依赖)   ← 后台线程
3. 轮询 LoadThreadedGetStatus，酒店壳就绪后再等待首层规划输入预热
4. ChangeSceneToPacked（主线程）——资源已缓存，切换瞬间成本 = 实例化（远小于加载）
5. 卸载加载界面
```

### 4.3 预加载原则（不用 Autoload 滥用 / 不用 preload）

- 酒店的加载由 `StageSession` 调度。网格复用规划已经读入的场景，横版按选定路径分帧读取。生成器消费加载结果，电梯读取加载状态。隐藏房设置、房间和小地图不得再各自预加载同一目录。
- **不用 `preload`**：编译时加载、启动即占内存、无法按需释放——用 `LoadThreadedRequest` / `ResourceLoader.Load`
- **Autoload 收敛**：保留真正全局的（SaveManager/PauseManager/UIManager），预热器等"启动执行一次"的组件应挂加载界面/场景内驱动

---

## 5. 实施步骤（待做，按性价比）

### Step 1：清理运行时日志（低风险，立即见效）——✅ 已完成

- ✅ 移除 `RigidBodyWorldItemEntity` 常态逐条打印：`保存原始碰撞设置`（每家具 `_Ready`）、投掷碰撞设置 3 处 trace（每次投掷 3 条）、`在落点销毁物品`（每次落地销毁）
- ✅ 移除 `RandomLitterPartDisplay` 逐条打印（每家具 `_Ready` 随机显示明细）
- ✅ 移除交互操作级打印（每次拾取/投掷必打，一次操作 ≈10 行）：
  `PlayerItemInteractionComponent`（投掷按键 5 连、take_up、TryHandlePickup 全流程 ~8 行、状态切换 2 行）、
  `PickupProperty`/`ItemPickupProperty`/`DroppablePickupProperty`（每次拾取 1~3 行）、`PlayerIdleState` 持握切换
- ✅ 保留：全部 `PushWarning`/`PrintErr`（仅异常路径触发）、`GameLogger` 系统日志、碰撞设置被改检测（仅异常触发）、
  初始化一次性打印（MainCharacter/PlayerItemInteractionComponent 启动确认）、攻击特效类打印
  （CriticalStrike 系列/SlowOnHit/MechGlove/DiscoFlashStun/CameraShake/EnemyAttackTemplate——按概率/条件触发非每击必打，用户确认保留）、
  低频事件日志（GameMemoryService session/P2SupportExecutor AI 决策）
- ✅ 移除 `EnemySpawnManager` 无条件打印：`Trigger ignored`/`Trigger entered by`（每次 body 进出触发器必打）；`LogSpawnEffectPositions` 开关默认值 true→false（该开关内的生成时序日志全部保留但默认静默——所有关卡实例本就显式 false，调试时临时开启即可）
- 未处理（可选继续）：`EnemySpawnConsole`（测试控制台工具）、`WaveSpawnManager` 每波次数条事件日志——量级低

### Step 2：导航烘焙统一 + 延迟（低风险）——✅ 已完成

- ✅ 新建共享静态类 `NavigationRebakeCoordinator`（scripts/core/）：统一 `RigidBodyWorldItemEntity` + `DestructibleObject` 的烘焙请求（两套重复的静态字段/递归烘焙/调度逻辑已删除，共 4 处调用点改为 `NavigationRebakeCoordinator.RequestRebake(this)`）
- ✅ 防抖 `Timer(0.0)` → debounce 窗口（0.5s）：窗口内新请求滑动续期，停顿 0.5s 后统一烘焙一次——地图加载时数百家具 `_Ready` 的连续请求合并为加载后一次烘焙
- 未做（可选）：多个 NavigationRegion2D 每帧烘焙 1 个（分帧烘焙）——当前地图加载卡顿大头已在 Step 3 资源预加载层面解决，烘焙分帧收益低，暂不实施

### Step 3：房间池资源预加载（核心，解决卡顿大头）——✅ 已完成（含骑行窗口）

房间定义统一来自 `StageGeneratorManager.Catalog`。隐藏房通过同一次规划进入清单。首层、正常换层和调试换层共用 `StageSession.LoadPlanAsync`。

- 网格直接校验 `GridLayout.PlannedScenes`，按同一批场景生成 `RoomPaths`，保持规划、预览和装配一致。横版和首层预热统一按路径分帧读取，房间本身不再逐个发出后台请求。引用的持有和清理见[酒店楼层规范第 5 节](HOTEL_FLOOR_SYSTEM.md)。
- 命中缓存时直接使用场景。冷读时 `RoomSceneLoader` 只在有终结器排队的新回收轮次等待一次，避免 Mono 在终结期间重新获取旧脚本资源。横版已选场景可在同一次酒店会话内复用，这会增加会话内常驻内存。网格同步规划的冷读时间需包含等待终结器的耗时。
- ✅ **骑行窗口**：SelectStage 启动待提交方案的加载；电梯播放 loading，等待 MinRideDuration 与 PendingReady，失败读取 PendingFailed；出舱 CommitPending 提交已选方案，不重新规划。
- 资源加载可减少首次 IO/解析等待，不能据此声称实例初始化或 Shader 绘制成本已经消失。敌人/粒子预热另走各自的生命周期，参见现有预热器及会话的加载互斥保护。

### Step 4：启动预热扩展（可选）

- 把 EnemyStageWarmer 的模式扩展到**地图/家具材质 Shader**（shadow/outline/scanline/hitflash）——消除切换时的 Shader 编译尖峰
- 或改为非 Autoload（挂加载界面/主场景内驱动）——遵循"Autoload 收敛"原则

### Step 5：验证

- 对比：优化前后，地图加载瞬间的帧时间尖峰（Godot Debugger → Monitors → Frame Time）
- 关卡切换期间卡顿是否被加载界面吸收；敌人生成是否顺滑
