# 酒店楼层生成规范与节点职责

更新日期：2026-12-11。本文件是 `Stage_hotel` 楼层、房间来源、网格地图与隐藏房生成的当前规范。`LEVEL_PROGRESSION_DESIGN.md` 保留历史设计背景；加载技术细节见 `LOADING_OPTIMIZATION.md`。新增功能和重构应以本文的所有权及调用方向为准。第11节记录本次已接入的挑战分组、玩法上下文和统一奖励接口；钥匙仍只保留后续讨论。

## 1. 单一职责与所有权准则

一个节点负责一个明确的业务功能，不等同于每个节点只能有一个方法。规划、加载、装配、交互和显示分别通过明确接口协作，不应让多个节点各自重做同一阶段。

1. **房间目录只有一个正式入口**：酒店通过 `StageGeneratorManager.Catalog` 获取 `RoomDefinition`。禁止在隐藏房设置、电梯、传送门、小地图或房间脚本中另设正式房间目录。
2. **配置提供规则，规划生成方案**：资源不查找场景节点、不实例化房间；规划结果通过 `StagePlan` 交接。相同方案从预览到装配保持一致。
3. **候选由上层提供**：`RoomSources.FromDefinitions` 按主题和 Grid 布局形成完整候选集合，保留全部房型。Contents、Begins、Ends、Hidden 是使用时的筛选视图，不是接口只允许传入的四个类型。`GridFloorGenerator` 消费候选，不自行查找 Catalog、StageSession 或 StageGeneratorManager。
4. **生成器拥有自己生成的节点**：负责创建、登记与清理同一批房间、墙体、遮掩、区域和小地图容器。其他模块通过生成器接口请求换层，不自行遍历删除这些节点。
5. **显示模块消费结果**：电梯面板不重新随机房型；小地图不推导空气墙、补造通道或生成隐藏房；按键提示不决定房间拓扑。
6. **房间负责本地玩法**：家具、敌人波次、战斗封锁、机关、奖励留在房间或其专用组件中。楼层生成器不删除家具，也不接管战斗波次。
7. **正式与测试共用算法**：Stage_test 只适配输入、提供测试覆盖和显示调试结果。禁止复制一套网格、隐藏房或墙体算法。
8. **扩展前先确定所有者**：说明输入、输出、状态归属、创建者与清理者，再增加字段或节点。调度另一个模块不等于接管它的内部职责。

## 2. Stage_hotel 当前场景结构

`scenes/Stage_hotel.tscn` 的根节点实际名为 `BattleScene`：

```text
BattleScene                         BattleSceneManager
├─ CameraZoneManager
├─ CutsceneManager
├─ StageGeneratorManager             持有统一 RoomCatalog
├─ StageSession                      持有 StageConfig 列表、当前楼层和候选方案
├─ BuildSelectionManager
├─ World
│  ├─ MainCharacter                  常驻玩家
│  ├─ Camera2D                       CameraFollow
│  └─ P2                             常驻同伴
├─ CanvasLayer
│  ├─ ColorRectTop                   过场上黑边
│  └─ ColorRectBottom                过场下黑边
└─ InitialLoadingCover
   ├─ Background                     首层加载遮罩
   └─ Message                        加载及失败提示
```

网格楼层装配时追加的主要结构：

```text
BattleScene
├─ World
│  ├─ MainCharacter / Camera2D / P2   保留原实例
│  ├─ Rooms
│  │  └─ Room_Rn_Cn                 GridRoomTemplate 实例
│  │     ├─ AreaSize / CameraZone / 本地墙深配置
│  │     ├─ 房间内容                GridRoomContent 实例
│  │     │  ├─ Environments / 家具 / 本地玩法组件
│  │     │  └─ HiddenEntrances       配置了传送锚点的内容场景才有
│  │     └─ WallCornerAnchors        生成的遮掩逻辑锚点
│  ├─ CBegin / CEnd                  目录选中的客制首尾房
│  ├─ Walls                         永久空气墙碰撞
│  ├─ WallVisuals                   外墙与对应遮掩
│  │  └─ DebugWallFills             默认关闭的空气墙色块
│  └─ InteriorWallVisuals           内墙、内墙遮掩及可破坏隔断
└─ GridFloorHUD
   └─ Minimap                       StageTestMinimap，共享组件
```

仅在配置了独立首尾房时创建 CBegin/CEnd。阶段切换通过原壳的 World 装配新内容，不重建玩家、P2 或相机。横向楼层的房间直接装配在 World 下。

## 3. 各节点和组件的职责边界

| 节点或组件 | 单一业务职责 | 接口边界 |
|---|---|---|
| BattleScene / BattleSceneManager | 战斗场景外壳与通用 UI、玩家数据衔接 | 创建/卸载 HUD、菜单、技能窗口，恢复玩家数据并展示楼层名称；不选房间、不生成网格 |
| StageSession | 一次酒店会话的楼层推进 | 维护当前楼层、候选/待提交方案、刷新和保底状态；请求规划、加载选定方案并调度换层；不自行抽房间、拼墙或画小地图 |
| StageGeneratorManager | 楼层生成的统一入口 | 持有 Catalog，创建 StagePlan，装配/清理楼层；横向使用原有拼接，网格委托 GridFloorGenerator；不处理电梯动画或挑战奖励 |
| GridFloorGenerator | 一个网格楼层的规划与运行生命周期 | 规划占格、主路、内容和隐藏连接，装配墙体/房间，切换当前房间、移交显示数据并清理生成物；不另查目录或执行敌人波次 |
| RoomRoutePlanner / GridRoomRoute | 房型排列与图路径计算 | 处理数据并返回结果；不访问 UI 或创建游戏节点 |
| ElevatorController | 电梯交互与动画状态 | 展示会话提供的选项、请求选择/刷新、等待加载、出舱提交；酒店模式不自行生成另一份方案或切换场景 |
| ElevatorSelectionPanel | 路线预览及选择界面 | 读取 StagePlan 并回传选择；不选择具体房间或计算网格 |
| CameraZoneManager | 相机区域、边界与目标缩放 | 接受区域注册和当前房间区域组，按玩家位置选择区域并维护战斗/过场优先级；不生成房间 |
| World/Camera2D / CameraFollow | 镜头跟随及镜头效果 | 按当前边界跟随目标，处理抖动/顿帧等镜头效果；不决定玩家处于哪个网格房 |
| CutsceneManager | 过场步骤的执行与接管 | 临时控制输入、相机、动画、黑边；不重写楼层方案，结束后归还控制 |
| BuildSelectionManager | 构筑卡牌与卡牌奖励状态 | Autoload 为唯一运行实例；监听升级、管理永久记录/保底/预约/排除/体验及选择窗口；房间只通过奖励接口调用，不参与生成 |
| World | 当前世界对象的容器与共同排序空间 | 容纳常驻角色及生成物；不承载额外的生成脚本 |
| GridFloorHUD/Minimap / StageTestMinimap | 地图探索信息的显示 | 消费房间定义、实际墙段、通道和当前房间；不生成墙体或决定入口类型 |
| GridRoomTemplate | 可复用的房间几何样板 | 提供占格尺寸、AreaSize、CameraZone、墙深和连接约定 |
| GridRoomContent | 房间内容及适配声明 | 提供地面、家具、玩法、独立墙面、传送锚点和 StandaloneNodes；不决定它被放在哪个网格 |
| GridRoomFloorVisual | 房间地面贴图显示 | Texture 提供普通地面，NorthExteriorTexture 提供北外墙反射版本；只消费生成器传入的北墙状态，不自行查询房间位置或墙节点 |
| WaveSpawnManager | 房间的波次推进 | 一波可同时启动多个 EnemySpawnManager；等待本波结束后进入下一波 |
| EnemySpawnManager | 单组敌人的生成 | 处理本组敌人候选、数量和生成位置；不决定整个楼层的房型 |
| BattleArena | 当前房间战斗期间的临时封锁 | 与波次联动；其封锁与永久空气墙分别管理 |
| HiddenRoomPortal | 一对装置的交互与安全传送 | 管理隐藏、等待清障、升起、就绪、下降状态；保留一次启动请求并检测清障/脚点入罐，经 CutsceneManager 隐藏并暂停玩家，检查落点后传送玩家/P2；通知生成器切换房间，不查找其他房间进行随机配对 |
| HiddenPortalPodVisual | 罐体动画与碰撞表现 | SpriteFrames 保存原序列帧，单个 AnimationPlayer 同步 front/back；显示独立的清障闪烁提示，切换升起圆挡与就绪的后/左/右三面挡墙。不决定交互、配对、落点或探索结果 |
| InteractionKeyHint / KeyHintPresenter | 通用涂鸦镂空按键显示 | 读取键位和原提示内容，绘制徽章与正文；各控制器仍管理显隐、资格、输入消费及业务状态。保留现有 Label/Button 引用，详见 INTERFACE_GUIDE.md 第五节 |
| InteractionBubblePresenter / InteractionBubble | 世界说明会话及纯显示视图 | UIManager按视口创建；来源提供BubbleAnchor、固定展示信息和确认委托，不通过Dialogic Timeline执行挑战或交易。职责与交互见CHALLENGE_ROOM_SYSTEM.md第19节 |
| WorldInteractionFocus | 世界说明候选仲裁和动作消费 | 比较来源的实际有效范围/距离，读取Presenter固定来源；不另设碰撞范围、房间目录或奖励资格缓存，不新增Autoload |
| PlayerInteractionRange | 世界装置的玩家实体范围状态 | 按Area2D与玩家组复用一个运行时子节点，由该Area拥有；缓存玩家PhysicsBody2D的进入/离开并发出RangeChanged，不检测玩家子Area，不显示提示或消费输入 |
| ProximityOutlineHighlight | 世界装置的靠近描边显示 | 与电梯等控制器消费同一PlayerInteractionRange，独立实例化材质；控制器通过SetFeedbackEnabled暂停忙碌反馈，不另建距离或子Area判定。四个接入源场景及按键关系见INTERFACE_GUIDE.md |
| DestructibleWall | 隔断的受击、动画与破坏通知 | 发出开放信号；配对隔断同步、通道状态由生成器管理 |
| ShopInventoryController | 单个商店房的商品库存 | 从 ShopCatalog 初始化一次商品快照；保留本房售出状态，不选择房间、不操作楼层或电梯 |
| ShopRoomDisplay / ShopProductDisplay | 商店地面商品展示与靠近购买 | 按本地 Marker2D 插槽展示 Offers，聚焦最近商品并提示当前交互键；购买调用 ShopPurchaseService，不自行扣钱、发奖或抽商品 |
| ChallengeRoomController | 一个房间的一次挑战 | 固定兼容词条集合、记录本房战斗事实，清场后逐项结算并向指定宝箱传入完成数量/难度；调度波次与封锁，不选房、不直接发奖 |
| BattleHUD / ChallengeHUD | 常驻HUD与单个挑战进度视图 | BattleHUD持有一个ChallengeHUD子场景并绑定同一玩家；视图读取匹配区域的ChallengeProgressSnapshot，位置字体在场景内编辑，不在各挑战房创建CanvasLayer，不重做计时或结算。详见CHALLENGE_ROOM_SYSTEM.md第22节 |
| RoomCompletionController | 穿越房的单次终点结算 | 监听独立GoalArea或已获准开箱事件，调用指定WaveSpawnManager停止生成，并按其记录处理本房敌人与攻击物；不运行词条、不接管宝箱发奖、不按BattleArena范围推测敌人归属 |
| CorridorGateController | 穿越房过道的局部出入口封锁 | 消费同一房间WaveStarted、WaveFailed和RoomCompletion.Completed；只控制明确GatePaths中的挡板，不创建BattleArena矩形空气墙、不接管波次或终点判定 |
| ChallengeConsole / WorldActionInteractable | 本地装置交互 | 显示当前按键与目标状态，最近目标消费一次按键；不判断目标成败 |
| RewardChest | 通用宝箱状态与掉落触发 | 管理解锁/打开一次，通过明确世界Marker调用LootDropSystem；不依赖挑战房或处理卡牌、金币规则 |
| RewardPickup / RewardLootContent | 固定奖励的世界展示与领取适配 | 弹出运动复用LootDropMotion，领取复用RewardDefinition；选择后放弃消耗，不重抽类型 |
| CollisionNavigationObstacle2D | 从实体碰撞形状同步导航阻挡 | 只维护自身导航轮廓与启停；重烘焙由 NavigationRebakeCoordinator 合并调度 |
| [运行调试栏](DEBUG_PANEL.md) | Debug 构建由 UIManager 创建，持有快捷键、掉落扫描器和临时数值 | 通过当前玩家的 StageSession.DebugStage 请求已有楼层，遵守切层锁，使用既有装配流程 |
| CanvasLayer / InitialLoadingCover | 过场黑边 / 首层加载显示 | 分别由过场与会话控制，不在 UI 节点内重做加载 |

`GridFloorGenerator.cs` 与 `GridFloorHiddenRooms.cs` 是同一运行对象的 partial 文件；拆文件用于组织网格功能，不是两个争夺房间状态的节点。未来若拆为独立组件，仍须通过显式参数和结果传递，不能各自维护另一份房间图。

`C_challenge_03`是使用既有房间来源装配的弹幕穿越房，不使用ChallengeRoomController或ChallengeChestAccess。WaveSpawnManager仍按其实际TriggerArea和WavePaths出场，统一记录本轮所有波次的SpawnedEnemies/SpawnedEnemyIds；CompleteEncounter永久关闭该实例的再次启动，停止其生成器并取消后续波次，释放其Arena持锁，不发送AllWavesCleared冒充逐波清场。EnemySpawnManager.StopSpawning只停止本实例尚未出场的任务，不销毁已生成敌人。RoomCompletionController是收尾请求者，敌人自行执行死亡/收益结算，EnemyAttackLifetime按生成来源ID清理世界攻击物；生成器、房间目录及楼层装配不参与终点判定。参数与场景节点见CHALLENGE_ROOM_SYSTEM.md第21节。

商店房仍由统一 RoomCatalog 选取。`C_shop_01/ShopInventory` 仅管理本房商品，引用的 ShopCatalog 是商品目录，与酒店房间目录无关。`ShopDisplay` 实例化通用 `shop_room_display.tscn`，其 Slots 下的 Marker2D 提供商品位置；商品不是免费拾取 WorldItem。显示模块只读取库存并调用 ShopPurchaseService，离开再进入不重抽；生成器不管理购买。现有地面、家具和其他锚点保持场景内的实际变换。

商店资源、概率、价格、选择确认事务和卡牌奖励规则见 [SHOP_SYSTEM.md](SHOP_SYSTEM.md)。Stage_test 直接复用 project.godot 注册的 BuildSelectionManager，不再添加第二个实例；Stage_hotel 场景中的同名实例受重复保护，会退出，实际构筑状态属于 Autoload。体验卡到期只读取 StageSession.CurrentConfig 的身份变化，独立测试没有会话时读取当前场景身份，不接管楼层推进或生成。

挑战与通用宝箱见 [CHALLENGE_ROOM_SYSTEM.md](CHALLENGE_ROOM_SYSTEM.md)。C_challenge_01 已在统一目录登记，正式网格和测试读取同一内容场景；其控制台、家具、波次、导航与宝箱由房间拥有，换层随内容子树释放。随机目标与奖励不会在进出房间时重置。钥匙暂不接入；谜题通过本地挑战的外部完成接口解锁同一种宝箱。

统一奖励见 [REWARD_SYSTEM.md](REWARD_SYSTEM.md)。商店与宝箱共用 RewardCatalog/RewardDefinition，已接入四张奖励CSV、动态购买锁定、多词条清场结算与挑战子类型分组。钥匙暂未实现，不等于已否决该设计。不得在楼层生成器中复制本地玩法、购买事务或奖励发放。

2026-12-09的“挑战宝箱、商品/奖励靠近聚焦自动显示说明，一次新动作确认开始/购买/领取”已按[挑战规范第19节](CHALLENGE_ROOM_SYSTEM.md)接入，不再要求宝箱先按一次键查看。UIManager按视口创建InteractionBubblePresenter，视图消费原来源的BubbleAnchor；WorldInteractionFocus只仲裁现有候选和输入消费，房间内ChallengeChestAccess、RewardPickup与ShopRoomDisplay继续负责资格和业务委托。楼层不管理说明、输入或Dialogic Timeline，也不复制房间目录；保留已有家具、检测区、动画和锚点变换。

## 4. 资源与统一房间来源

| 资源 | 职责 |
|---|---|
| RoomCatalog / RoomDefinition | 所有正式房间的资料：FloorTheme、LayoutKind、RoomType、ScenePath、预览名称/图标与 RouteTags |
| StageConfig | 楼层身份、主题、难度覆盖、楼层出口、路线模式和房型规则；Grid 模式引用 GridFloorConfig |
| GridFloorConfig | 网格尺寸、RoomTemplates、墙体集、随机空格范围、固定主路占格数、手动封边和隐藏房策略 |
| GridHiddenRoomSettings | 隐藏房目标数量、AccessProfiles 和默认可破坏隔断场景；不持有 Catalog 或 FloorTheme |
| GridHiddenAccessProfile | 连接方式、解锁条件、权重，以及传送/隔断场景覆盖 |
| GridFloorWallSet / 房间独立墙配置 | 楼层默认墙体和房间级覆盖；不改变房型目录来源 |
| StagePlan | 一次规划的选定结果；含加载清单与电梯预览，Grid 模式持有对应网格规划对象 |

正式来源链：

离线房间目录表使用统一CSV入口：Godot脚本编辑器运行`RunCsvEditor.gd`选择操作与“房间目录”，或`RunCsv.ps1 -Mode Export/Import -Scope Rooms`。`All`导出/回写均包含房间目录；RunCsv仅调度HotelRoomCatalogCsv，后者继续校验并维护同一个`hotel_room_catalog.tres`，不增设目录、不修改房间场景变换。CSV已登记ScenePath更新并复用原定义，未登记但有效的PackedScene路径创建RoomDefinition；整表校验通过后，已有和新增房间统一按CSV行顺序写入，未列出的旧房间按原相对顺序保留在尾部，不按缺行删除。仅顺序变化也需保存，相同内容和顺序重复导入不写盘。导入负责目录登记，不接管场景制作或网格几何校验。回写前保存Inspector改动，字段与失败语义见[CSV指南](CSV_EXPORT_IMPORT_GUIDE.md)。

```text
StageGeneratorManager.Catalog
  → 按 StageConfig.FloorTheme、LayoutKind 和房型筛选
  → RoomSources.Candidates（完整集合，可按任意 RoomType 查询）
  → 根据生成用途读取 Contents / Begins / Ends / Hidden 等视图
  → GridFloorGenerator.TryPlan
```

当前 Contents 包含 Combat、Challenge、Shop、Healing。普通房筛选采用排除结构类型的规则：Begin、End、Hidden、Boss 及固定 Boss 部件不进入普通池；已注册的新普通 RoomType 默认可参与。MiddleRoomRouteTag 只约束普通内容。所有房型均来自同一个目录，完整候选集合也保留固定结构类型。

新增普通房型时，在 RoomType 注册枚举、在目录登记 RoomDefinition 并配置对应场景/预览和抽取规则，无需修改候选传参接口。新房型仍需实现自己的玩法；若属于新布局结构，例如需要专用位置或独立生命周期的房间，则必须明确新的生成规则，不能只靠普通池自动推断。未定义的非法枚举值不会自动进入普通池。

目前 C 层配置：

```text
stage_2a.tres
└─ GridFloor → grid_floor_c.tres
   ├─ RoomTemplates → roomA_sample (1×1)、roomB_sample (2×1)、roomC_sample (1×2)
   ├─ FloorWallSet → floor_c_wall_set
   └─ HiddenRooms → hidden_room_c.tres
      ├─ MaxRooms = 1
      └─ AccessProfiles：可破坏隔断 / 交互传送，当前权重各为 1
```

正式 `hidden_room_c.tres` 的入口 Profile 为本资源内独立子资源，可分别调整正式权重。测试的 `test_hidden_room_c.tres` 使用测试 Profile，修改测试数量或权重不应影响正式楼层。装置与隔断场景继续复用。

### Stage_test 适配约定

- Stage_test 存在且可独立运行，不是酒店的运行入口。
- 它使用自己的 RoomCatalog 和 FloorTheme 调用同一个候选转换接口；目前 RoomCatalog 指向 hotel_room_catalog。
- 显式非空的 RoomContentScenes 覆盖整个测试普通内容池；已登记的场景按 ScenePath 关联同一目录的 RoomDefinition，保留房型、名称与图标。未登记场景兼容原来的 Combat 默认类型；Hidden 始终由目录独立筛选。显式 Begin/End 定义或场景覆盖对应首尾池。
- 当前测试显式普通内容池为 C_challenge_01、C_challenge_02。专用 scenes/tests/Stage_challenge_test.tscn 继承 Stage_test，仅覆盖为挑战内容池并关闭隐藏房，不复制生成脚本。其他目录房间可通过编辑 RoomContentScenes 或清空覆盖进行测试。独立首尾场景、A/B/C 几何样板和原网格参数保留。测试数量作用于策略副本，不回写共享资源。
- StageTest 的 Debug/EnableBattleHUD 通过 UIManager 接入既有金币、快捷栏 HUD；StartingGold 默认 100，仅设置测试玩家初值，不记收入。测试退出时只卸载自己创建的 HUD，不承担正式 BattleSceneManager 的职责。
- 改为完全使用目录时，清空对应测试覆盖字段即可。不得在测试脚本中新增第二套隐藏位置或墙体算法。

## 5. 楼层生命周期与交接

### 出击进度与同伴装配

- 正式酒店由 `StageSession` 在 `StageGenerated` 成功后提交本次方案的楼层。首关调用一次 `BeginRun(Progression)`，用当前存档的已选方案初始化导出的 `CompanionSkills`。换层清场按 `P2CompanionController` 类型保留常驻同伴、技能和冷却。无同伴时仍能记录有效进度。
- `StageGeneratorManager.MountedRooms(plan)` 提供已装配的实例及实际房型。线性层使用本次方案，网格层由 `GridFloorGenerator.MountedContents` 提供主路和支路的实际内容。生成器不修改战绩。
- 首层由 `FirstFloorProgress` 订阅当前房间实例，检查 `ProgressPlayer` 所在的 `RoomScope2D`。战斗房全部波次管理器清场才计入。挑战房按挑战成功、独立完成控制器或计时拉杆宝箱成功打开判定。换层清场前和会话退出时断开订阅。
- 主线从第二层起按最高有效 `Floor` 计算。隐藏层自动排除，出口和过渡层配置 `CountsForProgress = false`。调试切层沿用正常出击进度与星星结算，并写入当前存档。预览、加载失败及折返不会累加。
- 正式出击中玩家击败启用 `GrantsCompanionStar` 的计分精英时，每只记 1 颗星星。楼层进度只用于出击记录，通关不额外加星。阵亡、明确放弃并回家、通关共用 `SaveManager.FinishRun`，与出击历史一次写盘，按本局编号去重。

```mermaid
sequenceDiagram
    participant E as 电梯/首层入口
    participant S as StageSession
    participant G as StageGeneratorManager
    participant P as 规划器
    participant W as 当前 World
    E->>S: 请求路线选项或首层
    S->>G: CreatePlan(StageConfig)
    G->>P: 提供统一候选与规则
    P-->>G: StagePlan / GridLayout
    G-->>S: 缓存方案供预览
    E->>S: 选择方案
    S->>S: LoadPlanAsync(RoomPaths)
    E->>S: 出舱 CommitPending
    S->>S: 校验方案及加载结果，等待过场归还控制
    S->>G: 清理旧层并 Regenerate 同一份方案
    G->>W: 横向拼接或 GridLayout.Mount
    G-->>S: StageGenerated / StageGenerationFailed
    S->>S: 成功后记录历史、显示名称并揭开首层遮罩
```

- 电梯预览可创建多个候选方案；只有已选方案进入加载流程。加载失败保留可重选的流程，不悄悄换一套随机结果。
- 出租车呼叫期间先加载目的场景。酒店壳就绪后，`StageSession.WarmEntryAsync` 从该 PackedScene 的导出属性读取唯一的 StartStage 和 StageGeneratorManager.Catalog。仅对网格首层，复用 `StageGeneratorManager.GridSources` 预热规划需要读取几何的候选场景。未明确配置、来源不唯一或预热失败时沿用正常流程。住宅内不实例化房间、不创建方案、不抽取随机数。
- 出租车只持有本次请求，`ChangeSceneStep` 按目标路径消费。提前跳过时云层先盖满，再异步等待未完成的请求。持有资源引用直至目标 SceneChanged，保证酒店 _Ready 规划可复用缓存。首层网格装配在加载完成后再让出一帧，装配本身仍原子执行。
- `StageSession.LoadPlanAsync` 负责后台 PackedScene 加载与帧轮询；`Instantiate`、入树、物理和 UI 变更留在主线程。
- Grid 的 RoomPaths 是样板、房间内容及首尾房等所需场景的去重加载清单；RoomTypes/RoomNames/RoomIcons 是主路预览。两者不保证一一对应，禁止按同一索引互相配对。
- Grid 装配依次创建几何样板和内容实例、装配 Begin/End、配置固定墙、生成墙体/遮掩、配置地面状态，再挂载普通/隐藏房内容与传送装置。地面状态复用同一套墙体边界分类，不参与规划或改变墙体。
- 网格相机由生成器登记并移交当前房间的区域组，CameraZoneManager负责实际选区；普通样板保留一个默认CameraZone，固定Begin/End递归登记全部CameraZoneArea（包含CameraZone2及独立子场景内的电梯区域），默认CameraZone排在首位。固定房区域统一使用本地上下限，按各区域实际GlobalPosition.Y计算，不移动节点、碰撞或家具；实例区域名称由网格实例/占格和子区域序号唯一化。
- 跨房当帧根据玩家世界位置选区，房内每帧只检查当前组。重叠时保持仍覆盖玩家的区域，否则按场景顺序选中第一个命中区域。门口或房内空隙没有命中时，选离玩家最近的有效碰撞矩形，按世界距离比较到边缘的距离，等距按场景顺序决定。已停用的碰撞形状不参与选择。换房时仍以实际网格边界切换组。
- 覆盖判断和镜头 X 边界读取实际碰撞矩形的世界变换，镜头 Y 边界使用该区域的 CameraLimitTop/Bottom 配置。受管理组停用原物理区域自动切换，普通内容中的独立骨架信号不能覆盖网格选区。Stage_Global 同步当前所选区域，电梯离开网格后继续按所在固定房区域组选择，回到格内会重新激活对应组。
- 战斗临时区域与过场锁定优先于普通选区；锁定期间允许更新普通区域候选，但不写相机，战斗结束/过场解锁恢复当前候选。卸载网格先解除当前组，再注销全部生成区域。横向楼层继续使用原AreaEntered/AreaExited流程，生成器不复制相机区域选择算法。
- 房间装配时由生成器在房间根下挂载内部节点 `RoomScope2D`，随根节点释放。网格使用该实例的完整占格。固定首尾房还合并实际 `AreaSize` 矩形，并包含已登记的外接区域，避免跨越房内相机留白时丢失任务。横向楼层使用拼接时的左右边界。P2 指令与状态采集读取实际范围并按节点实例区分同模板房间。此查询不改变相机、选房或传送流程。独立场景可配置本地 `Bounds`，同一物理世界未配置范围时按一个房间处理。
- 隐藏房在形成加载清单之前规划，加入 RoomPaths，但不加入电梯主路预览。
- `StageSession` 负责调度清场；实际生成物由 StageGeneratorManager/GridFloorGenerator 清理。网格换层须释放生成的区域、墙体、装置与 GridFloorHUD。
- WorldItemSpawner 清理本层世界物品；CutsceneManager 生成组清理过场对象。不要为新功能再新增一轮遍历删除房间。
- 完整的中途续局、跨层返回并恢复房间战斗/家具/机关状态尚未接入；不能把会话缓存当成持久存档。

## 6. 网格规划规则

1. 从模板读取单格几何和可通行范围，再规划普通布局与内容。网格字段不直接取代房间实际几何。
2. Begin 位于最左列中间行；End 从最末列且非第一行的合法位置选取，兼顾主路长度奇偶性。
3. `MainRouteRoomCount` 表示包含 Begin/End 的唯一最短主路总占格数；2×1、1×2 大房间分别计两格。不是整个楼层的房间总数。0 使用 Columns。
4. 先满足主路与普通连通布局，再满足随机 blocked 数量约束并尝试合并大房间；合并后再次验证路径和占格数。失败使用有限重试，不无界重抽，不悄悄降低参数。
5. `RandomBlockedMin/Max` 是隐藏房追加前的普通布局随机空格数量。手动 BlockedCells 永久禁放；随后将随机 blocked 转成隐藏房，最终空格会减少相应数量。日志分别输出预留、隐藏与最终数量。
6. RoomTemplates 统一容纳不同占格样板。只有同时存在可用样板与相应尺寸内容，正式楼层才能生成对应大房间。
   C 层的 [回弹拉杆房](scenes/newlevels/C_challenge_04.tscn) 在正式目录与 CSV 中登记为 Grid / Challenge / Puzzle，占 1×2。竖向样板由 `grid_floor_c.tres` 提供。拉杆和临时开箱许可由房间实例管理，生成器只负责选房、装配和提供实例范围。布局与房型权重仍由楼层配置决定。
7. 主路的房型顺序在电梯预览时确定；装配沿用该方案。分支使用剩余普通房型候选填充，不进入电梯主路顺序。
8. 线性路线的场景路径去重与网格房间内容复用是不同约束。网格同尺寸/房型候选可在耗尽后复用，不能把线性全层去重规则套给整个网格。

## 7. 隐藏房与入口规则

隐藏房是同一楼层内部的额外空间；隐藏楼层是另一份 StageConfig。两者的配置、生命周期和入口协议不同。

- 隐藏内容只从 RoomSources.Hidden 中选择，目前限 1×1 GridRoomContent。入口所在普通房可以是 1×1、2×1 或 1×2。
- 只转化符合条件的随机 blocked 格，不占普通房间、主路或手动 BlockedCells。数量为尽力满足的目标；条件不足时少生成并记录原因。
- 先筛选当前可用的 AccessProfiles，再按 Profile.Weight 抽取；权重为 0 或配置无效的方案不参与。空方案列表兼容默认可破坏隔断。
- 当前支持 Doorway + Destroy、Teleport + Interact、Teleport + Mechanism。机关传送由外部机关完成后调用装置 `Unlock()`；未制作通用机关门内容，Doorway + Mechanism 不作为有效方案。
- 可破坏隔断需要有效公共墙段；保留大房间实际相邻占格来选择墙段。双面隔断共享连接状态，破坏一面后同步另一面，再开放该真实通道。
- 隔断导航占地来自 DestructibleWall 的实体 CollisionShape2D：ConfigureFootprint 调整后立即同步，OpenPassage 清除实体碰撞层后立即撤下导航障碍，并通过协调器合并重烘焙。生成器不另外维护一份导航尺寸，HitArea、美术尺寸和小地图均不作为该障碍的占地来源。
- 传送需要两端已登记且标签匹配的 HiddenPortalAnchor。一个源插槽只绑定一条连接；没有锚点的普通房不参与传送候选，生成器不会删除或挪动家具强行放置。
- 传送房不创建物理门洞或可破坏隔断，四面保持空气墙。传送连接和物理通道分别记录，不改变普通主路图。
- 当前普通房 C_combat_01/02/03/05、C_challenge_01/02、C_healing_01/02 已登记传送锚点，隐藏内容 C_hidden_01 同样登记。节点存在并挂载 HiddenPortalAnchor 脚本后，还必须将其路径加入房间根节点的 HiddenPortalAnchors；仅添加 HiddenEntrances 子树不会成为候选。装置位置使用 HiddenEntrances/TeleportAnchor 的实际组合变换，落点使用其 ArrivalPoint，允许在编辑器独立调整，生成代码和测试不固定中心或偏移值。场景内两个同名 ArrivalPoint 分别负责编辑位置和实例运行落点。
- 罐式传送常态仅显示 front 的 idle_hidden，back 隐藏。可启动时靠近只显示当前交互键（如 [E]），不显示装置描述、锁定、升起或入罐说明。按一次交互键提交启动请求：区域畅通则立即播放 up；存在物理障碍（含站在盖板上的玩家）则进入 WaitingForClear，保持原碰撞关闭，在罐体上方循环播放 WarmingB/warningB_001–005 闪烁提示。
- 等待清障仅在请求提交后每 0.1 秒检测一次，不要求玩家继续停留在交互范围；障碍移除后自动播放 up，无需再次按键，同时停止并隐藏闪烁提示。临时过场/输入接管期间保留请求并暂停升起；装置禁用、连接失效/重新锁定或发起玩家死亡/删除时取消等待。没有启动请求的装置不会因清障自行升起。
- up 的两层由同一个 AnimationPlayer 驱动；升起时启用圆形 LiftBlock。up 完成后停在末帧，撤下圆挡，启用 CabinWalls 的后/左/右碰撞，前侧开放。BackSort/FrontSort 分别提供玩家脚点前后的排序锚点，保留图像原来的实际位置与缩放。
- 场景内 InteractArea（提示）、LiftBlock（升起阻挡）、CabinWalls（三面边界）、EnterArea（脚点触发）、ArrivalPoint（目标落点）相互独立，可在编辑器调整形状和位置；调整罐体尺寸时同步检查这几项。HiddenEntrances 至装置的父级应连续开启 Y Sort，使 front/back 能与玩家一起排序。锚点应预留罐内与前方通路；当前 C_combat_01 的 FurnitureTableSquareA2 覆盖入口区域，玩家需先清理家具，或由房间作者调整摆放，生成器不自动移动这些节点。
- Teleport Profile 的 PortalScene 在规划阶段检查罐体所需节点（含 PodVisual、AnimationPlayer、两层 Sprite 和碰撞区域）；缺失契约节点的方案不参与抽取，避免装配时才产生空引用。
- 就绪后玩家脚点进入 EnterArea 时，两个方向共用CanDepart复查：源盖板排除入罐玩家自身及同行同伴后必须畅通，两端必须有安全落点，首次到达的目标盖板也必须可升起。未达标进入DepartureBlocked，保持罐体开启、循环Warming，不隐藏或暂停玩家，也不占用两端；每0.1秒复查，清障且玩家仍在入罐区时自动继续，离开立即取消。玩家身体碰到范围但脚点仍在外面不触发。校验通过后立即接管玩家/P2操作，但关门期间保持原显隐；HiddenRoomPortal.DepartureHideTime默认0.3秒，按源端AnimationPlayer的down播放位置达到阈值才隐藏玩家/P2，不使用独立计时器，也不全局暂停。设为0恢复立即隐藏，超出片长则限于动画末尾，跳帧跨过阈值也必须先隐藏再传送。玩家隐藏仍通过CutsceneManager登记，以便正常结束或中断时恢复；同伴恢复原有显隐。源端down播完后提交前再按同一规则检查；期间新增障碍则恢复可操作的清障等待。下降期间保留三面挡墙，不重新启用完整圆挡。
- Ready待机期间也每0.1秒检查罐体占地，不依赖玩家进入EnterArea。排除玩家与同伴，只要存在真实障碍就持续播放Warming；移除障碍自动停止。离开罐体只取消本次传送请求，若家具仍挡住罐体则保留待机警告，清障后不会把已离开的玩家自动传走。正常down开始时立即停止警告。ObstructionWarning绘制层设为10，高于街机根节点的2，避免警告被家具遮挡；保留作者设置的位置、大小、材质与颜色。
- 返程兜底只针对同一玩家此前已成功离开的目标端点：提交传送时在本端记录玩家实例身份，首次进入未知端点不能使用兜底。原房间盖板后来被家具占住而安全落点仍可用时，允许返回该落点，跳过受阻目标端的up/down并立即恢复显示和操作；不移除或挪动家具。落点也不可用时仍在当前端播放Warming等待，不把玩家放进碰撞体或墙中，也不允许带着不可用的返程落点离开。
- 提交后玩家仍隐藏且停在目标安全ArrivalPoint，先通知楼层并切换相机，再进入目标端ArrivalRising播放up。up完成后立即结束过场，由CutsceneManager恢复玩家显隐和原ProcessMode，同伴同时恢复原显隐及处理模式；此时玩家即可移动，房间检测、相机跟随及世界交互恢复正常。目标端进入ArrivalReveal，ArrivalRevealHold默认0.2秒，仅控制收尾前的视觉停留，然后独立播放ArrivalSinking/down，完成后回到idle_hidden。玩家不在罐内生成，也不重新实例化角色。两端保持占用直到收尾结束，防止重复入罐；冷却在收尾结束时重新起算，返程使用同样流程。收尾不再改变玩家位置、显隐或处理模式，也不结束随后启动的其他过场。
- 动画完成通过AnimationPlayer.AnimationFinished确认；节点被删除、装置失效或动画停止/超时均退出等待并释放占用。传送已经提交时保留目标安全落点，收回仍存在的到站罐体，恢复玩家及同伴原有显隐/处理模式；未提交则恢复源端开启状态。HiddenPortalPodVisual仅播放原up/down并切换原碰撞，流程状态、角色显隐与两端事务仍由HiddenRoomPortal管理。
- 入罐前及传送提交时都按玩家实际碰撞形状检查两端落点，必要时在设定范围内寻找安全位置；目标尚未启用的升起碰撞和舱壁也纳入检查，避免到站up将玩家套入碰撞体。ArrivalPoint 应位于目标入罐范围之外；两端共用一次传送的占用状态和冷却。清障等待期间不接管输入；删除任一端时释放占用，不让玩家永久隐藏或停用。
- 成功移动玩家/P2并清零速度后，由 Teleported 事件通知生成器执行 UpdatePlayerRoom(committedPortalTransfer: true)，在玩家仍隐藏时更新实际房间、探索记录和相机区域，再对位相机并播放到站动画。这个参数仅用于已提交的传送；正常逐帧房间检测在过场期间仍暂停。传送门自身不维护小地图或房间选择逻辑。
- 激活、解锁或破坏入口都不提前揭示隐藏房；实际进入后才显示房间名称/图标和探索结果。Minimap.DebugFullMap 只影响调试显示，不改变探索记录。
- 两种入口都启用不代表每层必定同时出现两种入口。传送还要求实际选中的来源房间登记锚点，并与合法随机 blocked 格相邻；正式配置默认目标 1 间，不得为满足入口比例悄悄替换已预览的普通房间。Stage_test 当前显式普通池为 C_challenge_02/03，拉杆房另有独立试玩场景；Stage_home 使用A主题线性路线，不执行网格隐藏房规划，酒店C层才消费 grid_floor_c 的隐藏配置。

## 8. 墙体、排序与房间内容

- 永久空气墙、视觉墙面、遮掩、可破坏隔断分别由其职责维护；小地图读取真实墙段和通道。默认墙面色块仅供 DebugWallFills 调试，不用它弥补错误的视觉判定。
- 网格永久碰撞体 `Walls` 由 GridFloorGenerator 在绑定时加入 `throw_blocking_wall` 组，正式楼层与 Stage_test 使用同一入口。投掷实体与轨迹预览通过 `ThrowWallCollision` 共用前视射线识别，兼容旧场景名 `AirWall`；非墙物理体从本次查询排除后继续查找，不因普通家具遮挡漏检。该标记不改变碰撞层/掩码、节点名称、墙段与门洞几何或可破坏隔断的受击流程，也不自动标记临时战斗封锁墙。
- 位置依照房间几何和 WallAnchor。保持原素材尺寸，排列占地与图像尺寸分开；不因房间尺寸变化随意缩放或截断素材。
- 使用 FloorWallSet 提供默认素材；房间自带的 GridWallVisual/FixedWalls 按其边界条件覆盖，不能通过复制一套生成脚本实现房间专属美术。
- 北外墙反射地面由 GridFloorGenerator 在墙体装配后统一配置。对每间房实际占格范围的北边界复用 ClassifyWallBoundary，只有 Exterior 才启用；仅有东西/南外墙、北侧内墙、随机留空或手动禁放格均不触发。2×1/1×2 大房间按整间房的最北边界判断，内部格线不算北墙；固定 Begin/End 与普通/隐藏房使用同一接口。
- 需要切换的 Sprite2D 挂载 GridRoomFloorVisual：Texture 保持普通地面，NorthExteriorTexture 显式配置对应反射贴图，不按素材名猜测、不新增另一套房间目录。当前 newlevels 的 C 房间已配置地面 A/B 对应版本。只替换实例贴图，不修改 Transform、Offset、Centered 或 Z 设置；未配反射贴图时保留普通地面。独立运行房间保持场景中的普通贴图。
- 家具、角色和需要互动排序的墙面/遮掩使用统一的世界层约定与自身排序锚点。Environments 放地面等背景，不应只因父节点改变而把交互对象丢到另一组排序中。
- GridRoomContent.PrepareForGrid 只移除 StandaloneNodes 中显式登记的独立运行骨架；家具、WaveSpawnManager、TriggerArea 等内容保留。
- 战斗触发按 TriggerArea 所属的 RoomScope2D 实例核对进入者当前世界位置。WaveSpawnManager 和 BattleArena 在延迟执行时复核，EnemySpawnManager 的独立触发在启动前复核。换层或传送后过期的入区事件不消耗首次触发机会。没有房间范围的独立场景沿用原本的区域触发规则，显式启动波次不受影响。
- 房间的临时战斗封锁可按 BattleArena 范围执行，不要求楼层生成器重新规划随机门洞。
- 战斗封锁的玩家准入由 BattleArenaBoundary 本地管理：敌人始终受墙体阻挡，房外或跨在门槛上的玩家暂时忽略本组墙，身体所有启用碰撞形状完整进入 ArenaRect 并满足 PlayerEntryInset 后才锁定。已入场者靠近内侧边缘不会解除锁定；整个身体已越过外墙（例如传送）时重新准入。清场或卸载时移除本组碰撞例外，不修改玩家全局碰撞层或其他房间的封锁。BattleArena.AllowPlayerEntryFromOutside 默认启用，PlayerEntryInset 默认12像素；关闭该选项恢复立即双向封锁。既有 BattleArenaManager 使用同一边界组件，也遵循默认准入规则。检测使用物理体 ShapeOwner 的实际世界范围，不使用美术、HitArea 或楼层目录；玩家组候选每0.25秒更新，已登记玩家按物理帧更新入场状态。

## 9. 线性路线、预览及隐藏楼层

- Ordered 按 RoomSequence 生成；RandomMiddleRooms 按主题、MiddleRoomRouteTag、MiddleRoomCount、MiddleRoomRules 和连续限制规划。普通战斗统一 Combat，谜题与战斗挑战统一 Challenge。
- 普通随机路线使用 Begin/End 候选池。RoomDefinition 的 ElevatorPreviewIcon 优先显示，名称为空时回退房型文字；End 可以填写 Boss 名称/图标。
- F 层继续使用 Begin → Boss 左翼 → 中枢 → Boss 右翼 → End 的固定组合，左右翼沿用既有运行时角色路径和接缝约定；电梯可汇总展示中枢资料。
- 隐藏楼层通过 IsHiddenFloor、RequiredRoomKeyItemId、RequiredStoryFlag 或 UnlockHiddenFloor 控制资格；塌陷入口可配置 FallRegion.HiddenFloorDestinations。房卡场景为 scenes/items/room_key_hidden_a.tscn。
- 隐藏楼层标题读 DisplayName，出发提示读 ElevatorLabel，AI 描述读 LevelDescription；未知路线仍可显示“？？？”。
- 电梯刷新支持 RandomMiddleRooms 与 Grid，使用新版本方案，失败保留旧方案；提交换层期间拒绝刷新。Ordered 不刷新。
- RoomTypeRule 的 Weight、MinCount、MaxCount 与 MaxConsecutiveRoomType 由路线规划器处理。跨楼层缺席保底由 StageSession 保存，目前只统计符合条件的非隐藏 RandomMiddleRooms 楼层，不统计 Grid 或 Ordered。
- 保底、路线刷新序号和候选缓存属于一次酒店会话，尚未写入完整的酒店中途续局存档。

## 10. 修改后的必要检查

1. 酒店 Catalog 新增同主题 Grid/Hidden 定义后可成为隐藏候选；线性、其他主题及非 Hidden 定义不会混入隐藏池。
2. Hidden/Begin/End 不进入普通内容池，MiddleRoomRouteTag 不错误限制首尾或隐藏候选。
3. 相同方案的电梯预览与实际主路一致；隐藏内容参与加载而不出现在预览中。
4. 酒店两种入口均能生成并使用；传送房封闭、双向配对、提示改键及安全落点正确。
5. 1×1、2×1、1×2 普通房旁的可破坏隔断维持正确公共墙段和双面状态；手动禁放格/封边继续生效。
6. 换层后不残留旧门户、碰撞、相机区域、探索状态或 GridFloorHUD；回到横向楼层与再进入网格楼层都正常。
7. Stage_test 的显式测试覆盖保持有效；测试数量和权重不改变正式配置。
8. C# 构建通过；涉及生成行为的改动还需运行 Godot 场景检查。将功能断言结果与引擎退出异常分别记录，不以“已打印成功”代替正常退出验证。
9. 北外墙房使用对应反射地面，只有东西外墙及北侧留空的房间保留普通地面；普通房、隐藏房、大房间及固定首尾房均遵循同一判定，贴图切换不改变已有场景变换。
10. 战斗封锁准入回归：`RunChallengeChecks.ps1 -CombatTriggersOnly -Rendered` 已通过39项（重复房间触发隔离、四边/门槛/斜向入场、入场锁定、敌人封锁、多房间例外隔离、传送重入、清场清理与关闭选项）；`-ObjectivesOnly -Rendered` 已通过307项挑战/波次检查，两项进程均正常退出。日志分别保留在 `.godot/challenge-check/combat-admission-*.log` 与最近的 `runner-*.log`。
11. `RunHiddenPortalChecks.ps1 -ConfiguredPool` 专项读取 Stage_test 当前候选池，以固定种子和仅传送方案验证装配及入罐传送，不替换其房间候选。此前图形运行完成过19项功能断言和到站截图，完整进程退出仍有原生引擎崩溃，未计为整项回归通过；最近真实候选池检查也未完整通过，因此本轮双向安全规则以第12项专项结果为验证依据。图形日志保留在 `.godot/hidden-portal-check/configured-grid-*.log`，既有现身截图为 `arrival-grid-reveal.png`。原基础罐体检查仍有旧接近位置对应的提示显隐断言失败，专项不会将其计为通过；正式素材的交互区及盖板范围应按当前碰撞形状读取。
12. `RunHiddenPortalChecks.ps1 -ArrivalOnly` 使用正式罐体时间线及按实际缩放还原的玩家碰撞，288项检查通过且进程正常退出。覆盖入罐立即锁定操作、down播放至DepartureHideTime才隐藏、0.3秒前暂停不提前隐藏、跳帧与超出片长配置、中断前后恢复原显隐与操作，以及双向入罐复查、升起待机未入罐即显示障碍警告、正式街机碰撞与提示层级、玩家/同伴不误报、移走家具自动清除提示、离开取消请求但保留真实障碍提示、清障自动续传、提交时源/目标新增障碍、出发前返程落点检查、首次到达不得跳过动画、仅已成功离开端点允许返程兜底、返回落点也被堵时继续等待，以及现身即移动、独立收尾、新过场控制权、节点删除和动画超时恢复。日志为 `.godot/hidden-portal-check/arrival-*.log`。
13. `RunCameraRoomChecks.ps1` 通过 34 项隔离检查。从 B_begin_01 与 Loading_elevator 读取真实区域形状、变换和参数，使用正式 MountFixedRoom、UpdatePlayerRoom 和 CameraZoneManager 验证双向过门、门内空隙、禁用与恢复区域、世界 Y 偏移、嵌套电梯、重复实例、重叠、战斗与过场优先级。另在 Stage_hotel 加载 stage_1a，隔离战斗和过场触发后按实际 GridConnection 两侧的 9 个位置往返，确认只在格边切换到相邻房间。
    额外重跑`RunHiddenPortalChecks.ps1 -ArrivalOnly -SkipBuild`未通过：在`HiddenPortalHideTimingProbe.cs`的“delay preserves an originally hidden companion before and after the hide point”断言处退出1。此基础样本未创建CameraZoneManager，不属于网格相机组检查；保留为未解决的额外回归结果，不能沿用第12项历史288项结果宣称本轮通过。日志为`.godot/hidden-portal-check/arrival-stdout.log`与`arrival-stderr.log`，本次未修改传送实现。

## 11. 挑战分组与统一奖励接口（2026-12-05）

本节接口已接入。业务细则分别在 CHALLENGE_ROOM_SYSTEM.md 第9节、SHOP_SYSTEM.md 第7节及 REWARD_SYSTEM.md 维护；不另加全局发奖或挑战节点。

| 内容 | 当前负责方与边界 |
|---|---|
| 战斗/谜题子类型元数据 | RoomDefinition.ChallengeKind（Combat/Puzzle），仍属于 Challenge，不新增第二份房间目录 |
| 子类型权重与房型限制 | StageConfig.CombatChallengeWeight/PuzzleChallengeWeight；先按有效候选选房型，再选子类型与具体场景，零权重子类型不进入候选；不由控制台或装配时重抽 |
| 预览与实际内容 | 子类型及具体场景在 StagePlan 规划阶段固定；原主路预览、分支填充、几何适配和测试覆盖继续使用明确输入 |
| 楼层难度上下文 | StageConfig.ChallengeSettings；Grid 规划保存副本，线性/网格装配前显式传给房间，留空使用房间自己的Settings；不由房间反查会话，负楼层不直接相乘 |
| 多词条与一次挑战结果 | ChallengeRoomController 或其本地模型记录事实、清场后结算，消费难度上下文；StageSession/GridFloorGenerator 不处理玩家受伤、家具或反制判断 |
| 奖励概率与来源策略 | 由统一奖励/宝箱配置及其结算入口负责；挑战传入完成数量和难度上下文，不自行复制奖励池或直接操作钱包 |
| 动态商店购买资格 | 奖励提供只读条件，ShopRoomDisplay 负责通知缓存与显示，ShopPurchaseService 成交复查；楼层会话不遍历商品判断锁定 |
| RewardCatalog | 只管理奖励定义和稳定 ID，与 StageGeneratorManager.Catalog 的房间目录分属不同业务；不持有房间或玩家运行状态 |
| 可选钥匙 | 若之后接入，由玩家资源/交互模块管理余额和一次消耗，宝箱管理一次打开；不改变路径、探索或房间生成所有权 |

候选接口继续传入完整房型集合。子类型筛选不得丢弃 Begin/End/Hidden 或其他新增房型，不改变1×1、2×1、1×2的模板与占格规则。主路和分支的挑战分组应消费同一份配置；独立 Stage_test 的显式内容覆盖仍是测试适配，不能复制一套正式抽取算法。
