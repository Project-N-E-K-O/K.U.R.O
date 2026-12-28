# 挑战房与通用宝箱规范

## 挑战房统一试玩

在 Godot 打开 [ChallengeRoomPreview.tscn](scenes/tests/ChallengeRoomPreview.tscn)，按 **F6**。默认进入「红灯潜行」。在顶部房型菜单里切换房间。若希望每次从指定房间开始，可在根节点的 Inspector 设置 `StartRoom`。

| 房型 | `StartRoom` | 对应房间 |
| --- | --- | --- |
| 图 1 · 红灯潜行 | `Searchlight` | [C_challenge_03](scenes/newlevels/C_challenge_03.tscn) |
| 图 2 · 办公区旋转追踪 | `Rotor` | [D_challenge_rotor](scenes/newlevels/D_challenge_rotor.tscn) |
| 图 3 · 限时过坑 | `Crossing` | [C_challenge_04](scenes/newlevels/C_challenge_04.tscn) |
| 图 4 · 大堂压力踏板 | `Plates` | [B_challenge_03](scenes/newlevels/B_challenge_03.tscn) |
| 图 5 · 大堂同步拉杆 | `LobbyLevers` | [B_challenge_04](scenes/newlevels/B_challenge_04.tscn) |
| 图 6 · 双台接力 | `Relay` | [C_challenge_06](scenes/newlevels/C_challenge_06.tscn) |
| B 限定 · 行李安检 | `Luggage` | [B_challenge_luggage](scenes/newlevels/B_challenge_luggage.tscn) |
| 特殊图 1 · C 层乐器密码 | `MusicCode` | [C_challenge_music](scenes/newlevels/C_challenge_music.tscn) |
| 办公区 · 轨道靶场 | `Rail` | [D_challenge_rail](scenes/newlevels/D_challenge_rail.tscn) |
| 多杆难度原型 | `MultiLever` | [C_challenge_05](scenes/newlevels/C_challenge_05.tscn) |
| 单杆测试 | `SingleLever` | [SingleLeverFixture](scenes/tests/SingleLeverFixture.tscn) |

- 右上角「缩放」滑杆直接调整相机 Zoom（0.05～1.00，步长 0.005），数值越大画面越近。「复位」恢复当前房型的 `ChallengeRoomOption.Zoom`。本次试玩按房型分别记忆缩放，重开和换组合时保留，不写入资源。选择「全景」自动适配房间，关闭后恢复原缩放。拖动滑杆或复位会退出全景。可用 `RunPitChallengeChecks.ps1 -ZoomOnly -Rendered` 验证。
- 缩放和全景都保留当前进度。切换房型、组合或「装备破解」以及点击「重开」都会重新创建房间、玩家和 Yui，清除上一轮的任务。交互和指挥键读取当前 InputMap。
- 图 1、3、4、6 和多杆难度原型提供七组固定布局和按档抽取。每个房型分别记住选中的组合。图 2、大堂图 5、行李安检和特殊图 1 当前提供基础玩法。
- `Rooms` 中的每项都是内嵌的 [ChallengeRoomOption](scripts/tests/ChallengeRoomOption.cs) 资源，引用实际房间并配置试玩参数。后续新增房型在 `ChallengeRoomPreview.Kind` 和 `Rooms` 中登记，沿用此入口，不另建试玩场景。红灯、同步拉杆、深坑和拉杆音效检查均通过同一场景运行。试玩配置只用于测试，正式楼层仍从 `StageGeneratorManager.Catalog` 选房。

### 四层谜题房分配

计划共 10 间，只有红灯潜行跨层复用。表中列出各层的候选房型，单次出击能否出现还取决于布局、模板与选房规则。试玩入口以页首场景表为准。

| 楼层 | 房型与占格 |
| --- | --- |
| B 大堂 | 04 压力踏板 2×1、05 同步拉杆 1×2、[大堂专属行李安检](scenes/newlevels/B_challenge_luggage.tscn) 1×1（仅统一试玩） |
| C 餐厅 | 01 红灯潜行 2×1、03 限时过坑 1×2、特殊 01 乐器密码 1×2 |
| D 办公区 | 02 旋转追踪 1×1、07 轨道靶场 1×1 |
| E VIP 客房区 | [E_challenge_03 红灯潜行](scenes/newlevels/E_challenge_03.tscn) 2×1、[E_challenge_04 双台接力](scenes/newlevels/E_challenge_04.tscn) 1×2 |

在 [Stage_E_test](scenes/tests/Stage_E_test.tscn) 可试玩 E 层四间挑战房。01 和 02 分别是主干、分支的单格战斗挑战。03 与 04 均可用于主干和分支。03 复用探灯和警报机制，沿隔断和床尾绕开光束，到中央开箱。04 的南北两台分别装有回弹拉杆，两杆有效时间重叠时可在中央开箱。

### 大堂首层难度

大堂优先提供三种不同的解法。压力踏板考多点占位，保留现有七种组合，场景默认基础双板。同步拉杆采用一套四角环形布局，靠换向加速和协作维持四杆同时有效。行李安检考验输送方向和通行时机，可借中央隔断分两段穿过走廊。

[楼层配置](scripts/systems/stage/StageConfig.cs)的战斗和谜题权重用于选房。[默认挑战设置](resources/challenges/default_challenge_settings.tres)的 80/20/0 分配战斗目标数量。[谜题改造](scripts/systems/puzzles/PuzzleDifficultyProfile.cs)只在给定档位内选组合，当前没有按首层概率抽取谜题难度的步骤。若后续有重访或进阶模式，优先用既有回弹时间和灯速调整难度，再根据试玩数据决定是否增加布局。

### B 限定 · 行李安检

在统一试玩选择「B 限定　行李安检」。[房间](scenes/newlevels/B_challenge_luggage.tscn)使用 1×1 大堂模板，和 C 层乐器密码一样，当前仅供试玩，未加入正式目录。

选中房间根节点 `B_challenge_luggage`，在 Inspector 用 **Max Lamps**（`MaxLamps`）设置两端共用的在途灯数上限。机器按各自的出货间隔逐盏补灯。出口被占用时跳过本轮。灯数上限不保证带上始终有这么多盏亮灯。

1. 踏板松开时，右机出灯，灯向左，左机回收。玩家、Yui 或落稳家具压住踏板后，左机出灯，灯向右，右机回收。换向时带上的灯一起折返。开始吞入时只熄灭被回收的灯，回收结束后释放一个名额。
2. 指挥 Yui 驻守或搬行李车压板。玩家跟在灯后进入过道，在中央高隔断下观察灯之间的空隙，再向右走到宝箱。只有开箱时踏板仍受压才能开始开箱，宝箱沿用 `PressurePlateChestAccess`，由玩家亲自开启。
3. 玩家或落地的 Yui 在过道内被任一盏灯照到脚点时，`LuggageRoom.Passage` 开始展开[手绘开合坑](GROUND_SYSTEM_ARCHITECTURE.md#手绘开合坑)。两笔从左右接合，再向上下铺满，耗时 0.36 秒。提前跑出坑口可以避险。全黑时整块地板都会检测玩家坠落，隔断阴影也在坑内。Yui 能触发机关，自身不坠落。
4. 玩家坠落时，[角色的 `fall` 动画](scenes/objects/Animation_character.tscn)按 1 倍速播放 3 秒。回到左侧安全点时，按当时最大生命值的 **10%** 结算一次坠落伤害，向上取整。例如最大生命值为 120 时扣 12 点。踏入光束和地板展开期间都不会扣血，及时跑出坑口可免受本次伤害。
5. 根节点 **Hold Open Seconds**（`HoldOpenSeconds`，默认 1 秒）从地板完全展开时开始计时，撤离或移开光束不会提前收起。到时若玩家仍在坠落，等回岸再收起。收起时先撤销危险判定，再用 0.24 秒收拢。持续受照和重叠光束不会重置计时，收拢完成后再次进入光束才能重新触发。[查看坠落与回岸演示](docs/puzzle-layouts/ink-trapdoor.gif)

与 C 层红灯房共用 `RoamExclusion2D`。房间在 `Passage` 下创建与坑口同大的避让区，Yui 自主行动时绕开整条过道，灯间空隙也不会主动穿行。明确的驻守和派遣指令仍可进入，房间不会因照到 Yui 撤销指令。开箱后解除避让，离房随坑口一起卸载。

[警戒灯家具](scenes/items/Furniture_B_SecurityLight.tscn)随传送带移动，禁用拾取、搬运和破坏。[光束](scenes/environments/BeltSearchlight.tscn)的 `Reach`、`HalfWidth` 控制范围。替换中央隔断后，将房间根节点的 **Shield** 指向新场景中启用的 `CollisionShape2D`，形状须为 `RectangleShape2D`。出灯时房间把这一个引用交给灯，显示和检测共用裁剪结果。其他碰撞体不会自动挡光。调速时同时修改两段带的 `Speed`。[开关接线表](PLATFORM_CARRY_USAGE.md#机器口与开关)列出两台机器内侧口的配置。

`Beam` 的[独立材质](shaders/materials/belt_searchlight.gdshader)沿完整三角光束计算渐变和亮边，隔断切口和底边都不描线。`Bottom Fade` 控制末端淡出长度占射程的比例，默认最后 22% 的填色和两侧亮边一起淡出。`SortOrigin` 控制光束与前景的 Y 排序，调整时保持 `Beam` 的原点与灯口重合。

在 [BeltSearchlight](scenes/environments/BeltSearchlight.tscn) 根节点的 **Projection Motion** 分组调整运行时效果。编辑器保持静态，运行时每盏灯独立更新材质参数，笔触变化不移动照射判定或隔断阴影。

- `StrokeFrameSeconds` 默认 0.1 秒，三种笔迹循环切换。`StrokeMotionPixels` 默认 2.5，控制两侧线条的位置和粗细变化。任一设为 0 即保留静态描边。
- `FlickerHz` 默认 11 Hz，`FlickerStrength` 默认 0.08，控制锥面明暗变化。任一设为 0 可单独关闭微闪。低帧率下微闪自动减弱。
- `RandomizeStrokeSeed` 默认开启，每盏灯生成时随机选择笔触和微闪的起始相位。关闭后，新灯从固定相位开始。

使用 `./scripts/tests/RunPitChallengeChecks.ps1 -LuggageOnly` 验证多灯限量、折返补灯、坠落回岸、撤离后的保持与收拢，以及 Yui 自主避让、单独触发和指令保留。加 `-Rendered` 检查光束、遮挡与坠落画面。`trapdoor-1.png` 至 `trapdoor-5.png` 记录开坑过程，`luggage-hold.png`、`luggage-closing.png` 和 `luggage-yui.png` 分别记录撤离后保持、收拢及 Yui 单独触发。

### 办公区轨道靶场 · 图 7

**办公区 · 轨道靶场**　1×1，建议支路。[关卡图](docs/puzzle-layouts/office.png)右侧的打印机敌人随平台上下往返。玩家可以任选打法，随时改用另一种。

- **投椅**　拾取左侧的办公椅，贴近隔断，面朝右侧，预判敌人进入同一行的时机投出。轻家具基础射程 700，初始伤害 20。投空还有备用椅。
- **投掷武器**　统一试玩的第二个快捷栏放有回旋镖。切换到该槽后向右投掷，接回可重投。正式房间不提供额外武器，玩家可用自己携带的武器。
- **飞行近战**　试玩时 Yui 已装备飞行支援。长按指挥键选飞行，向右越过隔断，再按一次指挥键落地，等敌人进入近战范围后攻击。房间本身不授予技能。

三段隔断都标有 `flight_passable`，阻挡步行和冲刺，未加入 `throw_blocking_wall`。目标是 [FallMovingPlatformA](scenes/environments/FallMovingPlatformA.tscn) 的子节点，本台关闭额外承载。调整平台的 `Speed`、`TravelOffset`、`Phase` 或目标的 `MaxHealth` 时需重测轻家具射程和近战可达性。

[RailTargetAccess](scripts/environments/RailTargetAccess.cs) 只响应本房绑定的 `Target` 的死亡结算。击杀后移除中段 `ReturnGate` 的显示和阻挡，解锁左侧宝箱。删除目标、其他敌人死亡、越过隔断或攻击未命中都不能解锁。玩家需回到箱前手动开启，禁用代开，沿用通用宝箱的一次发奖逻辑。

运行 `./scripts/tests/RunPitChallengeChecks.ps1 -RailOnly` 单测本房。加 `-Rendered` 可检查全景、投椅、回旋镖、飞行和开箱画面。

### D 办公区旋转追踪 · 图 2

1×1。红色探头追踪玩家，蓝色尾端携带宝箱。越靠近轴心，探头转得越快，从轴心沿杆跑向宝箱时维持高速。红色探头与杆身上的红色灯带提示伤害和击退，蓝色宝箱台保留实体阻挡，靠近宝箱台不会受伤。可以沿外圈跑到尾端，也可以放下家具暂时挡杆，趁家具损坏前绕到尾端，在碰到杆身前交互。还可以牵引探头，派装备「破解」的 Yui 到尾端代开。开箱后停止追踪和伤害。

C、D 两版共用 [rotor_arm.tscn](scenes/environments/rotor_arm.tscn)。在机关根节点调整 `DegreesPerSecond`（默认 32°/秒，房间可在 Arm 实例上覆盖）和 `Radius`（默认 700 px）。根节点通过 Inspector 引用各部件，宿主每个物理帧调用 `Track(目标世界坐标, delta)`，停止调用后保持当前朝向。

- D 房的基础转速为 30°/秒，`InnerSpeedMultiplier` 为 5，最高 150°/秒。按玩家到轴心与宝箱锚点之间线段的最短距离计算追踪转速。红端仍按轴距加速，蓝端沿杆平行移动时维持转速。距离线段不超过 `InnerSpeedRadius`（300 px）时达到最高转速。超出杆端半径（`Radius + EndPadding`，当前 850 px）后，蓝端加速在 `DockSpeedFalloff`（100 px）内逐渐消退。倍率设为 1 可恢复匀速。回弹单独使用原有速度和减速度。
- `TrackingDeceleration` 控制追踪限速的下降速度。当前 D 房为 60°/秒²，从 150°/秒降至 30°/秒需要 2 秒。提速立即生效，设为 0 可关闭减速惯性。
- `ReturnDuration` 单独控制越过玩家方位后回正的时间。默认 0.4 秒，设为 0 则对准即停。进入回正前的转速越高、时长越长，过冲越远。回正期间仍按玩家当前位置调整方向，家具阻挡时中断回正并回弹。开箱和离房清除余速。
- `Pivot/Body/CollisionShape2D` 是随杆旋转的实体矩形。高度在矩形资源上调整，半长为半径加 `EndPadding`。角色会被挡住。旋转前按候选角度查询 `FurnitureMask` 中的落地家具实体，遇阻保留最后可行角度，以 `BounceSpeed` 反向弹开，按 `BounceDeceleration` 减速后恢复追踪。持续受阻会再次回弹。家具直接落在杆上时，记录接触角和已重叠的实体，退让和回到接触角的过程中允许这些实体保持重叠，分离后再次碰到仍会阻挡。新碰到的家具始终阻挡。探头已对准玩家时也会触发回弹。回弹与扣血独立，离房和开箱清除回弹速度。
- `Pivot/HitArea` 使用 [RotorHitArea](scripts/environments/RotorHitArea.cs) 在转动后按当前矩形查询 Player 和 WorldItem 身体。共用场景关闭 `FitHitAreaToBar`，使用 `HitArea/CollisionShape2D` 的手工矩形（1320×364，局部中心为 (-220, 0)）。启用自动适配后才按实体尺寸和 `HitMargin` 重设宽高。`PlayerDamage` 与 `FurnitureDamage` 默认各 10，设为 0 可分别关停。每个目标独立计算 `HitInterval`（默认 0.75 秒）。只有本房绑定玩家与落地可破坏家具受伤，Yui、投掷中或搬运中的家具不参与。离房、开箱和卸载后停止判定并清理冷却。
- 玩家接受本次伤害后，`HitArea` 沿矩形最近一面的外法线请求一次击退。可在 D 房的 `Arm/Pivot/HitArea` 调整 `KnockbackDistance` 和 `KnockbackDuration`。距离设为 0 可关闭击退。角色的受击状态处理位移、碰撞和免疫，家具留在原地挡杆。共用场景默认匀速、无额外击退。
- `Pivot/Visual` 由 [RotorArmVisual](scripts/environments/RotorArmVisual.cs) 绘制杆身、探头与指示灯。`Ink / FrameIrregularity` 控制圆盘、杆边和导光条的手绘起伏，设为 0 恢复规则线条。圆盘与压力踏板共用轮廓算法，笔迹固定在长杆局部坐标上。长杆使用固定尺寸的平面旋转，杆身、矩形碰撞和宝箱锚点不会随角度缩放。宿主通过 `SetIndicators` 更新追踪与可开箱状态。
- D 房在 `Arm/Pivot/Visual → Finish` 单独设置灰白外壳、银灰饰边、深灰面板和浅蓝轴盖。可在这里调整配色，C 房保留共用场景的原色。追踪、宝箱端和可开箱提示分别使用红、蓝、绿。
- `Pivot/RearSector` 的 `HalfAngle` 设置尾端半角（默认 40°）。编辑器内两条线标示方向边界。判定只检查角度，玩家仍须进入宝箱交互范围，Yui 须接到本箱委托并到达交互点。
- `Pivot/Dock` 是载箱端标记，随半径自动定位。[RotorRoom](scripts/environments/RotorRoom.cs) 用标记的世界坐标加上房间局部偏移 `ChestOffset` 放置宝箱，宝箱不跟随长杆旋转。角色归属、离房中断和开箱授权由房间与宝箱策略处理。

### B 大堂压力踏板 · 图 4

正式房间 `B_challenge_03` 占 2×1，横向模板提供唯一的房间范围。房间内布置八件家具、六组地刺和两侧绿篱迷宫。保留已登记的隐藏房传送锚点及独立返回落点。

中央放置宝箱和可搬运的桌椅。短按拾取家具，长按放下。两端的 `PressurePlate`、`PressurePlate2` 为基础踏板，内侧的 `PressurePlate3`、`PressurePlate4` 分别对应改造 A、B。绕行绿篱或等待地刺收回后通过。

表盘优先使用 Inspector 中的 `Access`。未填写时，仅当表盘的场景所有者为踏板房，且该房间指定的宝箱策略指回同一房间时，表盘才在入树时自动绑定。

| 难度 | [改造组合](resources/puzzles/PressurePlateDifficulty.tres) | 同时受压数量 |
| --- | --- | --- |
| 简单 | 基础布局 | 2 |
| 普通 | A 西侧加板、B 东侧加板、C 敌人干扰，选一项 | A 或 B 为 3，C 为 2 |
| 困难 | A+B、A+C、B+C，选一组 | A+B 为 4，A+C 或 B+C 为 3 |

玩家、Yui 或落地家具压住踏板时亮起，最后一个对象离开时弹起。全部启用的踏板同时受压时才能在中央开箱，或派装备「破解」的 Yui 代开。若 Yui 从踏板离开去开箱，需要先用家具接替。C 的两组敌人不参与压板，无需清场。离房暂停，返回不重复生成，开箱后结束干扰。旧 [C 层四踏板场景](scenes/newlevels/C_challenge_plates.tscn) 保留用于回归检查。

[PressurePlateRoom](scripts/environments/PressurePlateRoom.cs) 通过 `Plates` 和 `Chest` 分别引用本房的[踏板实例](scenes/environments/pressure_plate.tscn)和宝箱。踏板不引用宝箱，不绘制连线，也不使用 `StaticBody2D`。每个物理帧按角色落脚点和 `ItemGroup` 中家具的落地点汇总接触，同一块只计一次。举起、投掷中或跨房的家具不计入。开箱后踏板仍随接触升降，奖励只发一次。用 `RunPitChallengeChecks.ps1 -PlatesOnly` 单独验证。

踏板房与限时过坑共用 [TimedChestIndicator.tscn](resources/effects/TimedChestIndicator.tscn)。锁、进度环和屏外箭头统一按状态着色，红色表示锁定，黄色表示即将关锁，蓝色表示已开锁。将表盘的 `Access` 绑定到本房宝箱的 `PressurePlateChestAccess`。初始隐藏，玩家在房内且至少一块踏板受压时显示。外圈按 `LitCount / PlateCount` 显示当前受压比例，松开即回退。最后一块踏板回弹后，红色闭锁空环保留 `ExpirySeconds`（默认 1 秒）再隐藏。期间重新压住任一踏板会取消隐藏计时。未满时显示红色闭锁，全部压住时显示蓝色开锁，仍需玩家或同伴开箱。宝箱离屏时表盘贴边指向宝箱，离房或受理开箱后隐藏。绑定 `TimedChestAccess` 的表盘仍按拉杆时间显示。

统一试玩选「04 大堂压力踏板」后，选择「困难 A+B 四板同步」并开启全景即可查看完整迷宫。`PlatePreset` 可指定组合，按难度抽取时使用 `PlateTier` 和 `PlateSeed`。复用固定布局时将 `pressure_plate.tscn` 拖入房间，加入 `Plates` 数组。使用难度配置时，数组只填两块基础板，`ExtraPlate` 和 `ExtraPlate2` 分别引用 A、B 对应的追加板，`EnemyWave` 绑定本房单次波次。横向模板通过 `UseOwningRoomScope` 复用宿主范围。

- 根节点的 `InteractArea` 引用本踏板的 `Area2D` 子节点。编辑其 `CollisionShape2D` 可调整检测形状和偏移。当前场景的圆半径为 220，区域横向缩放 1.2 倍，得到半径为 264 × 220 的椭圆。换成矩形、胶囊或凸多边形时可按需将区域缩放还原为 (1, 1)。
- 保持 `Monitoring` 开启，碰撞层和掩码均为 0。房间使用 `WorldActionInteractable.ContainsPoint` 检查落脚点，无需物理重叠信号。禁用形状后该形状不计压力。
- `Visual.Diameter` 控制占位踏面直径，默认 510。`Perspective` 控制纵向压缩比例（0～0.9），设为 0 时占位踏面为正圆，设为约 0.333 时显示为 510 × 340。调节透视不改变检测区。分别设置 `IdleTexture` 和 `PressedTexture` 即可替换松开和按下贴图。贴图以 `Diameter` 为宽度，按原图比例缩放后再应用透视。贴图自带透视时可将 `Perspective` 设为 0。
- 占位踏面的四片落点标记从红色分离状态向中心收拢为绿色四角星，松开时沿当前进度回弹。`MarkerIdle`、`MarkerPressed` 设置标记颜色，`MorphSeconds` 控制单程时长（默认 0.26 秒，0 为立即切换）。开箱判定不等待动画结束。`FrameIrregularity` 与宝箱表盘共用笔迹算法，默认 0.01，设为 0 可关闭手绘起伏。配置外部贴图的状态不叠加占位图案。

### 乐器密码 · 特殊图 1

每座舞台最多生成一架钢琴，也可以没有。`PianoScene` 指向 `Instruments` 中的 `InstrumentA.tscn`，同台抽到钢琴后只从其余乐器中抽取，保留原种子对应的总件数和密码。

1×2，设计为 C 层限定。四座舞台随机分配互不重复的 1～4 号，每台独立摆放 0～9 件乐器。**按编号顺序**填写每台的件数。空台填 0，首位的 0 保留。设计图示例中 1～4 号台分别有 6、3、5、8 件，密码为 `6358`。

靠近中央箱自动显示四位拨盘，世界持续运行，角色可以自由移动。方向键左右选位、上下调数，也可以点击箭头或在对应列滚动鼠标滚轮。数字在 0 和 9 间循环。点击气泡内的交互键图标或按交互键提交。走远自动收起，折返时题目、已输入的数字和选中位均保留。主动取消后需离开再靠近或按交互键重新显示。该箱关闭同伴代开，乐器只供观察。

`MusicCodeRoom.Access` 绑定中央宝箱上的 [四位密码锁](#通用宝箱密码锁)。四座舞台装配完成后，房间将自己绑定为 `Access.Source`，按舞台编号和当前乐器件数逐位验码。房间和密码锁都不缓存答案。

统一试玩的 `MusicSeed` 默认为 0，每次重开都会显示新的题目种子。将面板上的种子填回 Inspector 可复现同一题。填 `18778` 可复现设计图中的舞台编号和件数。[MusicCodeRoom](scripts/environments/MusicCodeRoom.cs) 的 `Stages` 绑定四座舞台，`Instruments` 绑定 `InstrumentA/B/C.tscn` 三个独立的 StaticBody2D 场景。每台复用 `podiumB.tscn` 的边缘碰撞，乐器按底座定位，使用 Z Index 2 和各自的实体碰撞。在舞台上调整 `BaseCenter` 和 `Spacing`。用 `scripts/tests/RunPitChallengeChecks.ps1 -MusicOnly` 验证。

每座舞台的 `NumberVisual` 引用本台的 [手绘号牌](scenes/environments/music_stage_number.tscn)。打开音乐房，在场景树选中相应号牌，拖动或改 `Transform > Position` 可调整牌面中心，默认位于舞台前沿。号牌使用绝对 Z Index。若要让号牌始终绘制在乐器上方，需将其设为大于 2 的值，完整舞台测试会检查这一点。四个实例可独立调整，修改号牌不移动舞台、乐器或碰撞。

| 号牌 Inspector 属性 | 效果 |
|---|---|
| `PreviewNumber` | 仅在编辑器预览 1～4。运行时由 `MusicCodeStage.Number` 提供真实编号，预览值不参与出题和验码。 |
| `Diameter`、`Perspective` | 牌面宽度为直径。与踏板相同，纵向压缩同时作用于圆牌和数字，0 为正圆，0.5 为半高。 |
| `Thickness` | 顶沿向上露出的局部像素高度，0 为平面。 |
| `FrameIrregularity` | 调整圆牌轮廓和笔压，与 `PressurePlateVisual` 共用 `InkProjection.BuildDiscOutline`。 |

### 通用宝箱密码锁

1. 在 [reward_chest.tscn](scenes/environments/reward_chest.tscn) 实例下添加 [chest_code_lock.tscn](scenes/environments/chest_code_lock.tscn) 作为直接子节点。勾选 `StartsLocked`，保留原有奖励配置。默认节点名为 `AccessPolicy`。若改名，将箱子的 `AccessPolicyPath` 指向它。每只箱子只绑定一个访问策略。
2. 固定密码在锁的 `FixedCode` 中填四位数字，如 `0019`。空值、长度错误或含非数字时保持锁定。动态谜题由所属节点实现 [IChestCodeSource](scripts/environments/ChestCodeLock.cs) 并设置锁的 `Source`。绑定后只使用该节点的 `IsReadyFor` 和 `Matches`，来源失效时不回退到固定密码。
3. `ChestCodeLock.AutoOpenPreview` 开启靠近显示，与战斗宝箱共用 `InteractionBubblePresenter` 的目标选择、确认和取消。宝箱初始化时采用策略的 `PreviewScene`，每次预览检查 `CanPreviewFor`。锁不暂停游戏、不独占玩家输入。确认时复查当前玩家、宝箱、焦点、交互范围和答案，仅授权一次 `RewardChest.TryUnlockAndOpen`。锁定时不提供同伴代开窗口。

锁的 `PanelScene` 预设为继承 [InteractionBubble](scenes/ui/components/InteractionBubble.tscn) 的 [ChestCodePanel](scenes/ui/components/ChestCodePanel.tscn)。在该场景选中 `Body/Rows/Actions/Dials`，调节 `FrameIrregularity` 可同时改变箭头、数字和框线。范围为 0～0.08，0 使用平滑笔画。编辑器预览为 `0123`，每只锁初次显示 `0000`。锁实例独立保存数字和选中位，取消或切换目标时保留，销毁后重建会重置。数字与舞台号牌共用 [InkDigits](scripts/fx/InkDigits.cs)，每列固定笔迹。确认键单独使用 `Confirm.Roughness` 和宝箱当前的交互绑定。

拨盘与 `TimedChestIndicator` 共用状态颜色。正常选中位显示黄色，输错时四格标红，改数后恢复黄色。宝箱接受开箱请求时立即开始开启动画，四格同时转为蓝色并停止接收输入。在 `ChestCodePanel` 根节点调整 `SuccessSeconds`，默认保持蓝色 0.5 秒后再播放原有收起动画。设为 0 可直接收起。反馈期间玩家仍能移动，新目标可以接管气泡。

气泡边缘由 `Surface/Background → Material → Shader Parameters` 调节。密码锁保留独立材质。调节 `Wobble Amount` 改变起伏幅度，`Wobble Detail` 改变纹理疏密，`Wobble Speed` 改变运动速度。将速度设为 0 保留静态涂鸦边缘。

运行 `./scripts/tests/RunPitChallengeChecks.ps1 -CodeLockOnly` 验证音乐房动态密码、普通箱固定密码和中断释放。加 `-Rendered` 比较箭头、字形和框线的像素变化。完整舞台布置与碰撞检查使用 `-MusicOnly`。

### 深坑与移动平台房 · 图 3、图 6

选择「限时过坑」或「双台接力」。状态栏显示有效拉杆数与最早回正的倒计时。

| 设计图 | 房间与占格 | 单人路线 | 机关配置 |
| --- | --- | --- | --- |
| 图 3 · 限时过坑 | [C_challenge_04](scenes/newlevels/C_challenge_04.tscn) · 1×2 | 压下北侧拉杆，按当前台面位置过坑，在南岸开箱。超时可返回北岸重试 | `TimedChestAccess` 绑定北杆，所有组合均为 8 秒。成功开箱后五台归中停稳，返程时闪避跨过两岸间隙 |
| 图 6 · 双台接力 | [C_challenge_06](scenes/newlevels/C_challenge_06.tscn) · 2×1 | 从西侧沿下方护栏前往中央，在南台接近中央时登台压杆，从箱子左侧穿到北台压另一杆，再回中央开箱 | 每杆基础回弹 10 秒，B 缩至 8 秒。`MultiLeverChestAccess` 要求两杆的有效时间重叠 |

图号对应设计稿。[C_challenge_03](scenes/newlevels/C_challenge_03.tscn) 现为红灯潜行房。两间新房沿用通用宝箱，开箱受理后结束持杆，奖励只发一次。Yui 无需破解就可以压住一杆。装备破解后也可以提前指派她到宝箱等待，玩家负责压杆。

#### 图 3 的难度组合

打开统一试玩，选择「03 限时过坑」。平台从北向南编号 1～5。简单档等五台向中央靠拢时穿过。含 B 或 C 的组合按相邻平台的延迟错开出发，站上平台后随台移动，横向调整位置，等相邻台面有足够的重叠再换台。

| 档位 | 组合 | 移动平台 | 速度 | 北杆回弹 |
| --- | --- | --- | --- | --- |
| 简单 | 基础 | 五台同步出发 | 原速 | 8 秒 |
| 普通 | A 提速 | 五台同步 | ×1.5 | 8 秒 |
| 普通 | B 平台错开 | 五台错开 | 原速 | 8 秒 |
| 普通 | C 撤台 | 第 2、4 台错开 10% | 原速 | 8 秒 |
| 困难 | A+B | 五台错开 | ×1.5 | 8 秒 |
| 困难 | A+C | 第 2、4 台错开 10% | ×1.5 | 8 秒 |
| 困难 | B+C | 第 2、4 台错开 15% | 原速 | 8 秒 |

含 C 时，1、3、5 号轨道只保留滑槽，平台、承托区和导航面一起撤去。第 2、4 台沿同向轨道错开，台面宽度不变。单人从北岸靠近坑边，等第 2 台接近入口，按住方向并闪避登台。等闪避恢复、两台有足够重叠，向第 4 台闪避。再从第 4 台靠南边缘闪避到南岸。开箱后撤下的三台重新入树，五台沿各自轨道匀速归中。平台只保留原有承托区。返程时从南岸闪避登台，步行通过居中的平台，再从首台闪避回北岸。Yui 持续压杆可以保留开箱窗口。

- [PitCrossingRoom](scripts/environments/PitCrossingRoom.cs) 在子节点入树前按 [PitCrossingDifficulty.tres](resources/puzzles/PitCrossingDifficulty.tres) 选择一次组合。`CorePlatforms` 和 `RemovablePlatforms` 显式绑定本房平台。各平台的 `Speed` 是倍率基准，当前为 195 px/s。本房统一以相位 0 为基准。按房间局部坐标从北到南排列在场平台。C 使用房间根节点的 `ReducedPhaseDelay` 作为撤台基础延迟，当前为完整往返周期的 10%，设为 0 可关闭。B 独立追加资源 `PlatformPhaseDelay` 的 5%。撤台时总延迟不超过半周期。试玩面板显示实际相邻延迟 `ActivePhaseDelay`。
- 将统一入口的 `CrossingPreset` 设为 `ByTier`，再通过 `CrossingTier` 和 `CrossingSeed` 复现按档抽取。固定组合使用 `ReplayIds`。同一种子下困难档保留普通档的改动并追加一项。拉杆超时、重新压杆和同一实例离房折返均不会重抽或重置平台行程。仅本房宝箱发出 `Opened` 后，平台调用 `ParkAtMidpoint()`，保留承载能力和原始相位。

- 图 3 用 [TimedChestIndicator](scripts/ui/TimedChestIndicator.cs) 代替地面连线。`Access` 指向本房宝箱使用的 `TimedChestAccess`。宝箱在屏外时表盘贴边并用箭头指向目标，入镜后表盘移到箱旁。`EdgeInset`、`ChestOffset`、`GaugeScale` 分别控制屏幕留边、箱旁偏移和表盘大小。
- 宝箱和[协助罐](resources/effects/AssistJarIndicator.tscn)共用 [EdgeProgressIndicator](scripts/ui/EdgeProgressIndicator.cs)。基类接收目标、剩余比例和颜色，负责屏幕定位、手绘外圈和箭头。子类负责中心标识和显示条件。仅宝箱传入屏内偏移，协助罐进入画面时隐藏。
- 未压杆时隐藏表盘。开箱窗口内始终显示开锁图案。持续按压时外圈保持满环，松开后仅用外圈缩短表示剩余时间，正常时为蓝色，进入拉杆预警阶段变为黄色，锁梁仍打开。自然超时显示红色闭锁图案，经过 `ExpirySeconds`（默认 1 秒）后隐藏。再次压杆立即恢复，受理开箱或玩家离房立即隐藏。
- 在[表盘场景](resources/effects/TimedChestIndicator.tscn)的 2D 编辑器中预览样式。根节点的 `Ink / FrameIrregularity` 同时调节外圈、箭头和锁的手绘起伏，0 恢复规则轮廓。`Preview / EditorSample` 可切换倒计时、开锁、闭锁与预警样例。统一试玩选择「03 限时过坑」，打开底栏「表盘预览」即可查看静态样例。预览不会激活拉杆，压杆或重载后自动退出。

#### 图 6 的难度组合

选择「06 双台接力」。简单档使用场景原速和原相位，普通档取一项，困难档取两项，包含 A+B、A+C、B+C。含 A 时沿下方护栏向右冲刺一段，可以赶上第一趟南台。含 C 时先去南台压杆，回到箱子左侧的安全地面，等北台靠近再登台。Yui 可以随平台持杆。

| 改动 | 当前配置 | 影响 |
| --- | --- | --- |
| A 双台提速 | ×1.25 | 两台从 560 提升至 700 px/s |
| B 双杆缩时 | 8 秒 | 两根杆各自回弹，面板显示最早结束的倒计时 |
| C 错开到站 | 延迟 0.1 个完整往返周期 | 北台在场景相位基础上后移，首次过中央比南台晚 2.5 秒，叠加 A 时晚 2 秒 |

[PlatformRelayRoom](scripts/environments/PlatformRelayRoom.cs) 在子节点入树前应用 [PlatformRelayDifficulty.tres](resources/puzzles/PlatformRelayDifficulty.tres)。`LeadPlatform` 和 `DelayedPlatform` 绑定两台，延迟只应用于后者，与拉杆的数组顺序无关。`RelayPreset` 设为 `ByTier` 时使用 `RelayTier` 和 `RelaySeed`，也可直接选固定组合。超时重试保留同一组合与运动进度。

#### 关卡编辑

- 房间内的 `FallRegion` 保存专用坑形、检测区、岸边回退点与导航障碍。[通用平台](scenes/environments/FallMovingPlatformA.tscn) 独立放在 `MovingPlatforms` 下。调节平台实例的起点、`TravelOffset`、`Speed` 和 `Phase`。两间房的回弹时间都在各自难度资源中配置。图 6 将拉杆挂在对应平台下。所有回弹拉杆在共用场景的 `CompanionHandle` 开启 `FollowWhileHolding`，操作点指向 `Visual/Arm/CompanionStand`。调整 Yui 的持杆位置时移动这个锚点。
- 两间房都由宿主提供唯一的 `RoomScope2D`。试玩时由 [ChallengeTrial](scripts/tests/ChallengeTrial.cs) 按当前房型配置装配角色、边界与镜头。网格装配时由房间样板提供范围。大堂图 5 和图 6 启用 `UseOwningRoomScope`，缺少宿主范围时保持锁定。多杆难度原型仍显式指定 `Scope`。
- [RunPitChallengeChecks.ps1](scripts/tests/RunPitChallengeChecks.ps1) 在隔离存档中检查旋转机关、踏板、密码箱、图 3 与图 6 的七种组合、落坑与超时重试、持杆和代开、房间切换、网格装配与跨房拒绝。加 `-RotorOnly` 验证 D 层旋转追踪及无家具绕行。加 `-RotorDesk` 可独立测试办公桌直接压杆后的绕行开箱，配合 `-Rendered` 查看正对探头时的压杆截图。加 `-CrossingOnly` 可单独验证图 3。加 `-GaugeOnly` 可原地压杆，检查表盘的开锁、预警、闭锁与隐藏。加 `-Rendered` 检查统一入口的布局切换、普通视图和全景，截图默认保存到系统临时目录的 `pit-challenge-check` 文件夹，可用 `KURO_PIT_PREVIEW_DIR` 指定外部目录。

**接入进度**　大堂压力踏板与同步拉杆已接入统一试玩和正式目录，原单杆与多杆难度原型保留用于回归测试。图 3、4、5、6 使用 `Stage_test` 的内容覆盖验证装配。图 3 使用正式目录的 C04，运行 `./scripts/tests/RunPitChallengeChecks.ps1 -CrossingGridOnly` 验证试玩与网格开箱。图 4 与正式酒店目录的 `b_grid_challenge_03` 共用场景。运行 `./scripts/tests/RunPitChallengeChecks.ps1 -PlateGridOnly` 检查目录、试玩、网格装配和开箱结算。

### B 大堂同步拉杆 · 图 5

[B_challenge_04](scenes/newlevels/B_challenge_04.tscn) 沿用正式目录的 `b_grid_challenge_04` 和竖向 1×2 样板。固定绿篱围出四条通道，外圈从右上进入，四角是静止操作区。建议沿 **2 → 1 → 3 → 4** 奔跑，最后沿右带向上，从中段缺口左转到宝箱。玩家可独自完成，无需冲刺，也可让 Yui 持住起点拉杆。

| 拉杆 | 位置 | 控制对象 | 初始 → 压下后 |
| --- | --- | --- | --- |
| 2 | 右上 | NorthLane，2 列 × 2 排 | 向右 → 向左 |
| 1 | 左上 | WestLane，1 列 × 5 段 | 向上 → 向下 |
| 3 | 左下 | SouthLane，2 列 × 2 排 | 向左 → 向右 |
| 4 | 右下 | EastLane，1 列 × 5 段 | 向下 → 向上 |

- 每杆松手后独立倒数 7.5 秒。持续持杆保持满时，再压可续时，回弹只恢复对应带的方向。四杆同时有效时由玩家开箱，顺序不限，超时可原房重试。
- 每条横道有左右两组 `LeftPair`、`RightPair`，各组含上下两个 [trans_belt_fwd](scenes/environments/trans_belt_fwd.tscn)。每列竖道用五个 [trans_belt](scenes/environments/trans_belt.tscn)。18 段根节点和带面精灵均保持原始缩放。只在房内裁去拼接处的多余贴图，横段脚底生效区为 840×200，竖段为 600×360，边界相接。四角留出静止地面。
- 同一通道内各段的 `ControlSource` 绑定同一根杆，`ControlMode` 设为 `ReverseWhileActive`，`Speed` 均为 700 像素/秒。整条通道同步换向和回正。各段关闭家具输送，避免家具挤到杆座。
- 房内仅使用机关原有素材，不叠加底座、编号表盘或方向箭头。换向可通过带面接缝的运动观察。
- [MultiLeverChestAccess](scripts/environments/MultiLeverChestAccess.cs) 的 `Levers` 按编号绑定四杆，通过 `UseOwningRoomScope` 复用宿主范围。受理开箱时四杆停用、Yui 结束持杆、四带停机。箱子禁止同伴代开，发出 `Opened` 后才记入首层进度。
- 运行 `./scripts/tests/RunPitChallengeChecks.ps1 -LobbyLeversOnly` 检查分段接缝、同步换向、停带超时、原房重试、单人通关、Yui 持杆、切房、网格碰撞与首层结算。加 `-Rendered` 执行渲染检查。查看[协作实机画面](docs/puzzle-layouts/lobby-levers.png)。

### 多杆难度原型 · 仅试玩

在统一试玩中选择「多杆难度原型」，再选 **困难 A+C** 即可试玩四杆。这个 1×1 房间的所有组合都不生成敌人，南门始终开放。离开再返回会保留机关、家具和宝箱的状态。

| 档位 | 组合 | 需同时生效的拉杆 | 每杆回弹时间 |
| --- | --- | --- | --- |
| 简单 | 基础 | 西、东 | 5 秒 |
| 普通 | A 北侧加杆 | 西、东、北 | 5 秒 |
| 普通 | B 缩时 | 西、东 | 4 秒 |
| 普通 | C 南侧加杆 | 西、东、南 | 5 秒 |
| 困难 | A+B | 西、东、北 | 4 秒 |
| 困难 | A+C | 西、东、北、南 | 5 秒 |
| 困难 | B+C | 西、东、南 | 4 秒 |

**四杆路线**　单人可按西 → 北 → 东 → 南的顺序冲刺压杆，再回中央开箱。也可以让 Yui 持续压住南杆，玩家依次压下西、北、东三杆。其他组合可跳过未启用的拉杆。压杆顺序不限，所有拉杆同时生效时，在箱边按交互键开箱。状态栏显示未被持握的杆中最早的回正时间。

装备破解后，也可提前指定宝箱，让 Yui 代开，玩家负责全部拉杆。Yui 只会等到当前或下一次全开的窗口结束。补满尚未回正的杆不会延长委托轮次。

- 将试玩根节点的 `MultiLeverPreset` 设为 `ByTier`，用 `MultiLeverTier` 和 `MultiLeverSeed` 复现抽取结果。同一种子下，困难档保留可配对的普通档首项，再追加一项不同变量的改动。`ReplayIds` 为 `null` 时按档位抽取，空数组表示基础布局。
- [C_challenge_05.tscn](scenes/newlevels/C_challenge_05.tscn) 的 [MultiLeverRoom](scripts/environments/MultiLeverRoom.cs) 在子节点入树前选定组合。A 绑定北侧的 `ExtraLever` 和 `ExtraLink`，C 独立绑定南侧的 `ExtraLever2` 和 `ExtraLink2`。用 [MultiLeverDifficulty.tres](resources/puzzles/MultiLeverDifficulty.tres) 调整基础回弹时间和 B 的秒数，按稳定 ID 声明依赖与冲突。共享资源不保存单局进度。
- [MultiLeverChestAccess](scripts/environments/MultiLeverChestAccess.cs) 只接受本房明确绑定的有效拉杆。必需成员丢失、重复或禁用都会撤销许可。开箱受理后结束持杆任务，动画和掉落由原宝箱完成。单杆房保留 `TimedChestAccess`。
- 此房尚未加入正式楼层目录，掉落沿用通用宝箱。楼层权重及稀有率加成留到阶段 6。
- 运行 [RunMultiLeverChecks.ps1](scripts/tests/RunMultiLeverChecks.ps1) 检查七种组合、单人冲刺、Yui 持杆、提前代开、超时重试和南门往返。加 `-Rendered` 检查统一试玩中的组合切换与四杆显示，截图保存到 `.godot/multi-lever-check/`。

### 红灯潜行房 · 图 1

选择「红灯潜行」。统一试玩与酒店目录共用横向双格 [C_challenge_03](scenes/newlevels/C_challenge_03.tscn)。试玩指定玩家和 Yui，使用场景自带的 Scope。网格装配通过 StandaloneNodes 移除独立范围，警报和巡扫区域共用模板范围，进房时绑定唯一玩家与跟随该玩家的 Yui。原弹幕走廊仅作为 [波次和门禁测试场景](scenes/tests/BarrageCorridorFixture.tscn) 保留，见第 21 节。

[SearchlightRoom](scripts/environments/SearchlightRoom.cs) 和多杆房共用 [难度抽取](scripts/systems/puzzles/PuzzleDifficultyProfile.cs)。两个房型各用自己的资源和变量，A、B、C 只在各自配置中有意义。红灯房在子节点入树前选定一次组合，保留各灯原有轨迹、相位和透视。离房折返沿用本次结果。

| [探灯配置](resources/puzzles/SearchlightDifficulty.tres) | 当前参数 | 调整位置 |
| --- | --- | --- |
| 基础 | 8 盏探灯，各自以 245～250 px/s 巡逻，横向半径 250，透视比 0.7 | 各灯的 `TravelOffset`、`Phase`、`Speed`、`Radius`、`DepthRatio` |
| A 加灯 | 启用两盏半径 250 的备用灯，共 10 盏 | 房间根节点的 `ExtraLights` 指定预设实例 |
| B 提速 | 所有启用的灯按原速乘 1.5，包括 A 新增的灯 | 资源中 B 的 `Value` |
| C 扩大范围 | 所有启用的灯按各自半径乘 1.5，包括新增灯。当前半轴从 250×175 变为 375×262.5 | 资源中 C 的 `Value` |

餐厅红灯房在 `Alarm → AlarmThrowAttack → Presentation` 配置飞行物与落点预警共用的 `ThrowZIndex`（3）、落地炸弹 `BombZIndex`（2）和爆炸 `ExplosionZIndex`（3）。仅警报生成的 `LandingIndicatorA` 实例跟随飞行层。普通敌人的落点预制体、茶渍和弹坑保留绝对 Z 1。从房间到投掷容器连续开启 Y 排序，落地炸弹与角色同层按脚点排序。暗幕排序点位于房间上沿，遮罩多边形仍按 Scope 铺满房间，同层的飞行物、预警和爆炸绘制在暗幕前。餐厅各档共用单灯警报时长 3.5 秒、投掷间隔 0.7 秒与 Guard3 投掷物。

1. 展开根节点 `Rooms` 中的红灯房配置，用 `EntrancePath` 指定相对房间根节点的入口路径，默认是 `WestShelter`，东侧为 `EastShelter`。在试玩根节点将 `SearchlightPreset` 设为 `ByTier`，用 `SearchlightTier` 和 `SearchlightSeed` 固定抽取及落弹散布。简单、普通、困难依次抽取 0、1、2 项。相同种子下困难保留可配对的普通首项。重开红灯房会清除待批准的请求和旧授权，保留本机连接。切换到其他房型会断开 NEKO 连接。
2. 玩家可先指挥 Yui 在入口驻守，再去中央开箱。勾选「装备破解」可测试代开。点「巡扫范围」查看橙色避让区、绿色规划路线和蓝色实际轨迹。点「模拟闲逛」或「模拟派遣」再点同一处地面，后者还需在上方点「允许」。真实外部连接见 [NEKO 配对与验证](integrations/neko/README.md)。
3. `SearchlightBeam` 共用一套光斑绘制与实时接触判定，按相对位移检查帧间交叉和折返。红灯检测玩家及 Yui，覆盖自主、跟随、驻守和执行任务。橙色 [SearchlightSweep](scripts/environments/SearchlightSweep.cs) 供同伴规划安全路线。开启 `AutoFit` 后，运行时根据启用灯的轨迹、椭圆半轴和相对变换计算矩形，每侧另留 `SafetyMargin`，默认 5 像素。关闭后沿用手工区域。角色占地由路径规划器另算。
4. `SearchlightAlarm` 绑定本房范围、箱、灯、玩家和同伴。每盏灯独立触警、计时和投弹，上一盏灯的警报或在途炸弹不会阻止下一盏灯开火。同一盏灯内的玩家与 Yui 共用一轮警报，持续照射不重复触发。房间倒计时显示各灯剩余时间的最大值。每次在本房玩家附近先标出落点，随后按原落点结算伤害与击退。没有合法落点时跳过。离房会撤销该房警示、落弹与接触记录，未完成时重进恢复巡逻。
5. `RewardChest.OpeningStarted` 只代表开箱已受理。生成奖励失败时仍可重试原奖励，灯继续运作。收到同一实例的 `Opened` 才永久停机，立即撤销未命中的落弹、预警和避让区。重复通知和重进不会重复发奖。

**阶段 4.2 安全跟随。** 自动跟随、纯跟随、召回与自主治疗都检查整段巡扫区。优先绕行，跟随偏移点不可达时尝试玩家附近的安全点。目标在禁区内时只靠近安全边界，无路时停下并尝试提示一次，等待不消耗跟随时间。路径恢复或开箱停机后继续移动。玩家或 NEKO 明确派遣到指定地点或交互目标可穿越，召回仍避让。Yui 在所有状态下均受实际光斑检测。

从项目根目录运行 `.\scripts\tests\RunSearchlightChecks.ps1 -Rendered`，查看隔离日志及 `.godot/searchlight-check/` 内的入口、宝箱和触警截图。`difficulty-ac.png` 展示加灯、扩大范围及自动避让区，`foreground.png` 展示角色挡住后方光圈，`throw.png` 展示 Guard3 炸弹和落点预警，`fuse.png` 与 `blast.png` 展示待爆和爆炸阶段。测试包含七组重放、轮廓内外像素对照、变换与重复实例、取消后退出危险区、高速接触、伤害、掉落重试、代开、换房和卸载。

### DarkCovers 暗幕与地面投影

[A1](scenes/levels/A1.tscn)、红灯房和[网格楼层环境光](HOTEL_FLOOR_SYSTEM.md#网格楼层环境光)共用 [DarkCoverMask](scripts/fx/DarkCoverMask.cs) 与 [dark_mask.gdshader](shaders/materials/dark_mask.gdshader)。每块暗幕有独立的材质，最多同时显示 16 个实时光源和 16 个瞬时光源。可选的固定灯光图单独采样，不占实时灯位。光斑重叠时取最大亮度。`DepthRatio` 表示纵向半径除以横向半径，1 为正圆。投影和柔边按相同的比例压缩。灯的时序和触发条件保留在各房间组件中。

启用环境光的楼层按房间实例读取 `SearchlightCover.ActiveOpacity`。红灯房运行时只显示原有探灯、宝箱和爆炸效果。未开箱离开时恢复环境光，开箱时随挑战暗幕淡出逐渐恢复环境光，按已覆盖的不透明度补偿，避免两层同时压暗。其他房间不参与切换。

| 配置位置 | 调整方式 |
| --- | --- |
| A1 的 `DarkCovers` | [LightRevealController](scripts/managers/LightRevealController.cs) 的 `DepthRatio` 为 0.70。保留原 85% 黑幕、六组灯位及预热、全亮节奏。半径和柔边沿用暗幕贴图局部单位，当前 Sprite2D 等比放大 15 倍。 |
| 红灯房的 `DarkCovers` | [SearchlightCover](scripts/environments/SearchlightCover.cs) 读取本房范围，暗幕不透明度 73%，玩家、Yui 和家具一起压暗。宝箱暖光跟随显式绑定的 `ChestAnchor`，`ChestDepthRatio` 为 0.70。开箱成功立即停机，暗幕按 `FadeSeconds` 淡出。 |
| 红灯房每盏探灯 | `Radius` 为横向半径，当前 `DepthRatio` 为 0.70。实际光斑、地面灯环、连续接触、自动巡扫区域和 NEKO 观察共用两条半轴。 |

独立的 [探灯投影](resources/effects/SearchlightProjection.tscn) 与 Yui 持续治疗圈共用椭圆填色、切点、光锥渐变和[手绘描边](scripts/fx/InkProjection.cs)，各自配置笔触。探灯关闭治疗粒子，[投影着色器](shaders/materials/searchlight_projection.gdshader) 负责暗红边、抗锯齿和前景遮挡。灯移动时笔触随灯平移，断笔不改变椭圆触警区域。运行时隐藏路线与方向箭头，触警灯通过 [预警场景](resources/effects/SearchlightWarning.tscn) 显示倾斜的 WarmingB。

**手绘描边。** 选中 `SearchlightProjection.tscn` 根节点，在 Inspector 的 `Ink` 分组调节全体探灯。房间内单盏灯的 `HandDrawn` 控制是否使用手绘，`StrokeSeed` 在投影种子上增加固定偏移。房间编辑器中的轨道预览保留规则判定线。在统一试玩中选择「红灯潜行」，点底栏「描边 · 手绘」切换全房外观，试玩切换不写回场景。渲染测试输出 `ink.png`、`ink-plain.png` 和正常镜头的 `entrance.png`。

| Ink 参数 | 脚本默认值（场景可覆盖） | 用法 |
| --- | --- | --- |
| `FrameIrregularity` | 0.055 | 非零时只调节线心偏移与笔压。设为 0 恢复原始平滑线条，同时关闭断笔与回描 |
| `RingWidth` / `SideWidth` | 8 / 5 | 地面红圈和两条锥边的基础宽度，单位为投影局部像素 |
| `CornerBreak` | 1 | 控制切点附近的断笔长度，设为 0 保留连续的主线 |
| `Retrace` | 0.85 | 控制偏移补笔的粗细，设为 0 关闭补笔 |
| `RandomizeStrokeSeed` | 关闭，探灯场景已开启 | 生成房间时每盏灯各取一次随机偏移。离房返回、切换描边和重新启用仍用本次偏移，重开房间获得新笔触。关闭后只使用手动种子。编辑器预览始终使用固定值 |

**动态投影。** 按 F6 运行[双圈预览](scenes/tests/ProjectionMotionPreview.tscn)，分别开关「动态笔触」和「光锥微闪」。预览使用正式投影场景，开关只影响当前试玩。在各自场景根节点的 `Projection Motion` 分组调节以下参数。

| 参数 | 探灯 | Yui 治疗圈 | 用法 |
| --- | ---: | ---: | --- |
| `StrokeFrameSeconds` | 0.15 | 0.20 | 每帧线稿保持的秒数。设为 0 停止换帧 |
| `StrokeMotionPixels` | 1.65 | 0.95 | 局部像素尺度的笔触偏移和笔压变化。设为 0 保留静态线稿 |
| `FlickerHz` | 11 | 9 | 锥面明暗变化的频率。设为 0 关闭 |
| `FlickerStrength` | 0.08 | 0.05 | 锥面局部透明度的相对变化上限。设为 0 关闭 |

同一份底稿在三种细微变化间轮换。种子决定起始相位，断笔位置、地面柔光、角色遮挡和判定边界保持原样。微闪只影响椭圆上方的锥面填色，在接近地面时衰减，低帧率时自动减弱。动态效果跟随游戏暂停，编辑器保持静态。

#### 光锥与物件轮廓

玩家和 Yui 各以自己的脚点判断是否入圈。脚点进入椭圆后，暗幕按光锥两侧的切线和地面椭圆的前弧提亮角色轮廓，保留锥外的阴影。地面红环从角色身后通过。脚点在灯心下方且位于椭圆外时，角色挡住后面的光。触警仍按连续接触检测，家具不会触警。宝箱暖光和爆炸闪光独立计算。

`DarkCovers.ActorLightStrength` 默认为 1，调到 0 可只看角色的地面椭圆效果。`SilhouetteLayers` 预留 2D 可见层 17～20，按需给每个角色分配一层。多盏灯共用同一帧的动画轮廓。`SilhouetteBounds` 是角色可见组的局部取样范围，换用更大骨骼时可调整。

| 在红灯房的 `DarkCovers` 上配置 | 落地点与用途 |
| --- | --- |
| `LightFurniture` | 默认关闭，红灯房开启。读取本房可见家具通过 `HitFlashSpritePath` 指定的主贴图及阴影的 `GroundContactSensor`。盆栽使用一个落点，警戒带用两个落点区分两端。缺少贴图或落点时跳过。 |
| `ExtraReceivers` 中的 `Sprite2D` | 以精灵局部 Y 为 0 的横线作为底边，适合长条绿篱。 |
| `ExtraReceivers` 中的 [ProjectedLightReceiver](scripts/fx/ProjectedLightReceiver.cs) | 将节点放在物件脚点，指定 `Sprite`。有第二个支点时，将对应节点拖到 `SecondFoot`。 |

`DarkCovers → Patrol → Light Feather` 控制探灯基础软边，默认为 0.24。纵向警戒带把两个地面落点之间的距离压缩到较短的连接段，容易出现明暗切线。`Receiver Softness` 只补偿这类压缩，保持半亮位置和触警范围不变。设为 0 保留原宽度，1 使过渡宽度接近地面纵向软边，默认 1.4 让连接段更柔和。纵向双支点按贴图上沿和后支点估算柱高，复杂异形物件可拆成多个受光精灵。

[ProjectedReceiverMap](scripts/fx/ProjectedReceiverMap.cs) 在独立视口中记录物件索引、两个落点之间的位置以及相对角色的前后顺序。所有探灯共用同一组数据，每帧最多处理最靠前的 64 个可见精灵。原贴图中 Alpha 低于 0.5 的像素透出后景。遮光强度另外读取精灵的 `SelfModulate` 和自身及父级的 `Modulate`。

绿篱由 [AreaSpriteFadeTrigger](scripts/effects/AreaSpriteFadeTrigger.cs) 控制淡出时，暗幕、光锥和地面红环随同一透明度变化，无需修改 Z 排序。默认 0.15 秒后绿篱保留 35% 不透明度。只在有半透明物件时增加一张索引图，分别保留每个像素最靠前的半透明物件和实物。后面的角色与立柱仍能遮光，多层半透明物件重叠时只计算最前一层。淡出物件全部恢复或消失后释放额外视口，房间退出或开箱停机时释放全部视口。

运行渲染测试后，`foreground.png` 展示盆栽和警戒带受光、角色在光圈前遮挡，`cone-center.png` 展示玩家居中，`cone-edge.png` 展示玩家横跨锥边和 Yui 与立柱重叠。
`receiver-before.png` 和 `receiver-soft.png` 对比困难 A+C 同一位置的连接段渐变。`hedge-opaque.png` 和 `hedge-faded.png` 对比玩家进入绿篱触发区前后的遮挡。

### 红灯房落弹

[SearchlightAlarm](scripts/environments/SearchlightAlarm.cs) 负责房间激活、逐灯触警、警报时长、发射间隔、种子与停机。`Attack` 引用自身子树内的一个 [AlarmAttack](scripts/environments/AlarmAttack.cs)。每个物理帧先用 `Advance` 推进在途攻击，再按各灯本帧的次数调用 `Fire`。留空、引用外部节点或禁用组件时只警示，不借用其他组件。切换组件、离房、换目标、开箱成功或卸载时通过 `Cancel` 取消旧攻击。自然停火后已经发出的攻击继续结算。

**换投掷物**　在目标房间选中 `Alarm → AlarmThrowAttack`，将一个投掷场景拖到 `Throw Scene`。根节点须为带落点预警的 `EnemyThrowProjectile`。光束、碟子控制器需要独立攻击组件。各房可分别设置落点范围 `LandingBounds` 和左右交替的发射偏移 `LaunchOffset`，两者均使用攻击组件的局部坐标。玩家或 Yui 触警都瞄准本房玩家，选点须在房间与落点范围的交集内。预警后不再追踪。投掷物提供散布、时长、弧高、[落点预警](scenes/actors/etc/LandingIndicatorA.tscn)和落地效果。投掷计数、最后落点与在途列表由 [AlarmThrowAttack](scripts/environments/AlarmThrowAttack.cs) 维护。

| 投掷场景 | 当前效果 |
| --- | --- |
| [Guard3 炸弹](resources/effects/EnemyGuard3ThrowEffect.tscn) | 餐厅保留飞行 1 秒、散布半径 150、落地即爆、基础伤害 20。 |
| [WaiterA 茶壶](resources/effects/EnemyWaiterAThrowEffect.tscn) | 飞行 1 秒、散布半径 250。落地生成烟雾与 [TeapotBrokenEffect](resources/effects/TeapotBrokenEffect.tscn)。茶渍持续 5 秒，入区及之后每秒基础伤害 10，减速 30%。炸弹覆盖项对茶渍无效。 |

**炸弹原生配置**　未覆盖时，落地后由 [EmojiBoom](scenes/actors/etc/EmojiBoom.tscn) 的 `Duration` 再计时 1.3 秒，单次基础伤害 60。动画独立播放 30 帧，25 帧/秒，约 1.2 秒结束。引爆由脚本计时控制。爆炸的 `SpawnDelay` 仅控制弹坑等衍生效果。

在 `Alarm → AlarmThrowAttack → Emoji Bomb` 中独立配置两项，组件默认均为 -1，沿用炸弹预制体。每枚炸弹在落地时读取配置，后续修改不追溯已落地的炸弹。

| 参数 | 设置效果 |
| --- | --- |
| `Bomb Fuse Seconds` | 正数覆盖落地后的秒数，按可选的 `FuseAnimation` 实际帧时长同步表情速度。0 在落地后的首次处理引爆。飞行和落点预警时间保持不变。 |
| `Bomb Damage` | 非负整数覆盖这枚炸弹的基础伤害。0 保留爆炸表现。范围、击退和弹坑仍由原场景提供。 |

对已落地的指定实例调用 `RequestDetonation()` 可在下一次处理时提前引爆，重复请求只结算一次。警报自然结束只停止发射。成功开箱、离房和卸载会取消本房的在途炸弹、待爆炸弹和衍生效果。原弹幕房不受此配置影响。

**爆炸暖光**　`AlarmThrowAttack` 仅登记本组件投掷物产生的 `ExplosionEffect`。暗幕通过当前攻击组件读取 [BoomB](scenes/actors/etc/BoomB.tscn) 中 `InkBlast` 的实际位置和动画进度，在爆心减淡阴影并叠加暖色。飞行、茶渍、引信等待和取消均不发光，玩家躲开仍能看到爆闪。渲染测试另存 `teapot-flight.png` 和 `teapot-pool.png`，用于核对茶壶飞行与落地表现。

在红灯房 `DarkCovers → Explosion Flash` 调整 `FlashRadius`（横向半径 580，设为 0 关闭）、`FlashDepthRatio`（纵深比 0.70）、`FlashTint`（暖色及染色强度）和 `FlashEndProgress`（默认在动画 60% 处熄灭，当前约 0.4 秒）。闪光范围独立于伤害半径。渲染检查的 `blast-dodge.png` 与 `blast-dodge-baseline.png` 是同一帧的开关对照，`blast-flash.png` 展示命中时的效果。

### 可选的同伴入侵

在宝箱的 `ChallengeChestAccess.IntrusionOptions` 中按需添加 `ChallengeAdjustment` 资源。留空关闭。C_challenge_01 和 C_challenge_02 配置了开战前的减压、加压样例。可按房间切换到战斗初期窗口或两者均允许，窗口按本次挑战已用时间判定。每个挑战实例限调整一次。

玩家与同伴都要在本房竞技区。预览按本次选中目标计算限时、容许受伤、反制、家具或额外波次变化，并显示基础稀有率变化。没有实际目标变化、不可用波次或无效配置不提供选项。确认时复核原场景、挑战、阶段和数值。战斗中不改波次，保留计时、已记录次数和开战时的家具数。只改当前实例的目标和奖励配置副本，基础稀有率之后仍按原规则叠加奖励。入侵不启动挑战、不解锁宝箱、不发奖。

更新：2026-12-10。楼层来源与装配服从 [HOTEL_FLOOR_SYSTEM.md](HOTEL_FLOOR_SYSTEM.md)；购买与构筑状态服从 [SHOP_SYSTEM.md](SHOP_SYSTEM.md)；统一奖励与 CSV 维护见 [REWARD_SYSTEM.md](REWARD_SYSTEM.md)。

**12 月 5 日的战斗挑战基线**已实施 1～3 词条、清场后结算、宝箱分档概率、共享奖励与挑战子类型规划。机关谜题的最新进度见文首各房型。第 9 节的钥匙内容仍是讨论建议。

12月7日宝箱入口更新：宝箱成为挑战房唯一交互入口；`ChallengeChestAccess`衔接挑战与宝箱，成功后等待开箱动画完成自动弹出奖励。通用宝箱与挑战控制器不互相引用，预留外部解锁请求，尚未接入钥匙库存及经济。开箱业务见第14节，当前说明交互见第19节。

**12月9日当前交互：靠近挑战宝箱并聚焦后直接显示挑战说明气泡，不再先显示世界按键或要求按一次键查看；一次新的交互按键或点击气泡确认键才启动挑战；离开范围关闭说明。** 第19节规定当前交互及商品/RewardPickup靠近说明气泡；第14节的开箱、发奖和外部解锁流程继续保留。新流程验证结果另记于第19.10节，不沿用旧测试数量。

12月7日更新：无伤目标改为可配置的限伤次数目标，默认最多3次；非限时目标不设截止时间，具体规则见第2、3、7节。

同日波次更新：`BaseWaves`支持任意N个共用基础波次，`ExtraWaveTemplates`支持独立额外波次；加波词条按`ExtraWaves`追加前M个额外配置，不再循环基础波次。两组均使用`WaveSpawnEntry`，每波可引用一个或多个独立生成器。

## 1. 同类游戏与本项目取舍

| 参考 | 已有机制 | 本项目借鉴与取舍 |
|---|---|---|
| Hades | Infernal Trove 召唤守卫，奖励随清敌耗时衰减 | 玩家主动开始、明确风险；第一版使用固定限时目标与固定奖励池，避免再叠动态奖励倍率 |
| Dead Cells | 限时、连杀与无伤门按不同条件开放奖励 | 目标独立于奖励容器，失败不能用治疗抵消；家具保护和反制次数也走目标计数 |
| Enter the Gungeon | 锁箱消耗钥匙；钥匙也在商店出售 | 通用钥匙能带来跨房资源取舍，也会让购买钥匙绕过挑战，并增加余额、消耗、存档和提示负担；当前暂不加入 |

来源：[Hades 官方补丁](https://www.supergiantgames.com/blog/hades-welcome-to-hell-update-patch-notes/)、[Dead Cells 门机制](https://deadcells.wiki.gg/wiki/Time,_killstreak_and_no-hit_doors)、[Gungeon 宝箱](https://enterthegungeon.wiki.gg/wiki/Chests)、[Gungeon 拾取物与钥匙商店](https://enterthegungeon.wiki.gg/wiki/Pickups)。以上机制对本项目的应用属于设计判断，不代表这些游戏共用相同实现。

**当前代码基线：不生成钥匙。靠近宝箱自动查看说明→一次确认开始挑战→成功后自动播放开箱→动画完成后奖励弹出。** `ChallengeChestAccess`在场景中关联两者；挑战只发布结果，宝箱不查询房型、波次或楼层。其他普通房、机关、谜题同样可以使用通用宝箱。钥匙的后续讨论见第9节，接入点见第14节。

## 2. 已实现的玩家流程与状态

下图描述当前流程；“靠近自动说明→一次确认开始”的独立UI状态及职责见第19节。挑战清场结算、开箱与奖励事务保持本节规则。

```mermaid
flowchart LR
    A[进入挑战房] --> B[固定抽取1～3个兼容词条]
    B --> B2[靠近宝箱并聚焦\n自动显示说明气泡]
    B2 --> C[确认开始\n目标计时与本房波次同时开始]
    C --> D{全部波次清场后逐项评定}
    D -->|成功| E[解锁并自动播放开箱动画]
    D -->|失败| F[继续清场后解除封锁\n宝箱仍锁定]
    E --> G[动画完成后打开一次]
    G --> H[从掉落表互斥抽取\n奖励从Marker弹出]
    H --> I[金币自动拾取\n卡牌奖励靠近交互领取]
```

- Challenge 状态：Ready / Running / Succeeded / Failed；同一实例只允许开始一次，离开再进入不重抽、不重置、不刷敌人经验。
- Chest 状态：Locked / Available / Opened；掉落失败且没有生成任何东西时允许原随机状态重试，不用重复按键刷新奖励。
- 限时、受伤、反制等只记录事实，不提前转换为成功或失败；全部波次清场后检查家具并逐项结算。目标不达标仍保留战斗收益。生成故障、死亡等中断走失败与清理，不伪装成成功清场。
- 所有计时使用游戏 delta，暂停时不计时；时间从交互启动算起，包含出场和波次间隔。
- 只有 `TimedClear` 词条使用 `TimeLimit` 作为截止时间，必须填写大于0的秒数。其他词条的 `TimeLimit` 统一设0，原有非零值也不构成时间限制；HUD的耗时仅是统计。组合中存在限时词条时，仅该词条按时间结算，其他词条仍独立评定。
- 新层销毁房间时退订事件；奖励拾取物加入既有世界物品清理组。不提供跨层返回或中途存档复原的虚假保证。

## 3. 初始随机挑战

每个房间维护 Definitions，先按显式 ChallengeSettings 缩放副本、过滤不可行条目，再按词条数量权重抽数量、按组合权重选择兼容集合。MaximumObjectives 支持1～3，默认数量权重70/25/5，RequiredCompletedObjectives 默认1；这些是可编辑初始值。不会每帧抽取或因交互失败重抽，支持固定 Seed。

| 目标 | 默认参数 | 判定 |
|---|---|---|
| 额外波次 | 示例基础2波，额外2波 | 完成全部4波；基础N波与额外M波都可单独配置敌人、数量和位置，基础不限定为1波 |
| 限伤清场 | MaxDamageHits=3 | 从启动至全清，实际受伤次数不超过上限；允许第3次，第4次超限。可改2、1或0（无伤）。护盾完全吸收不算，环境伤害算，治疗不减少次数；超限仍继续战斗，清场后判定 |
| 限时清场 | 90秒 | 全部清场时未超时；时间到只记录，清场后判定，不瞬移敌人或提前拆封锁 |
| 家具保护 | FurniturePreserveRatio=0.7 | 开战时统计有效家具数，乘保留比例并向上取整，锁定本次最低保留件数；UI只显示件数。只统计范围内存活、未投出/未收进背包的一次性家具；不计可回收投掷武器、箱子、控制台或房外物品；允许搬回完整家具 |
| 反制清场 | 5次 | 仅成功触发 EnemyAttackTemplate 的受伤眩晕打断计一次；普通伤害、按键次数、攻击特效次数不计。只统计本次波次生成且仍在挑战区域的敌人，来源是本玩家或同伴 |

家具保护要求开始时至少存在1件有效家具，目标件数在真正启动时计算；空房间不进入候选池，已选中后变为空房间也不能启动。反制挑战要求场景明确支持反制、敌人阵容能提供足够机会，默认示例放置可被反制的敌人。配置不满足时不将目标放进随机池，不悄悄降低反制目标。

限伤清场使用 `resources/challenges/DamageLimit.tres`，替代原 `NoDamage.tres`；Objective保留原编号1，避免其他序列化目标错位。每次正数 `DamageTaken` 通知计1次，与扣血数值无关，沿用角色已有的伤害合并结算（同一合并结算只计1次）；不改角色伤害基础逻辑。`MaxDamageHits` 独立配置，不受反制的 `TargetCount`、`TargetCountBonusPerTier` 或家具保留比例影响；需要3/2/1档时配置不同资源或房间副本。

外部谜题使用 External 目标：在宝箱处启动后，由机关调用 CompleteExternalObjective(objectiveId)；ObjectiveId 必须匹配。它不要求战斗封锁或波次。未来机关、护送、存活等条件可通过新增目标实现接入；不在楼层生成器内判断玩法。

## 4. 节点所有权

```text
C_challenge_01                     GridRoomContent，仅声明房间内容
├─ Environments/floor             保留现有地面
├─ BattleArena                    战斗范围与临时空气墙
├─ WaveSpawnManager               顺序推进本房波次
├─ EnemySpawnManager              具体敌人、数量与生成点
├─ Table / LeftChair / …          本房家具，可直接放在根节点或自行分组，实际摆放来自场景
├─ Challenge                      ChallengeRoomController
└─ RewardChest                    通用宝箱，只管理锁定/打开/掉落
   ├─ AccessPolicy                ChallengeChestAccess，关联独立Challenge控制器
   ├─ Visual/AnimatedSprite2D     保留场景中编辑的序列、速度与变换
   └─ RewardSpawn                 Marker2D，奖励弹出点
```

- WorldActionInteractable 复用 BaseInteractable，统一靠近提示、当前绑定按键、最近目标及一次按键消费；控制台、箱子、奖励胶囊分别实现自己的行为。
- ChallengeRoomController 拥有本次随机结果、状态、目标进度与事件订阅；只调度现有 WaveSpawnManager/BattleArena，不自己生成敌人、空气墙或屏幕UI。统一ChallengeHUD位于BattleHUD下，显示接口与编辑入口见第22节。
- ChallengeChestAccess消费挑战结果、配置宝箱奖励上下文并请求开箱；锁定交互委托给挑战控制器。RewardChest只认识通用ChestAccessPolicy，不引用挑战类；ChallengeRoomController不再保存ChestPath或引用RewardChest。旧ChallengeConsole场景保留复用，但C_challenge_01不再放置该装置。
- `Challenge.BaseWaves`与`Challenge.ExtraWaveTemplates`是挑战房的波次配置入口；`WaveSpawnManager.WavePaths`由挑战启动时填入完整序列，场景中不再维护第二份基础列表。每个`WaveSpawnEntry.SpawnerPaths`相对于WaveSpawnManager；敌人类型、数量、区域与出场节奏由被引用的EnemySpawnManager负责。
- `EnemySpawnManager.EnemyVariants`可为每个候选配置场景与入树前的实例属性覆盖；实际生成与GetConfiguredEnemyScenes资格查询必须遵循同一配置优先级。该功能及BarrageCorridorFixture的Speed=0配置见第20节，不代替WaveSpawnEntry.SpawnerPaths的波次绑定。
- CombatChallengeEvents 仅转发真正发生的反制；不改变 DamageDispatcher、伤害阵营或 WorldItem 的基础判断。
- RewardChest 消费 LootDropTable，通过 LootDropSystem 的明确位置入口生成物品；不给玩家直接升级、不处理商店库存。
- RewardLootContent 将 RewardDefinition 适配为可弹出的 RewardPickup；CoinLootContent 继续产生真实金币。弹出运动复用 LootDropPresentation/LootDropMotion。
- RewardPickup 固定一个奖励快照。选择型奖励开始后不能重复交互；放弃消耗这次奖励；系统中断保留同一奖励，不重抽奖励类型。完成/放弃后删除拾取物。
- 楼层生成器和 StageSession 无挑战业务；正式房仍从同一 Catalog 获取 C_challenge_01，Stage_test 只加入这个内容候选，不复制生成算法。

## 5. 宝箱奖励表

正式宝箱使用 ChestRewardProfile，先按普通70%/稀有30%基准及结算加成确定档次，再在该档的有效候选中按权重抽一个条目；金币可产生多枚实体。增删或过滤条目不改变档次比例。旧 ChallengeChestDrops.tres 的逐项权重表只保留兼容和回归，不作为正式维护入口。

| 奖励 | 档次 | 参数与实现归属 |
|---|---|---|
| 下一次升级Rare保底 | 普通 | 复用 BuildServiceRewardDefinition；只改善候选，不额外选卡 |
| 下一次升级Epic保底 | 稀有 | 同上 |
| 免费刷新1/2次 | 普通/稀有 | BuildSelectionManager 维护一次性刷新余额，只在成功刷新时消耗，区别于每个窗口永久加次数 |
| 下次升级多1/2个候选 | 普通/稀有 | 按获得顺序排队，每次升级消耗一个加成，仍只选一张；刷新保持该窗口候选数量 |
| 已有随机卡等级+1 | 普通 | 共用 Build_UpgradeRandom.tres；商店无目标时锁定，宝箱默认在同档过滤无效条目，也可在来源条目配置兜底，不复制奖励效果 |
| 500/1000经验 | 普通/稀有 | 使用玩家已有AddScore，不直接调用升级 |
| 预约一张卡、排除一张卡 | 普通 | 复用已有三选一与本局记录 |
| Epic体验卡 | 普通 | 复用临时效果，到换层或正式获得同卡时移除 |
| 10枚金币 | 普通 | 每枚1金币，生成真实Coin并抛出 |
| 10～20枚金币 | 稀有 | 数量为闭区间整数随机；每枚独立运动 |
| 一次折扣券 | 普通 | 下件商品八折，向上取整；成功购买或选择后主动放弃才消耗，系统中断/支付失败恢复；不改商品基础价格 |

替换一张/全部卡与随机普通/稀有武器维持商店专属，不进入默认宝箱池；隐藏楼层房卡不属于本版宝箱奖励。

## 6. 实施与验收顺序

1. 通用世界交互、宝箱与奖励拾取场景，确保只能打开/领取一次，支持当前按键绑定。
2. 扩展掉落位置入口与 RewardLootContent，接入既有抛物线与出生特效，不改敌人掉落概率或特殊掉落资源。
3. 补齐一次性刷新、额外候选与折扣券，并回归商店的付款、放弃和回滚。
4. 挑战资源、状态机、战斗条件、反制事件、外部谜题接口与HUD。
5. 装配 C_challenge_01 并加入 Stage_test 候选；保留已有地面、家具、锚点变换与测试网格参数。
6. 隔离测试覆盖全部条件成功/失败、失败后清场、重复触发、跨房事件隔离、家具保护、实际波次联动、箱子掉落、奖励领取/放弃、折扣事务、配置可加载；编译与原生预览验证。

当前宝箱已使用正式序列帧；保留实际场景中的家具、锚点、动画速度与视觉变换，不恢复历史示例坐标。

## 7. 配置入口与当前状态

- 五类战斗目标资源：`resources/challenges/`；编辑 Weight、MaxDamageHits（限伤上限）、TargetCount（反制次数）、FurniturePreserveRatio（家具保留比例，默认0.7）、TimeLimit（仅限时目标，其他设0）、ExtraWaves。家具保护不再读取资源里的固定TargetCount；运行副本在开战时才将该字段解析为件数，TargetCountBonusPerTier仅缩放反制。`TimedClear.tres` 默认90秒，必须大于0；0不能用于关闭限时词条，应从Definitions移除该词条或将Enabled关闭。`Puzzle.tres` 为外部谜题接口的示例配置，各机关房的访问条件见文首。
- 房间：`scenes/newlevels/C_challenge_01.tscn`。编辑Challenge的Settings/Definitions/BaseWaves/ExtraWaveTemplates，各EnemySpawnManager的敌人、数量和位置，以及BattleArena的范围。所有生成器须关闭自动触发，挑战房过滤不能由控制台独占启动的配置。
- 通用箱子：`scenes/environments/reward_chest.tscn`。StartsLocked决定初始锁定；AccessPolicyPath关联可选访问策略。挑战房的RewardChest/AccessPolicy通过ChallengePath关联本房Challenge（相对此节点默认../../Challenge）。RewardSpawn决定弹出点；已打开箱子让出交互焦点。
- 宝箱视觉：`Visual/AnimatedSprite2D`使用当前场景内SpriteFrames，包含`unlock_0000.png`至`unlock_0014.png`。锁定远处静止0010，靠近播放作者设置的proximity；开箱完整播放unlock，完成后保持最后的0014。详见第13、14节。
- 宝箱奖励：`resources/rewards/challenge_chest_profile.tres`。编辑 BaseRareChance、RarityMode、难度/完成数量加成、Entries 与同档兜底；其 Catalog 指向共享奖励目录。正式箱子 RewardProfile 优先，LootTable 仅为兼容入口。四表维护见 REWARD_SYSTEM.md。
- 数量/难度：`resources/challenges/default_challenge_settings.tres`；StageConfig.ChallengeSettings 可覆盖，DifficultyTier 显式配置，不直接使用 Floor。默认最大3条、完成1条免费解锁、基础数量权重70/25/5，较高档位增加多词条权重。
- 房间分组：RoomDefinition.ChallengeKind 为 Combat/Puzzle；StageConfig 的 CombatChallengeWeight/PuzzleChallengeWeight 默认1/1，场景数量不影响组权重。规划时固定具体场景，房间 CSV 已包含 ChallengeKind。
- 宝箱弹出表现：`resources/loot/ChestDropPresentation.tres`，复用既有掉落运动；出生于箱盖Marker，落点沿Y正向160～230像素，落到箱前，X随机±180像素。没有改动敌人的DefaultDropPresentation或Enemy_SpecialDrops。
- 通用领取物：`scenes/environments/reward_pickup.tscn`；落地后靠近交互，选择奖励显示“放弃”。金币仍使用真实Coin的自动拾取。
- 手动测试入口：`scenes/tests/Stage_challenge_test.tscn`，继承Stage_test并仅使用挑战内容，可通过F6检查实际网格装配。自动专项通过 `scripts/tests/RunChallengeChecks.ps1` 运行 `ChallengeRoomProbe.tscn`，覆盖房间玩法、奖励与正式网格规划；脚本隔离APPDATA/LOCALAPPDATA，Probe拒绝在普通存档目录发奖。完整测试入口索引见 `SYSTEM_OVERVIEW.md` 第7节。

首版覆盖上述流程与15种宝箱条目。正式网格通过原目录获取已接入的挑战内容。后续机关房的试玩和接入状态见文首。

## 8. 验证与已知限制

- 12月5日新增专项在原有检查基础上覆盖动态锁定、来源兜底、CSV事务、概率与正式酒店规划；最终数量与退出状态见文末本次验证记录。以下149/43/60项为首版历史结果，不代替新规则验收。

- 挑战、宝箱、掉落、选择领取、折扣券、一次性刷新和额外候选共149项专项断言通过，进程正常退出；包含实际多波生成、失败后清场与BattleArena封锁移除，5000次宝箱抽样稀有1564次。
- 原有商店43项、卡牌奖励60项回归均通过，两个原生进程正常退出。旧回归包装脚本已将刻意制造的异常警告与真正运行错误分开匹配，未删减业务断言。
- 编译0错误、32条既有警告；完成控制台提示与解锁宝箱的GPU预览。无窗口模式仍打印既有custom_samplers校验错误，未作为新的业务错误隐去记录。
- 实际Stage_test网格装配得到5个挑战房，每房6件家具保持实际坐标，全部波次等待交互；但完整场景退出仍触发原已记录的原生崩溃（0xC0000005）。装配断言成功不等于该流程正常退出通过，此问题未在本次扩展为引擎关闭排查。
- 2026-12-09清理时移除旧 `ChallengeGridProbe` 场景及脚本：未接入自动运行入口，且旧探针将“全部家具实例数”等同于“当前可用家具数”，已不符合现行统计边界。实际网格保留上述手动入口，自动规则沿用当前专项；此清理不表示已修复历史完整场景退出崩溃。
- Enemy_SpecialDrops与敌人默认掉落表现未修改；正式家具与锚点坐标未回退。C_challenge_01 原先只有地面，本次新增的本地玩法节点可在场景内直接编辑。

## 9. 后续讨论结论与实施差异（2026-12-05）

### 9.1 用户明确的规则

1. 战斗挑战只能开启一次，失败后不能重试；离开再进入不能重置。
2. 挑战未达标仍继续战斗，清场后解除封锁，保留敌人经验和掉落收益。无需为失败再追加一份保底奖励。
3. 所有战斗目标均在全部波次清场后结算；战斗期间只记录事实，不因受伤、超时或达到反制数量提前结束挑战。
4. 一个挑战任务允许多个词条；清场后统计各词条达成数量，以此改善稀有奖励概率。支持自定义数量上限，2～3为讨论中的上限范围，不是已写死的配置。
5. 家具保护检查清场时仍保留至少N件，沿用当前有效家具统计边界。
6. 挑战数值需要可配置；支持按楼层难度调整的方向，具体曲线和加成尚未定值。
7. 宝箱普通/稀有基准为70/30；房间可自定义概率并支持100%。难度和多词条表现应能改善奖励概率。
8. 宝箱选牌主动放弃消耗整次奖励，不通过重新打开免费重抽。
9. 谜题首版只做完成接口，不制作具体机关；以后由各谜题房内容接入。

### 9.2 结算模型与多词条抽取（已实施）

```text
规划/初始化时固定本房挑战配置
    → 从可行且兼容的候选抽取词条集合
    → 宝箱交互开始一次
    → 启动本房波次，记录受伤、耗时、反制等事实
    → 全部波次清场
    → 逐条判断完成情况，得到完成数量与难度上下文
    → 计算宝箱奖励概率并决定是否免费解锁
    → 自动开箱一次，动画结束弹出固定奖励
```

- 限时到期、受伤或反制达到N次只更新事实；最终结果在清场时生成。运行故障、玩家死亡或房间销毁属于中断/清理，不能伪造一次成功清场。
- 词条数量分布、最大数量、权重及目标数值由配置决定；较高难度可以提高多词条出现概率，但具体分布不是已确认数值。
- 按兼容关系过滤重复或无法完成的组合。无足够家具不抽保护目标；缺少有效反制机会不抽反制；额外波次与限时目标需联合检查时间预算。不得因组合不可行悄悄降低用户设置的目标。
- 当前 RequiredCompletedObjectives 默认1，可提高到词条上限以内；额外完成词条提高稀有率，未达阈值则宝箱锁定、保留战斗收益。该阈值是可编辑初始选择，不是不可修改的用户硬编码要求。
- 首个完成词条对应基准概率；当前 DifficultyTier=0 时完成1/2/3条的默认稀有率为30%/40%/50%，来自可编辑的10个百分点额外词条加成。不要把所有战斗都必须满足的“清场”重复计为额外免费词条奖励。
- 多词条仍只产生一次宝箱奖励；不按每条分别开箱。一次挑战结果固定，不因进出房间重算。

### 9.3 难度、词条与稀有概率

当前由 ChestRewardProfile 统一计算：

```text
WithBonuses 模式：
最终稀有率 = clamp(房间基准稀有率
                  + 难度档位加成
                  + 额外完成词条加成
                  , 0, MaximumRareChance)

Fixed 模式：
最终稀有率 = 房间配置值，不接受上述加成
```

固定0%或100%必须严格生效。普通概率为剩余部分；CSV 可用0～100百分数，运行时统一转换为0～1。基础概率、额外词条加成、难度加成及上限均在宝箱配置中编辑，不在多个组件维护公式；钥匙品质加成尚未接入。

楼层变难可以提高稀有概率，但奖励自身的普通/稀有效果数值保持各自配置，不再同时按楼层扩大金币、经验、奖励次数与宝箱数。提高稀有率本身已提升期望收益。楼层与多词条加成应共用明确预算和上限，避免同一难度来源被不同系统重复计奖。

难度上下文由上层明确提供，房间只消费；不由房间查找第二份楼层配置。项目有负楼层和不同路线，不能把原始 Floor 数字直接当统一难度倍率。现有敌人血量/伤害难度也需要纳入预算，避免同时无条件收紧全部挑战参数。

### 9.4 钥匙的价值、来源与品质（讨论建议，未决定首版接入）

钥匙可以是挑战之外的稀缺资源，用于用资源换取避险机会。敌人本身已有经验、掉落与受伤/死亡风险：挑战前使用钥匙会放弃对应战斗收益并跳过风险；挑战失败后使用则以额外资源补救宝箱奖励。它不应由完成本房挑战后再生成，否则只是解锁手续。

- 建议来源：商店限量购买、隐藏房、探索事件；不通过重复挑战或同一个宝箱循环产出钥匙。
- 建议可用时机：未启动挑战时，或挑战失败且已经清场后；战斗中不开放钥匙开箱。
- 未挑战时用钥匙开箱，应关闭该次挑战入口；箱子只能开一次，不能先钥匙领箱再挑战重复拿箱。挑战失败也不能用钥匙重置波次。
- 钥匙只改变解锁/概率上下文，不把未完成词条改为完成，不追发挑战成功收益。
- 首版建议只有普通钥匙；后续有需要时再增高级钥匙，以同一概率公式提高稀有率。不能因免费解锁而自动消耗高级钥匙。
- 价格、库存、获得概率、品质加成均未定值，应按宝箱期望收益与战斗风险评估，不直接照搬武器10/15金币。

当前不生成钥匙的代码保持不变，本文记录方案不等于已确定加入钥匙经济。

### 9.5 适用奖励与放弃

宝箱使用统一奖励定义与来源投放策略：确定奖励时先分普通/稀有档，再在档内过滤不适用项并按权重抽取；没有同档候选时用明确的同档兜底，不无限重抽、不悄悄破坏100%稀有。领取前再检查，临时占用则保留固定奖励；主动放弃绝不能触发替换奖励。

商店适用条件不同：当前无升级目标也保留商品，条件恢复后允许购买，不在生成时过滤。卡牌升级的商店自动保底已取消；宝箱兜底由宝箱条目描述。共用定义、金币适配和 CSV 的当前规范见 [REWARD_SYSTEM.md](REWARD_SYSTEM.md)，不在本文件复制另一份奖励目录。

### 9.6 战斗挑战与谜题的房间抽取

问题：同属 Challenge 时，只有一个随机战斗挑战场景、却有多个具体谜题场景，直接从全部场景抽取会使谜题概率随场景数量增长。

当前保留 `RoomType.Challenge`，RoomDefinition.ChallengeKind 提供 `Combat`、`Puzzle` 子类型，按三级选择：

```text
按现有楼层规则选 Challenge 房型
    → 按子类型权重选战斗挑战或谜题
    → 从该子类型的合规场景中选具体房间
```

子类型权重与场景数量分离；默认1/1，可改成60/40等权重，零权重组在房型规划前排除。仍先满足主题、布局、占格与其他生成限制，空分组需按明确配置处理。所有正式场景继续登记在 `StageGeneratorManager.Catalog`，不另建战斗/谜题房目录。具体子类型与场景在规划时固定到方案，预览后装配不重抽；主路和分支应使用同一分组规则，显式测试覆盖除外。

该字段、酒店线性/网格选房及房间CSV已接入；显式 Stage_test 内容覆盖仍按既有测试逻辑。只有将来路线保证、电梯选择或其他业务确实需要把它们当独立房型时，再考虑拆 RoomType；不能仅为消除场景数量偏差就复制一套楼层类型逻辑。

### 9.7 当前实施与后续边界

1. 已共享奖励定义与来源策略，商店取消自动替代，动态锁定使用通知缓存和成交复查。
2. 已接入宝箱分档概率、同档过滤/兜底、统一奖励目录和四张CSV。
3. 已接入词条集合、事实记录、清场后一次结算，以及显式难度/词条概率配置。
4. 已在统一目录内增加挑战子类型，在规划阶段确定具体场景；装配前传入难度副本。
5. 钥匙及品质经济仍是第 9.4 节的方案，当前不生成、不售卖。外部谜题保留完成接口，拉杆等机关房通过各自的宝箱访问策略开箱。

验收覆盖：受伤/超时不提前结束，反制达标仍等待清场；失败继续战斗、不可重试；多词条兼容与上限；一次宝箱及固定奖励；固定0%/100%和70/30分档；无有效奖励不无限重抽；多个谜题场景不挤占战斗组概率；正式酒店规划、预览加载场景与上下文一致；商店在A/B时刻自动锁定与恢复。具体结果见本次验证记录。

## 10. 本次验证记录（2026-12-05）

- `RunChallengeChecks.ps1`：最终200项断言通过，原生进程退出码0。包含真实ShopRoomDisplay逐帧缓存、购买事务、波次/封锁联动、正式酒店网格规划、分组权重、奖励概率、CSV实际写回与失败不写入。
- C#构建0错误、32条既有警告；`git diff --check`通过。无窗口渲染的既有custom_samplers错误继续单独识别，未用它掩盖其他运行错误。
- 正式导出得到22个奖励定义、10个商品条目、15个宝箱条目、1份概率配置；四表全量校验通过。房间CSV导出58条，新增ChallengeKind列，再回读确认目录无改动。
- 特殊敌人掉落表SHA256仍为 `B5C3FB8FE6BAFEB320B44203F1678366EEE7E518AE03E32647FB3C368D073C61`。本次未回退已有家具、地面、空气墙或锚点坐标。
- 本次正式网格检查验证规划与场景加载清单，未将第8节已记录的完整Stage_test退出问题宣称为修复；钥匙、具体谜题及跨场景中途存档仍未实现。

## 11. 限伤与非限时目标验证（2026-12-07）

- `RunChallengeChecks.ps1 -ObjectivesOnly`：160项断言通过，原生进程退出码0。覆盖3/2/1/0的含上限判定、伤害量与次数区分、零伤/未启动/结算后不计数、超限仍继续清场、真实玩家DamageTaken与波次/封锁/箱子解锁联动；非限时目标运行1小时仍可成功，限时目标仍按独立截止时间判定。
- C#构建0错误、32条既有警告。专项模式只运行挑战规则及真实房间流程，完整模式保留原有奖励、交易、CSV和宝箱测试。
- 该次完整回归停在`ProbabilityRules`的宝箱配置校验（`unified catalog and new fifteen-entry chest profile load`）：当时的`challenge_chest_profile.tres`缺少多个条目的Reward引用。此处保留历史结果；后续修复与新验收见第14节。

## 12. 共用基础N波与独立额外M波（2026-12-07）

- 普通战斗挑战执行`BaseWaves`的全部N项，不限定只能有1波；加波清场执行同样N项后，再按顺序执行`ExtraWaveTemplates`的前M项，M来自所选词条的`ExtraWaves`之和。`ExtraWaves=0`不会执行额外项。谜题External仍走原来的完成接口，不启动战斗波次。
- 每项仍为`WaveSpawnEntry`：`SpawnerPaths`可引用一个或多个EnemySpawnManager。同波生成器一起启动，全部完成生成且敌人全部清除后才进入下一项；多个生成器不增加波次数。
- 敌人种类、数量、位置和出场间隔配置在生成器上。不同波次需要不同数值时，引用不同生成器；若主动复用同一个生成器，则共用其参数，不会自动按波次改数量。两组列表都可以增删条目，基础与额外波数不必相等。
- 场景示例保留原有2波基础配置：`EnemySpawnManager`和独立的`EnemySpawnManager_Base2`均保留原敌人池和4人数值。额外第1波使用`EnemySpawnManager_Extra1`（3名Enemy_C1_waiterB），额外第2波使用`EnemySpawnManager_Extra2`（5名Enemy_C2_waiterA02）。默认加波2次，共4波16名；若需要总共3波，将BaseWaves保留1项即可。未移动已有家具、锚点和原生成器。
- 基础/额外列表只在`Challenge`配置，启动时完整写入`WaveSpawnManager.WavePaths`。ExtraWaves超过可用额外项数量、路径无效、敌人池为空或自动触发未关闭时，不重放基础波、不悄悄减少波次。随机抽取过滤不可行词条/组合，启动前再次校验；无加波的普通目标不受未使用额外项的错误影响。组合的时间预算也覆盖基础N波和额外M波。
- 验证：`RunChallengeChecks.ps1 -ObjectivesOnly`通过207项断言、原生退出码0；覆盖基础1/2/3波、额外1/2波、每波不同数量、同波多生成器、额外生成器跨波复用、配置不足/无效和启动前变更、清场与宝箱解锁、HUD总波数。构建0错误、32条既有警告，`git diff --check`通过。本次专项不涉及第11节已记录的宝箱奖励配置问题。

## 13. 宝箱序列帧表现（2026-12-07）

`reward_chest.tscn`以AnimatedSprite2D替换原有Closed/Opened/Lock几何占位。SpriteFrames提供三个可在Inspector中修改的动画：

| 动画 | 素材 | 播放规则 |
|---|---|---|
| idle | unlock_0010 | 静止；未解锁且玩家不在范围内使用 |
| proximity | unlock_0000、unlock_0010 | 保留场景中编辑的重复帧与20fps节奏；仅未解锁且有效玩家靠近时播放 |
| unlock | unlock_0000～unlock_0014 | 保留场景中编辑的重复帧与20fps节奏，不循环；播放完成保持最后一帧 |

- 靠近使用既有InteractArea的实际玩家碰撞重叠结果，复用WorldActionInteractable提供的NearbyPlayer，不另设一套距离判定。靠近提示不代表箱子已满足领取条件。
- 重复Unlock不重播；进出范围和领取奖励均不截断正在播放的unlock。暂停游戏也暂停动画。入树前Unlock保留状态，在Ready后播放；StartsLocked=false直接载入已解锁待机状态，不伪造一次解锁过程。
- 当前已增加0011～0014箱盖打开序列。领取完成后保持unlock最后一帧，不切回闭合的0010；沿用IsOpened/IsEnabled阻止重复领取并让出交互焦点。
- 保留全部原始图片画布、当前Scale/Offset以及RewardSpawn/InteractArea/家具的实际场景变换；测试从场景读取，不写回历史坐标。
- 最初序列帧专项通过20项断言（当时为11帧及旧位置）。此为历史结果；当前作者动画、自动开箱与访问策略的验收见第14节。

## 14. 唯一宝箱入口与自动发奖（2026-12-07）

本节记录开箱职责与流程。锁定挑战箱按第19节靠近自动显示说明，一次新的交互按键或点击气泡确认键才开始；成功后自动开箱及外部许可接口保持，不恢复独立控制台。

- 修复奖励表中13个缺失的Reward引用，全部指向共享RewardCatalog中的既有定义，不复制商店版/宝箱版效果；恢复ChestDropPresentation引用。保留15条条目的档次、概率加成和普通/稀有金币兜底。
- 通用`ChestAccessPolicy`只提供锁定时的交互、提示和外部解锁许可；`ChallengeChestAccess`只衔接挑战与宝箱。进行中不接受交互重启或外部解锁请求，挑战失败后仍按原规则清场。
- 挑战成功发布信号，衔接组件传入难度/完成数量上下文与本次玩家，调用`RewardChest.TryUnlockAndOpen(actor)`。宝箱解锁并播放已有完整unlock动画，结束后通过原有LootDropSystem从RewardSpawn生成真实金币或RewardPickup，开箱只成功一次。
- 奖励生成失败保留解锁状态和已固定的SelectedReward；提示玩家再次交互，不消耗宝箱，不每帧重抽。缺失开箱动画时直接执行掉落，不无限等待。正在选牌等临时占用同样可在结束后重试。
- 将来钥匙、机关等已获许可的来源统一调用`TryUnlockAndOpen(actor)`。未挑战时解锁会关闭尚未开始的挑战入口，不生成敌人、不伪造词条完成；失败且清场后可以解锁，不重置失败状态。战斗中请求被访问策略拒绝。此API只提供许可与开箱流程，不凭空实现钥匙获取、库存、品质、消耗事务或专用输入。
- 普通宝箱无需AccessPolicy或Challenge节点；机关只需调用通用开箱接口。旧`Unlock()`仍只表示解锁并播放视觉，不自动发奖，兼容原有调用；`TryOpen()`为立即执行一次掉落的底层接口，正常交互及自动成功流程均使用`TryUnlockAndOpen()`。
- 开锁许可只在`IsUnlocked=false`时检查。`StartsLocked=false`或已经通过`Unlock()`解锁的箱子，即使仍挂有访问策略，也应直接进入一次性开箱流程，不因旧挑战尚未初始化、配置不可用或进行状态再次被拒绝。尚未解锁的箱子继续由策略审批，进行中的挑战不能借此自行解锁。
- 12月10日Stage_test已解锁箱回归：实际读取`C_challenge_03`，复现`IsUnlocked=true/CanInteract=true`但`ChallengeChestAccess.CanUnlock=false`导致交互无效果。当时遗留的挑战适配器无法初始化，修正为已解锁箱不再重复检查开锁许可。当时该房间为不使用词条的弹幕穿越房，其TriggerArea直接生成是预期玩法，后续专用终点接入见第21节。`RunChallengeChecks.ps1 -ChestVisualsOnly`当次完成93项、原生退出码0，覆盖实际实例开箱落奖、不可重复领取、无效策略拒绝初始锁箱、外部解锁后可领取及原有挑战/动画/气泡检查。构建0错误、32条既有警告；此为房间实例专项，未运行整层Stage_test生成回归。
- 直接按键打开的独立宝箱须在实例上设置StartsLocked=false，并提供有效RewardProfile或LootTable。StartsLocked=true表示初始锁定，未配置访问策略时不允许玩家凭交互自行开锁；外部先调用Unlock后可再按键开箱，也可通过已授权的TryUnlockAndOpen完成整段流程。StartsLocked仅在_Ready初始化读取，运行中更改该导出值不改变IsUnlocked，修改初始配置后须重新运行场景。Test_begin中的RewardChest已显式设置false；不改变通用场景或挑战房的默认锁定值。
- 12月10日独立箱回归：`RunChallengeChecks.ps1 -ChestVisualsOnly -Rendered`完成87项、原生退出码0且无运行时ERROR。新增读取Test_begin实际宝箱实例、保留场景变换的隔离检查，通过玩家InputHoldTracker和WorldActionInteractable的按键路径启动原开箱动画，验证动画后真实奖励落地、一次性发奖、无挑战策略，以及初始锁箱须外部解锁。构建0错误、32条既有警告。首轮整房检查中宝箱断言同样成功，但退出时同房EmojiBoomEffect._ExitTree在父节点释放期间生成特效，出现add_child及资源释放错误，未将整房退出计为通过；日志保留在`.godot/challenge-check/test-begin-fullroom-stdout.log`与`test-begin-fullroom-stderr.log`。最终专项只将实际宝箱移入隔离容器，不修改家具、锚点、武器或爆炸逻辑。
- 验证：首轮宝箱/访问专项通过34项，最终完整`RunChallengeChecks.ps1`通过325项，专项与最终完整流程的原生进程退出码均为0。覆盖真实交互范围内启动、成功后动画结束才掉落、共享15条奖励配置、失败重试固定奖励、最后一帧保持、重复开箱、战斗中拒绝外部解锁、失败清场后允许解锁、未挑战直接解锁后关闭入口、控制器无宝箱时独立运行、入树前解锁不重复通知，以及原有多波战斗、奖励/交易与CSV回归。测试适配当前实际房间的生成器与家具配置，没有恢复旧坐标或旧敌人数值。
- 构建0错误（完整编译32条既有警告，增量编译0警告），`git diff --check`通过。受限环境首次启动停在引擎初始化，未进入Probe；随后在正常权限下使用同一隔离APPDATA/LOCALAPPDATA完成上述检查。无窗口模式的既有custom_samplers诊断仍由原有规则单独识别，未修改相关shader或引擎。

## 15. 奖励配置编辑器往返修复（2026-12-07）

后续再次出现相同错误，已在真实编辑器模式复现：缺少Tool声明的奖励依赖在加载时变为null，保存后又移除了13条Reward引用及Presentation。上次325项游戏进程检查没有覆盖编辑器保存，因此只修复文件不能阻止复发。

现已补齐奖励与其配置数据依赖的Tool声明、修复资源引用，并细化错误到具体条目或字段。编辑器副本保存前后均保留15/15引用、72项数据断言完成；插件UID/退出诊断限制如[奖励规范第7节](REWARD_SYSTEM.md#7-编辑器保存与奖励引用2026-12-07)所述，不把它描述为无错误的完整编辑器通过。此次保留用户已将示例额外波次改为1项的配置；边界检查只在内存测试副本中补齐所需波次，不恢复正式场景旧配置。

- 本次`RunChallengeChecks.ps1 -RewardsOnly`通过110项，`-ObjectivesOnly`通过219项，两个原生进程退出码均为0。奖励专项保留实际掉落、固定快照、无效字段诊断、共享资源、概率、交易与CSV；挑战专项新增所有成功目标在动画结束后真正打开箱子并固定奖励的断言，覆盖额外波次、限伤、限时、家具保护、反制与外部谜题。
- 本次完整回归没有通过：在GridPlanningRules的正式网格规划加载场景过程中发生`gchandle.is_released()`原生崩溃（退出码-1073740791）。该阶段检查保留在完整模式，不以专项替代完整通过；本次未修改网格生成器或展开引擎崩溃修复。
- 构建0错误、32条既有警告；资源文件现有15条Reward引用及Presentation，未改动场景中的家具、锚点与动画设置。编辑器缓存的旧C#类型/空引用须通过重启Godot清除后再测试。

## 16. 两种挑战房家具布局（2026-12-07）

| 场景 | 布局 | 家具 |
|---|---|---|
| C_challenge_01 | 环形宴会擂台 | 四角各1张方桌和2把相向椅；北侧2辆餐车；左右各2盆绿植，共18件 |
| C_challenge_02 | 双翼街机竞技场 | 左右翼各6台街机和2把休息椅，北排正面、南排背面；北角2盆绿植、侧边2个垃圾桶，共20件 |

- 家具全部实例化既有家具场景，位于ChallengeFurniture下的布局分组，各组开启Y排序；实例使用绝对ZIndex=2，保留原有拾取、投掷、破坏及导航源碰撞。C_challenge_02的根节点名称同步为场景自己的编号。
- 保留原有地面/反射、外墙配置、宝箱及RewardSpawn/交互范围、战斗区域、生成器与波次参数。参考图的外圈墙及门位不作为额外固定墙加入内容场景，仍由楼层提供；宝箱继续是唯一挑战交互入口。
- 北侧餐车之间留出800像素净宽；两房间均保留中央纵向通道及横向通路。按实际StaticBody2D形状检查，所有38件家具的碰撞均在现有导航范围内、没有家具间碰撞重叠，也不占用检查的中央通道。
- Godot图形进程实际加载两房间，CountFurniture分别为18/20，完成碰撞/通道检查与真实预览，退出码0。临时报告与预览位于.godot/challenge-layouts，不写入正式素材目录。
- 既有挑战/网格检查改为递归读取实际家具实例，避免把布局分组数当作家具数或继续要求历史的6件布局；不回写场景坐标来满足测试。
- 家具布局更新后重新运行挑战专项，完成219项断言，包含家具保护成功/失败与挑战结束后开箱发奖；本次未重新运行完整网格回归。

## 17. 家具实例内部引用（2026-12-08）

- 家具可以直接放在房间根节点，也可以位于布局分组。重排层级后必须保留实际全局变换，并检查实例上的节点路径覆盖；重复使用同一PackedScene不需要拆分场景UID或资源ID。
- C_challenge_01的Table2～4、LeftChair2～4、RightChair2～4曾覆盖GrabAreaPath、HighlightSpritePath、HitFlashSpritePath、RigidBodyPath、HitboxAreaPath，路径指向第一件同类家具。移除这9件家具共45项错误覆盖，继承模板内RigidBody2D及其子节点的相对路径。仅调整引用，不恢复旧布局或改动家具基础逻辑。
- 描边材质已由家具脚本按实例复制，受击材质也为每件家具独立创建；错误的目标Sprite引用仍会使多个实例操作同一精灵，因此修改材质ID或Godot实例ID不能代替修正节点路径。
- 当前用户重排后的两个房间分别包含21/23件家具，均直接位于房间根节点。专项运行验证全部44件家具的不同实例ID、五类引用均属于自身、描边参数隔离，以及实际调用TakeDamage后仅本件精灵切换受击材质并恢复；2248项断言完成，进程退出码0。临时检查位于.godot/furniture-bindings；无窗口渲染仍输出引擎既有custom_samplers诊断，本次验证的是节点与材质状态，未重新进行图形外观验收或完整挑战/网格回归。

## 18. 家具保护改为可配置保留比例（2026-12-08）

- 配置入口为ProtectFurniture.tres的FurniturePreserveRatio，默认0.7，即70%；有效范围为大于0且不超过1。房间默认共享该资源，需要单房差异时使用独立的ChallengeDefinition副本。禁用词条使用Enabled或从Definitions移除，不以无效比例代表禁用。
- ChallengeRoomController沿用CountFurniture的有效家具和区域判断。准备阶段用当前数量预览具体件数，真正开始时将当前数量传给ChallengeRun.Start；运行副本记录FurnitureStartCount，并将最低保留件数锁定为ceil(开战有效家具数 × FurniturePreserveRatio)。目标至少1件，空房不能开启家具保护。战斗中不重新计算目标，仍在全部清场时按剩余有效家具数结算。
- TargetCount不再是家具保护的配置入口，仅在本次运行副本中存储算出的件数；TargetCountBonusPerTier仅用于反制次数，不叠加隐藏的家具数量要求。共享资源和房间家具的摆放不被运行过程改写。
- 提示及HUD均显示具体件数，不显示百分比。当前实际场景C_challenge_01有21件，默认要求15件；C_challenge_02有23件，默认要求17件。例如战斗中显示“剩余家具22件 / 至少保留17件”。若修改家具摆放，下一次开启时自动重新计算，不写死这两个示例数量。
- 验证：RunChallengeChecks.ps1 -ObjectivesOnly完成307项，原生进程退出码0。覆盖两房实际数量、70%及自定义90%、整数边界向上取整、100%保留、无效比例、空房、目标锁定、共享配置不变、数值提示、刚好达标成功/少1件失败，以及清场和宝箱奖励联动。构建0错误；此次未重新运行完整网格回归。

## 19. 挑战说明气泡与统一世界说明（2026-12-09，已接入）

挑战箱、商品和RewardPickup均采用OnFocus：靠近并聚焦即显示说明，一次新的确认动作才开始挑战、购买或领取。它们共用独立视图，气泡不启动Dialogic Timeline。原家具、房间、掉落锚点和动画配置保留；范围及业务条件仍来自原所有者。具体回归与图形验证另记，不把“已编译”视为全部验收通过。

### 19.1 范围与交互方式

宝箱是挑战房唯一的世界交互入口；气泡是该宝箱的说明与确认界面，不是第二个控制台，也不接管挑战执行。商品与可交互奖励复用同一显示组件，确认动作分别委托各来源业务。

| 来源 | 进入有效范围并聚焦 | 进一步操作 | 离开范围 |
|---|---|---|---|
| 尚未开始的挑战宝箱 | 自动显示固定的挑战说明及气泡确认键，不叠加世界按键 | 一次新的交互动作或点击确认键，校验通过后才开战 | 立即撤销确认资格并收起气泡；再次靠近自动查看同一组词条 |
| 商店商品 | 自动显示名称、说明和“购买”按钮，不再先按一次键查看 | 点击购买或一次新的交互动作，复用当前购买事务 | 关闭说明；未购买不扣款、不改变商品 |
| 已落地、未领取的RewardPickup | 自动显示固定奖励的名称、说明和“领取”按钮 | 确认后才领取或进入选牌 | 关闭说明；未开始领取不消耗奖励、不重抽 |
| Coin等自动拾取物 | 保留现有自动拾取 | 无说明确认步骤 | 沿用原行为 |

普通已解锁宝箱继续显示原世界交互键并按键开箱，不强制套用挑战确认。家具、普通世界武器的拾取仍属于物品系统；第一版只接RewardPickup和ShopProductDisplay，不修改WorldItem的基础拾取/伤害判断。共享协议保留OnInteract/OnFocus两种打开方式，当前挑战箱由访问策略启用OnFocus；不按奖励名称写分支，不把可支持的来源硬编码成只有这三种业务。

### 19.2 挑战箱的目标流程

```mermaid
flowchart TD
    A[进入宝箱范围并获得焦点] --> D[自动打开挑战说明气泡\n尾巴指向宝箱BubbleAnchor]
    D -->|一次新的按键或点击确认\n实时校验通过| E[关闭说明\n启动一次挑战、计时和波次]
    D -->|离开范围或关闭| F[撤销确认资格并收起气泡]
    F -->|重新进入范围并聚焦| D
    E --> G[战斗HUD显示进度\n全部清场后结算]
    G -->|成功| H[自动开箱动画结束后掉落奖励]
    G -->|失败| I[清场解锁通路\n本次挑战不可重试]
```

- 靠近与自动展示不调用StartChallenge，不锁门、不生成敌人、不开始计时，不计作一次挑战机会。关闭说明后可以重新查看同一组已固定词条。
- 挑战箱无需“世界按键收起→打开说明”的首交互阶段，也不重复显示世界按键。共享Presenter仍兼容需要OnInteract的其他来源：通过KeyHintPresenter.HideAndNotify的真实完成通知衔接，按键原本不可见时立即打开气泡，不复制等待秒数。
- 确认使用InteractionKeyButton（继承Button），默认黑色涂鸦圆底、白色当前绑定交互键；圆形按键本身即可点击，不旁置E或重复绘制“开始”文字。保留鼠标点击、键盘焦点确认和来源ActionName对应的动作；开始/购买/领取语义保留在辅助访问名称中。鼠标离开按钮不等于玩家离开宝箱范围。
- 确认成功立即启动挑战并撤销气泡输入，不等待气泡收起动画才开始计时；启动复查失败则不消耗挑战机会，保留说明并更新禁用原因。
- 气泡打开期间保持玩家可移动，默认不暂停游戏、不调用过场接管，也不启用Dialogic对话输入。气泡不提供关闭按钮，玩家远离有效范围后自动收起；Esc可主动关闭并抑制当前来源立即重开，不恢复重复世界按键。离开再靠近会自动恢复；仍在范围内也可用新交互动作重新查看，但该次动作不同时开始挑战；同一次Esc不能继续打开战斗菜单。
- 进行中的战斗使用ChallengeHUD，不反复弹出启动说明。失败清场后显示只读结果气泡：加粗大字“哎呀，出错了”，下方红色小字“无论出现什么问题，有可能是我们的错误，无法重试”；不再显示原挑战名称、目标、具体失败原因或确认键，也不能重新开始。详细原因仍保留在ChallengeRun中，活动战斗HUD显示失败后需继续清场。普通锁箱和配置异常可显示原因，但不能因此绕过启动资格。
- 成功后仍由ChallengeChestAccess请求TryUnlockAndOpen，宝箱按原unlock动画结束后发奖，不增加第二次“领取宝箱奖励”确认。开启失败的固定奖励重试不重新启动挑战。
- 钥匙/机关将来从通用许可入口解锁时，关闭该箱正在显示或等待打开的挑战说明；不伪造挑战成功，不启动敌人，不改变第14节的战斗期间拒绝解锁规则。

### 19.3 UI会话状态与取消

UI状态与ChallengeRun的Ready/Running/Succeeded/Failed独立。查看说明不能把Run提前标为Running，也不新增一套挑战状态机。

| UI状态 | 画面与输入 | 允许的下一步 |
|---|---|---|
| Hidden | 无当前说明会话 | 有效聚焦后进入按键提示或自动说明 |
| KeyPrompt | 为OnInteract来源保留的世界按键阶段；当前挑战箱/商品/奖励跳过 | 打开说明或离开 |
| Opening | 气泡打开过渡；“开始”暂不可确认；OnInteract来源另等待世界按键真实收起 | 仍有效则进入BubbleReady，否则取消 |
| BubbleReady | 显示说明与本来源动作按钮 | 新的确认动作、关闭、目标失效或离开 |
| Submitting | 动作已提交，按钮立即锁定 | 接受则关闭/移交选牌；拒绝则刷新原因与资格 |
| Closing | 立即无交互资格，仅继续播放显示退出动画 | 结束后隐藏；有效的新会话可取消旧动画并重开 |

每个会话绑定具体来源实例、具体玩家、一次会话版本和当前内容版本。离开范围、失去有效焦点、玩家死亡/离树、来源隐藏/删除/售罄/已领取、打开其他模态UI、换层与场景卸载都使旧确认失效。退出动画不能延长购买或挑战资格；销毁来源时立即释放引用并清理其临时UI，不强求等待动画结束。

动画回调、Button回调和异步完成通知必须核对来源及会话版本。快速进出范围、重开气泡或切换商品后，旧回调不能重新打开已关闭气泡、关闭新气泡、启动旧挑战或购买新聚焦商品。Closing期间重新进入时取消旧收起，以最新目标和新版本恢复。

### 19.4 输入、防连触与焦点

1. 自动展示不需要开场按键。说明展开后，一次新的按下/当前配置的长按确认即可开始；按住交互键进入或展开期间的旧动作不能确认，必须结束原手势后再次按下，松开本身不能当成“开始”。OnInteract来源或Esc关闭后的手动重新查看仍只消费查看动作。过滤键盘echo；长短按仍经InputHoldTracker仲裁，不另写一套按键计时。
2. 气泡仅接受鼠标点击或来源ActionName指定的交互动作（默认interact），不将通用ui_accept转发为确认。默认空格属于冲刺，即使同时属于ui_accept也不能购买、领取或开始挑战；Presenter不消费该事件，冲刺输入继续传递。气泡Confirm按钮强制FocusMode=None，防止Button自身通过键盘焦点响应ui_accept。只根据真实交互动作的松开/重新按下启用确认，不等待无关的ui_accept松开。同帧只提交一次；Submitting阻止连点或同时点击与按键重复开战、付款或领取。交互动作仍支持改键，不在代码中固定物理E或修改全局InputMap。
3. SamplePlayer的原始仲裁查询仍为非消耗查询；IsActionJustPressedGlobal增加WorldInteractionFocus的“已消费/被气泡占用”检查，覆盖_Process轮询路径。气泡内部读取原始仲裁动作并在确认时消费；仅调用Viewport.SetInputAsHandled不足以阻止轮询穿透。原玩家移动、攻击和WorldItem基础逻辑不因此重写。
4. UIManager下同一游戏视口只有一个有效的世界说明所有者。沿用WorldActionInteractable的真实Body重叠及最近目标；ShopRoomDisplay继续按现有InteractionAnchor距离产生候选，不新增另一份碰撞圈。接入商店时，通过轻量WorldInteractionFocus比较这些现成候选，并统一输出当前所有者；不能保留两个各自消费E、各自争抢同一气泡的循环。
5. 挑战箱、商品、奖励的自动说明按有效最近目标切换，同一视口只显示当前焦点。共享协议中显式OnInteract来源才保留范围内的固定所有权；离开或失效即释放。旧按钮始终绑定旧来源和会话版本，不能通过迟到回调对新目标执行。
6. 点击区域仅气泡面板和按钮拦截鼠标；屏幕其他位置不加全屏遮挡。接入既有UIManager.IsMouseOverUI，防止点击“开始/购买/领取”同时触发鼠标攻击。
7. Esc、选牌和暂停菜单有明确优先级：模态选牌/菜单优先于世界气泡；世界气泡打开时一次Esc先关闭它并消费取消输入。自动说明若被主动关闭，抑制同一目标的自动重开，直到离开/切换目标，或玩家用新交互动作明确重新查看；重新查看这一步不同时购买/领取。
8. SkillWindow是BattleSceneManager默认加载的常驻技能栏，IsOpen/Visible不能作为世界交互阻断条件。技能详情SkillDetailWindow通过原PauseManager暂停，仍会阻止交互；关闭详情后应恢复。宝箱、商品和RewardPickup共用此规则，不能因为HUD存在而失去焦点、按键或说明。

### 19.5 显示组件、锚点与Dialogic复用

`scenes/ui/components/InteractionBubble.tscn`以当前Dialogic的`textbubble_A`为视觉参照，直接引用原text_bubble.gdshader，材质按实例复制；尾巴采用同样的Curve2D曲线、渐细Line2D及CanvasGroup合成方式，正文和动作使用独立RichTextLabel和Button。原text_bubble.gd的尾部计算写在_process中，没有单独可调用的尾部接口；它与DialogicNode_DialogText依赖全局文字/选择信号，因此不直接运行整个插件场景，也不修改第三方插件。此处是适配其视觉实现，尾部并未与插件共用一份函数。

不调用Dialogic.start/end_timeline、不占用current_timeline、不创建宝箱角色或为每个随机词条编写Timeline。NPC与P2继续使用既有Dialogic流程。说明文本作为内容显示，不拼接成可执行的Timeline脚本。

```text
RewardChest                              通用开箱/掉落
├─ AccessPolicy                          ChallengeChestAccess：挑战访问与确认适配
├─ InteractArea                          唯一现有交互范围，保留实际变换
├─ HintLabel/KeyHintDisplay               普通开箱的世界按键；自动挑战说明期间隐藏
├─ BubbleAnchor                          新Marker2D，尾巴指向的位置，可在场景中编辑
├─ Visual/AnimatedSprite2D                原宝箱序列帧，不受说明动画驱动
└─ RewardSpawn                           原掉落点，与气泡锚点独立

UIManager/GameUILayer
└─ InteractionBubblePresenter            当前说明会话与UI生命周期
   └─ InteractionBubble                  纯显示场景
      ├─ Surface (CanvasGroup)           只合成纸面与尾巴，统一淡出
      │  ├─ Tail                         Curve2D生成的渐细Line2D
      │  └─ Background                   跟随Body实际变换，使用Dialogic背景Shader
      └─ Body                            本体弹出/收起缩放
         ├─ Rows/Title/Description        动态说明，可换行
         └─ Rows/Actions/Confirm          InteractionKeyButton：可点击的反色交互键
```

气泡使用屏幕空间字号，锚点通过当前视口的世界到屏幕变换定位，尾巴始终指向BubbleAnchor；面板可向屏幕内侧避让，不能为避让移动宝箱或家具。世界按键、BubbleAnchor、RewardSpawn三个位置独立，默认读取源场景实际摆放，不恢复历史坐标。商店商品另加BubbleAnchor，不借用InteractionAnchor或PriceAnchor来定位说明。

展开和收起期间，尾尖实时跟随来源的屏幕锚点，本体以FollowSpeed缓动追踪目标位置，从两端的相对运动产生拉伸和回缩。根部沿朝向目标的一侧滑动并深入背景内部，角落的出射方向连续混合，避免切换连接边时突然翻转；锚点落在面板内部时隐藏尾巴。Tween每次推进缩放后同步更新曲线和纸面变换，避免一帧错位。业务会话关闭后立即无确认资格；视图仅以弱引用继续跟随最后的视觉锚点至淡出结束，来源已销毁时用最后有效位置收起，不延长交互或持有来源业务状态。切换新来源先就位，不从旧商品或房间拖向新来源。纸面和尾巴通过Surface的SelfModulate统一淡出；正文及按键在外层Body同步淡出，避免与按键遮罩的CanvasGroup嵌套产生黑方块。

来源可配置BubbleScene；WorldActionInteractable另提供BubbleAnchorPath。气泡根节点导出MaximumWidth、FontSize、ScreenOffset、FollowSpeed、BubbleColor、TailWidth、TailCurvature、OpenSeconds和CloseSeconds；布局默认边距12像素、内边距20像素，尾巴跟随背景颜色，TailWidth默认48屏幕像素并随本体缩放。TailCurvature范围0～1、默认0.6，只控制曲线弧度：0为直线，1为更明显的弯曲。FollowSpeed默认5，越小本体追踪越慢、动态拉伸越明显，越大追踪越紧；0表示立即跟随。静止时同一竖线上的两端仍接近直线，可用ScreenOffset.X调整静止布局，例如(160,-80)让本体位于右上方。拉伸不由TailCurvature单独产生，也不改变交互范围或退出时长。需要独立样式时创建InteractionBubble的继承场景，在来源的BubbleScene指定；打开方式由来源协议AutoOpenBubble决定。UI被关闭时先撤销按钮资格，再完成视觉收起；不得先隐藏整个UI父级而让动画不可见。每个气泡材质参数独立，不能串到其他实例。

### 19.6 职责与具体接口改动

以下为当前实现接口。显示协议位于`InteractionBubbleData.cs`，商店适配在`ShopRoomDisplay.Bubble.cs`，不把业务判断移入气泡。

| 所有者 | 实施职责 | 明确边界 |
|---|---|---|
| WorldActionInteractable | 提供当前NearbyPlayer/焦点变化与实际范围复查；自动说明来源不显示重复世界按键；接入统一输入消费 | 不能下一帧无条件Visible=true把收起中的按键重新显示；不计算挑战或购买条件 |
| WorldInteractionFocus | 对各来源已算出的有效候选做轻量仲裁，持有动作消费记录；读取Presenter的已固定来源 | 不重复做房间生成、碰撞范围、奖励资格或抽奖；不新增Autoload |
| InteractionBubblePresenter | 由UIManager加载一个实例；管理上述UI状态、来源/玩家/版本、锚点跟随、动画衔接、焦点和确认事件 | 不直接调用波次、扣钱、发奖或更改随机结果 |
| InteractionBubble | 布局、文字、尾巴、按钮禁用样式、动画与ConfirmRequested/Opened事件 | 不决定CanStart/CanPurchase/CanClaim；不轮询E并执行业务 |
| InteractionKeyButton | 可点击的涂鸦键位、实际改键显示及Button各状态调色 | 复用InteractionKeyHint和字形Shader；只发出原Pressed，不轮询交互动作或判断业务资格 |
| ChallengeChestAccess | 通过AutoOpenPreview启用靠近自动说明，提供挑战数据与能否开始/原因；确认回调实时复查后调用StartChallenge | 查看资格与CanStart分开，不复制词条抽取/结算；兼容旧ActivateLocked查看入口，但不直接开战 |
| ChallengeRoomController | 保留本次固定词条、准备态说明、CanStart、正式StartChallenge及战斗执行 | UI关闭不重置Run；预览不提前锁定家具目标件数 |
| RewardChest/ChestAccessPolicy | 策略提供HasPreview/AutoOpenPreview；箱子仅在未解锁且可查看时转发自动说明，保持普通箱、外部许可及开箱/掉落职责 | RewardChest不增加ChallengeRoomController类型引用；普通策略默认不自动说明，已解锁箱保留原按键开箱 |
| ShopRoomDisplay | 提供FocusedProduct、现成价格/资格缓存、购买结果；TryPurchaseFocused接收预期Offer，在内部UpdateFocus之后核对身份，再调用购买服务 | 库存和扣款仍交ShopPurchaseService；旧按钮的目标不匹配就拒绝，不能刷新焦点后改买另一个商品 |
| RewardPickup | 提供固定Reward的展示信息与领取条件；有效确认走TryClaim | 奖励/选择仍委托原服务；飞行期间不能领取；已领取或领取进行中不能重入 |

`InteractionBubbleData`传递标题、说明、动作文案、可确认状态、锁定原因和Identity，另以ShowAction控制动作行、EmphasizeTitle控制大字加粗；两者默认保留原有普通样式。空说明不占正文行，隐藏动作行同时拒绝Presenter键盘确认。视图只读取表现数据，不按挑战状态或文案分支。`IWorldInteractionSource`提供来源、玩家、原有范围、打开方式、锚点、可选BubbleScene及确认回调。不复制RewardDefinition或ChallengeRun的可变业务数据；新增来源实现该协议，不修改气泡内部的业务类型枚举。

确认入口依次检查：仍是原来源和玩家→来源仍在树且有效→仍在该来源真实范围/焦点→会话及内容版本有效→最新业务资格。通过后只委托原业务入口执行一次。即使按钮刚才显示可用，也不能用旧UI缓存代替这次复查。

挑战说明使用已抽定的词条和当前准备态描述，不在查看、关闭、重新靠近时重抽。首行直接显示ChallengeName（多词条以“ / ”连接），下方只显示StatusDescription，不再添加固定的“挑战说明”或重复挑战名称；原StatusText仍供HUD使用。ChallengeChestAccess负责失败专用文案和只读表现。气泡打开时读取一次，当前可见会话每0.2秒刷新显示数据；相同正文不重写，不为其他目标检查资格。商店仍复用自身事件失效缓存，气泡读取不会使卡池每帧重算。确认时立即重查家具数：与最后展示不同则先更新说明和会话版本，要求重新确认；正式件数仍由ChallengeRun.Start锁定。

### 19.7 商品与奖励的行为约束

- 商店气泡展示本次ShopOfferInstance的名称与说明；随机武器已解析成固定物品，不能查看一次重抽一次。地面仍只显示图标、金币图标与价格；气泡不重复余额、库存、售罄或价格行，保留此前精简约定。
- 不符合购买条件的商品继续存在，气泡仍可查看；“购买”按钮禁用并显示原因。构筑、金币、折扣、容量等变化使原缓存失效，恢复条件后原地开放；沿用SHOP_SYSTEM.md第7节的通知合并与成交复查，不逐帧遍历卡池。
- 购买按钮仍调用唯一ShopPurchaseService。选择型商品在有效确认后先扣款、消耗一次库存，再揭示候选；主动放弃不退款。关闭未购买的说明不收费，也不生成候选。系统中断/发奖失败继续走原回滚，不另写一套气泡扣款。
- 免费奖励的确认动作语义为“领取”，默认圆形按钮显示实际交互键，不显示“购买”或金币价格。名称、图标、说明直接读取已固定的RewardDefinition/ItemDefinition展示接口；资格查询只读，不揭示随机卡牌候选，不改变奖励与随机序列。
- RewardPickup确认领取后才进入原选择流程；选牌时主动放弃仍消耗本次奖励。暂时无法领取时保留奖励与禁用原因，条件变化后更新；查看和关闭说明本身不构成放弃。
- 开始交易/领取后，世界说明先让出焦点并禁用按钮，后续由原交易或选牌会话负责。离开范围只关闭世界说明，不能把它当作取消已付款选择而退款、恢复库存或重抽；场景卸载的系统取消仍由原来源按既有规则处理。
- 库存耗尽、奖励已领取/放弃后立即从聚焦候选移除并关闭气泡；默认单份商品整体消失。多份库存成功后可继续显示同一商品并刷新资格，但必须有新的确认动作，不按住自动连买。

### 19.8 接入顺序与迁移记录

1. 先实现独立气泡显示场景：动态正文、动作Button、锚点到屏幕定位、尾巴/避让、显示/收起；做可编辑的预览，不使用Dialogic Timeline或修改插件。
2. 补齐KeyHintPresenter的收起完成通知与可取消衔接，WorldActionInteractable提供按键显示策略/焦点变化，加入新手势确认门槛与一次动作消费；关闭动画时也有完成通知。
3. ChallengeChestAccess通过AutoOpenPreview启用靠近自动预览，确认才调用既有StartChallenge；RewardChest按未解锁、未打开和HasPreview转发，避免把普通箱也强制改成自动说明。进行中的挑战不提供启动预览，失败清场后只读展示。
4. 在reward_chest.tscn新增BubbleAnchor及可编辑的气泡配置，复用C_challenge_01、C_challenge_02实际实例；验证stage_test中的两房。保留现有家具、交互范围、RewardSpawn、动画序列、速度与变换，Stage_hotel和楼层生成器不增加预览业务。
5. 复用同一显示协议接RewardPickup的OnFocus说明/领取，再接商店FocusedProduct的OnFocus说明/购买；接入WorldInteractionFocus统一这些来源的所有权与动作消费。商店旧Info面板迁移后不再同时显示两份说明。
6. 对应规范、F6预览和隔离回归同步更新；旧307项挑战、135项按键结果不替代新流程验收。旧商店Overlay/Info节点保留兼容原场景引用，运行时隐藏，说明只有气泡一份。实际完成结果见第19.10节。

### 19.9 验收清单

- 靠近并聚焦自动显示说明，不出现重复世界按键；波次、计时、封锁和Run.State均未启动，关掉再看不改变随机结果；一次新的交互按键或点击才开始。
- 自动说明无需等待不存在的世界按键动画；OnInteract兼容来源仍保留真实收起通知。关闭动画、零时长、快速离开/回来与卸载均无卡死、孤儿节点、错位或旧回调重开。
- 按住交互键进入、展开期间的旧动作、松开与键盘echo不能误触“开始”；鼠标和键盘同时确认只启动一次，点击按钮不触发玩家攻击或另一装置。
- BubbleAnchor尾巴在Camera2D Zoom=1/0.43/0.2下正确指向宝箱，文字保持可读；靠近屏幕四边有避让；自定义世界按键/气泡/掉落锚点的位置独立保留。
- 离开、死亡、失去有效焦点、目标删除/打开或换层立即拒绝旧确认；动画仍在收起时也不能远程开启挑战/购买/领取。
- 开始前家具件数或可行性变化会刷新/阻止旧确认；目标件数在真实开战时才锁定；失败不能重试，战斗/结算与原波次规则一致。
- 成功仍在开箱动画结束后真正弹出奖励；普通已解锁箱、固定奖励失败重试、机关/未来钥匙入口不被强制改成挑战说明。
- NPC/P2气泡与世界说明互不启动、结束或覆盖对方的Timeline；气泡显示时玩家能移动并离开；一次Esc只关闭最上层有资格处理的UI。
- 商品/奖励自动说明只聚焦一个目标；切换及快速移动不买错/领错；锁定商品仍能查看，条件恢复无需离开；金币/资格缓存没有静止逐帧重算。
- 看说明、关闭或重新靠近不扣款、不耗奖励、不产生随机候选；选择型商品先付款，主动放弃不退款；免费奖励放弃按原规则消费机会，系统中断继续按原规则恢复。
- 默认单份售罄/奖励消费后图标、描边、价格及气泡消失；Coin保持自动拾取，家具与普通武器的基础拾取/投掷/伤害行为不变。

### 19.10 实施与验证记录（2026-12-09）

- 首次接入通用InteractionBubble/Presenter、来源协议及焦点仲裁时，挑战箱采用按键查看再确认，商店与RewardPickup靠近自动说明；当时的验证保留如下。当前挑战箱已精简为靠近自动说明，最新结果见本节末尾。视图复用Dialogic原背景Shader，不启动Timeline、不修改插件。UIManager按视口创建，不新增Autoload；房间及生成器不接管说明业务。
- `RunChallengeChecks.ps1 -ChestVisualsOnly`：65项通过，原生退出码0。包含真实房间宝箱的首交互只查看、收起回调、离开取消、旧会话失效、真实Button开启、长按防连触、Zoom=1/0.43/0.2锚点跟随、四角避让、免费奖励与商品切换身份复查，以及原开箱/重试/外部解锁规则。
- `RunChallengeChecks.ps1 -ObjectivesOnly`：307项通过，原生退出码0，原多波战斗、家具目标及清场奖励规则保持。
- `RunChallengeChecks.ps1 -RewardsOnly -Rendered`：118项通过，原生退出码0，使用项目实际GL兼容渲染。包含锁定商品可读、资格原地恢复、静止缓存、折扣只用一次、付款/库存/主动放弃、固定奖励与CSV规则。`-Rendered`只切换渲染后端，不删减断言。
- `RunKeyHintChecks.ps1 -Rendered`：154项通过，含真实范围同步、隐藏父级下的按键收起、动画重入/卸载、独立实例样式及GPU轮廓/镂空/缩放。
- F6预览入口为`scenes/tests/InteractionBubblePreview.tscn`。图形验证通过真实视口鼠标事件点击“开始”一次；截图`.godot/interaction-bubble-check/preview.png`已人工检查背景、正文、尾巴及动作布局。源场景BubbleAnchor可移动，独立样式通过BubbleScene指定继承场景。
- C#构建0错误；全量重新编译仍有32条既有警告。`git diff --check`通过。当前检查使用实际场景相对变换，没有恢复家具、锚点、检测区、商品位置或宝箱动画。
- 限制：此次未重跑完整Stage_test/Stage_hotel网格装配。无窗口`-RewardsOnly`重查两次均在完成76项后、加载后续房间资源时出现`gchandle.is_released()`原生崩溃，未作为通过；失败日志保留在`.godot/challenge-check/rewards-failed-stdout.log`、`rewards-failed-stderr.log`。GL模式通过不表示该原生释放问题已修复，也不替代完整网格验收。

后续尾部连接修复：`-ChestVisualsOnly -Rendered`完成68项、原生退出码0，新增离开范围后的缩放连接、无业务会话时相机移动的尖端跟随，以及动画结束后不恢复确认。实际图形检查包含正常展开与收起中的`.godot/interaction-bubble-check/preview.png`、`closing.png`，确认曲线连接及合成淡出无亮色接缝；构建0错误、32条既有警告。本次没有重跑其余专项或完整网格。

后续确认按钮更新：Confirm改为可复用InteractionKeyButton，默认黑底白键，按下反色，独立配置四种状态及禁用颜色。`RunKeyHintChecks.ps1 -Rendered`完成162项，宝箱/气泡GL专项仍完成68项，均正常退出；实际气泡预览验证一次鼠标点击、白色字形和圆形外区域，截图确认无黑方块、无附加动作文字。共享Shader新增GlyphColor，原默认黑色及透明度规则保持。本次仅调整UI及对应说明，没有修改交易、挑战结算或房间生成规则。

后续动态拉伸修复：此前只增加TailCurvature，本体仍瞬间跟随，不能产生Dialogic示例中的拖拽形变。现增加FollowSpeed、实时尾尖/缓动本体、方向自适应根部与角落连续过渡。`-ChestVisualsOnly -Rendered`完成72项、原生退出码0，新增移动时本体滞后、追上后回缩、0/1弯曲度与锚点保持的检查。实际GL预览保留一次点击与圆形按钮外区域检查，额外输出`stretched.png`、`settled.png`，已检查长尾拉伸及追上后的短尾。F6预览可按住右键移动尾尖，松开观察追上过程。构建0错误、32条既有警告，本次没有重跑其余专项或完整网格，也没有修改现有字体、按钮参数或房间/家具摆放。

后续靠近自动说明优化：ChallengeChestAccess通过通用访问策略的AutoOpenPreview启用自动说明，RewardChest仅在未解锁且有预览时转发；普通箱、运行中的挑战及已打开箱不强制进入说明。`RunChallengeChecks.ps1 -ChestVisualsOnly -Rendered`完成76项、原生退出码0。覆盖两房真实宝箱的自动说明、Button确认、玩家InputHoldTracker仲裁后一次新按键开始、按住进入与松开不误触、离开使旧确认失效、主动关闭不立即重开、战斗中不再显示开始说明、失败结果禁用，以及普通已解锁箱仍按键开箱、成功动画结束后发奖和外部解锁入口。`-RewardsOnly -Rendered`另完成119项、原生退出码0，覆盖共享奖励、购买资格与事务、CSV、普通箱及动画。普通箱测试放在独立区域，避开前序用例残留领取物的焦点；动画测试等待真实展开完成，并根据作者的左右偏移选择拉伸方向，没有修改实际气泡偏移、字体、确认键参数或家具/锚点位置。构建0错误、32条既有警告；本轮未重跑完整楼层网格或全部战斗目标专项。

后续气泡内容精简：移除固定“挑战说明”，由ChallengeRoomController分别提供ChallengeName与StatusDescription；失败专用文案和只读标记由ChallengeChestAccess提供。视图支持ShowAction/EmphasizeTitle，失败标题放大加粗，空正文与动作行不占布局；只读短提示按可用宽度缩小字号、最小12px，默认失败红字保持一行，切换来源恢复原字号及样式。`RunChallengeChecks.ps1 -ChestVisualsOnly -Rendered`完成80项、原生退出码0，新增名称/正文分离、失败大字与单行红字、隐藏动作以及切回奖励的样式恢复检查。GL实际预览鼠标确认1次、圆角外区域检查通过，已检查`preview.png`与`failure.png`，失败视图没有目标描述、重复原因或灰色确认键。构建0错误、32条既有警告，未重跑完整楼层或全部目标专项。

12月10日正式运行修复：先前87项使用替代玩家，未加载BattleSceneManager默认UI，漏掉常驻SkillWindow被误判为模态窗口的问题。正式玩家回归在修改前复现：宝箱已解锁且真实身体重叠，暂停/选牌均为false，但Suspended=true、无焦点和按键；原因是技能栏默认IsOpen=true。现移除该HUD阻断判断，技能详情继续通过PauseManager暂停。`RunChallengeChecks.ps1 -RealPlayerChestOnly -Rendered`使用原MainCharacter、默认BattleHUD/BattleMenu/SkillWindow与Test_begin实际宝箱实例，8项通过、原生退出码0且无运行时ERROR；不手动调用玩家仲裁器或宝箱_Process，正常帧输入完成一次开箱与真实掉落，并检查详情打开/关闭、离开收起及防重复。`-ChestVisualsOnly -Rendered`重新完成87项。已检查`.godot/challenge-check/real-player-chest-ready.png`，正式HUD显示时交互键可见；修改前后日志分别保存在`real-player-chest-before-fix-*`与`real-player-chest-*`。构建0错误、全量32条既有警告；本次没有更改宝箱锁定语义、家具/锚点或楼层生成流程。

2026-12-11气泡空格误触修复：原Presenter将ui_accept直接送入TryConfirm，导致默认空格同时充当冲刺和世界确认。现移除该提交与事件消费，仅保留战斗菜单的同帧归属标记；Confirm按钮在场景和视图初始化中均禁止键盘焦点，防止Godot Button原生ui_accept绕过来源ActionName。确认只依赖交互动作的新手势或鼠标按钮，不改变全局InputMap、其他菜单的默认确认或冲刺逻辑。

`RunChallengeChecks.ps1 -ChestVisualsOnly`通过111项，进程退出码0。新增真实空格事件覆盖挑战箱、奖励领取、商店购买，逐一断言业务状态、经验与金币不变、气泡仍开且事件未被消费；另检查通用ui_accept不转交业务、按住无关ui_accept进入不阻断交互、交互改键继续生效、原按钮回调与一次性规则保持。修改前同一物理空格用例已复现误开启挑战；前后日志为`.godot/challenge-check/space-before-*.log`和`space-fixed-*.log`。未改挑战、商品或奖励的数值及资源引用。

同轮`RunKeyHintChecks.ps1 -Rendered`通过168项，原生进程退出码0且无运行时ERROR，包含FocusMode=None时真实鼠标点击恰好一次、悬停/按下/禁用以及GPU显示。普通无窗口运行完成116项断言，但遇到项目既有custom_samplers Shader错误，不计为完整通过；采用实际GL后端完成最终按键组件回归，没有修改或屏蔽Shader错误。

## 20. 敌人生成时的属性覆盖（2026-12-09）

EnemySpawnVariant负责配置敌人场景及EnemyPropertyOverride列表，EnemySpawnManager负责实例化和入树前应用；挑战控制器只查询可生成场景，不应用或复制覆盖逻辑。EnemyVariants非空时优先于EnemyScene/EnemyScenes；全部变体无效时不悄悄退回旧列表。GetConfiguredEnemyScenes和实际生成遵循相同优先级，否则只配置变体的波次会被挑战资格检查误判为空。

每项覆盖的TargetPath相对敌人根节点，留空表示根；Property填写实际可写属性名并保持大小写，Value与属性类型一致，0是有效覆盖值。覆盖作用于新实例，随后才AddChild执行_Ready，使生命等初始化缓存读取新值；不回写PackedScene或修改源敌人文件。错误路径或不存在的属性告警跳过，诊断使用相对路径，避免对未入树节点调用GetPath产生额外错误。

BarrageCorridorFixture/EnemySpawnManager_BaseWave1_type1的两个候选分别为 Enemy_C1_waiterA 和 Enemy_Normal_guard3，源场景速度分别为 200 和 250。测试场景分别覆盖根节点 Speed 与 ScoreValue 为 0，并保留 Guard3 的投掷冷却与近战权重覆盖。现有随机选择、SpawnCount=2、同时生成及家具/生成点布局保留；随机模式不保证两种敌人各出现一次。

验证命令：`scripts/tests/RunChallengeChecks.ps1 -SpawnVariantsOnly -Rendered`。15项检查通过，原生进程退出码0，无运行时ERROR。覆盖两个实际敌人在_Ready后和后续帧的Speed=0、随机同时生成的覆盖、源场景保持250、变体池查询优先级、旧单场景入口及生命覆盖先于初始化生效。构建0错误、32条既有警告。

上述为属性覆盖接入时的历史状态。当前BarrageCorridorFixture已明确为弹幕穿越房，直接消费WaveSpawnManager的WavePaths，不使用ChallengeRoomController的BaseWaves，见第21节。

## 21. 弹幕穿越房与终点自动清场（2026-12-10）

`BarrageCorridorFixture`是非常规房间：玩家进入WaveSpawnManager的TriggerArea后，按既有WavePaths生成多名站桩远程敌人；玩家躲避攻击、穿越障碍，到达宝箱前的GoalArea即完成穿越。宝箱保持StartsLocked=false，之后由玩家正常按键开箱领取一次奖励。本房无Challenge或ChallengeChestAccess，词条挑战、控制台与宝箱奖励彼此不混用。

```text
BarrageCorridorFixture
├─ BattleArena                         保留原区域，不再由本房波次创建矩形空气墙
├─ CorridorGates                       本房过道出入口封锁
│  ├─ EntranceGate                     西侧全息挡板
│  └─ ExitGate                         东侧全息挡板
├─ WaveSpawnManager                    出场触发、波次与生成归属
├─ EnemySpawnManager_BaseWave1_type1…12  原有敌人组
├─ RewardChest                         普通已解锁宝箱
│  └─ GoalArea / CollisionShape2D       独立终点区域
└─ RoomCompletion                      RoomCompletionController
```

RoomCompletion通过明确NodePath引用一个波次管理器、终点区域和可选宝箱；不搜索其他房间、不新增房间目录或全局Autoload。GoalArea放在宝箱实例下面，随宝箱摆放移动，独立于InteractArea；检测玩家PhysicsBody2D（mask=4），不以攻击区/抓取区进入判定。下表是脚本默认值；BarrageCorridorFixture作者当前设置CompletionTrigger=ChestOpeningStarted、ClearAttackEffectsOnCompletion=false，GoalArea为500×900且无额外本地偏移。保留这些设置及家具、宝箱、隐藏入口的实际变换。

| RoomCompletion导出参数 | 当前默认值 | 作用 |
|---|---|---|
| IsEnabled | true | 启用本房终点结算 |
| CompletionTrigger | EnterGoalArea | 进入终点区域完成；可选ChestOpeningStarted，改为接受开箱请求时完成 |
| WaveManagerPath | ../WaveSpawnManager | 生成归属与停止入口 |
| GoalAreaPath | ../RewardChest/GoalArea | 终点范围，形状在场景中单独调整 |
| ChestPath | ../RewardChest | 仅开箱触发模式使用 |
| DropLootOnCompletion | false | 自动清场敌人是否按原LootTable掉落 |
| GrantExperienceOnCompletion | false | 自动清场敌人是否按原ScoreValue及GrantsScore给予经验 |
| ClearAttackEffectsOnCompletion | true | 清理本轮敌人遗留的已登记攻击物 |

完成只执行一次：先关闭波次重入、停止各组尚未出场的任务并取消后续波次；然后仅让此WaveSpawnManager记录的存活敌人进入脚本死亡，保留正常死亡动画和统一结算，默认不掉落、不提供经验。脚本死亡绕过伤害免疫与合并窗口，不使用9999伤害或直接QueueFree冒充死亡，不发布一次玩家攻击/反制事件。已经死亡/正在死亡的敌人不再修改收益，玩家主动击杀仍按敌人原有配置结算。保留本房作者既有ScoreValue=0重载，它仍决定主动击杀的经验数值；打开自动经验开关不会覆盖这个0。共享LootTable及源敌人资源不被修改。

WaveSpawnManager拥有本轮SpawnedEnemies及SpawnedEnemyIds，跨波次登记，CompleteEncounter不广播AllWavesCleared或伪造挑战成功。StopSpawning永久关闭指定生成器实例，等待出场、串行间隔中的任务在检查点退出；完成后的StartWaves/ResetTrigger不能重开本房。

EnemyAttackLifetime以来源实例ID登记EnemyAttackTemplate生成的世界特效；茶壶/炸弹投射物、落点提示、落地水洼、延时炸弹及其爆炸/自动销毁衍生特效继承该ID。即使来源敌人已经退场，也可清理其遗留攻击物；不按BattleArena矩形清除其他房间、玩家或同伴的攻击。清理先标记取消再销毁，取消后的EmojiBoom不触发退场补爆炸，自动销毁特效也不再生成衍生伤害。新类型若自行把攻击物生成到世界，应使用Track或Inherit登记归属。

RewardChest新增OpeningStarted(actor)信号：仅在开箱请求通过有效性/权限检查、被接受后发出，早于开箱动画结束及Opened。选择开箱触发模式时RoomCompletion监听此信号，不监听会在失败操作时也可能发出的通用Interacted，也不等待奖励生成后才清场。宝箱仍独立决定开箱动画、奖励抽取和重试，终点控制器不直接发奖。

验证：`RunChallengeChecks.ps1 -RoomCompletionOnly`完成36项、原生退出码0；覆盖默认禁止自动收益、四种收益开关组合、普通击杀收益、免疫敌人死亡、暂停出场与串行间隔取消、后续波次不再生成、重复进入防重、跨来源遗留弹幕清理及炸弹取消不补爆炸。实际BarrageCorridorFixture检查保留原场景配置，从TriggerArea生成24名远程敌人，进入GoalArea后全部进入死亡、其他来源敌人保留，宝箱仍可交互并真实落奖。`-ChestVisualsOnly`完成94项、`-ObjectivesOnly -Rendered`完成307项，原生退出码均为0。完整编译0错误、32条既有警告；此处验证房间实例，没有运行整层随机生成回归。

### 21.1 过道出入口全息封锁（2026-12-11）

BarrageCorridorFixture新增CorridorGates，挂载CorridorGateController；入口/出口使用独立的HologramExitGate.tscn。波次配置验证通过并从本房TriggerArea启动时，WaveStarted关闭这两个门；RoomCompletion.Completed解除。当前作者选择开箱触发，因此仅走到宝箱旁仍封锁，接受开箱请求后自动清场并开门。门不依据敌人数为零自行开放；WaveFailed会提前释放，迟到的波次通知不会再次封锁已完成/失败的控制器。卸载取消订阅并释放本地门，不影响其他房间。

本房WaveSpawnManager.BattleArenaPath已清空，保留原BattleArena节点和配置，但不再由波次创建四边矩形空气墙。CorridorGateController只消费本房事件和明确GatePaths，不接管触发检测、敌人生成、清场、宝箱奖励或楼层生成。它借用F_a1原有BattleExitGate的玩家专用碰撞层（第21层，主角已有相应mask），未接入OverloadRoom或敌人大招触发。BattleExitGate视觉支持CanvasItem组合，旧F类房间的Sprite2D挡板继续正常开关。

| 编辑项 | 位置 |
|---|---|
| 两端位置 | BarrageCorridorFixture/CorridorGates/EntranceGate、ExitGate；当前(-4820,350)、(4800,350) |
| 封锁范围 | 各门CollisionShape2D；当前100×820，接住上下绿植的实际碰撞体，形状按实例独立 |
| 事件来源 | CorridorGates的WaveManagerPath、CompletionPath、GatePaths |
| 全息图标 | HologramExitGate/GateSprite/Hologram，复用WarmingC，Duration=0持续存在，blocked序列自动循环 |
| 线条及透视 | GateSprite的四个Line2D；与Hologram/ObstructionWarning共用本场景perspective材质 |

透视材质复用pseudo_3d_rotate.gdshader，默认xDegrees=0、yDegrees=80、zDegrees=30。上下线条与图标沿同一平面压缩、倾斜；线条原始间距、长度与粗细补偿投影压缩，碰撞形状仍为稳定的竖直通道阻挡，不随美术透视变形。材质按门实例本地化，不修改WarmingC原场景或其他引用者。关闭/开启通过同一视觉父节点显隐、闪烁，不在门关闭时留下图标；现有家具、宝箱、TriggerArea和锚点位置均保留。

验证：原始挡板版本`RunChallengeChecks.ps1 -RoomCompletionOnly -Rendered`通过54项；透视修正后`-CorridorGatesOnly -Rendered`通过26项、进程退出码0且无运行时ERROR。后者直接复用同一过道和实际C03测试，覆盖物理穿越阻挡、两房隔离、WarmingC播放与持续存在、完成/失败释放、迟到事件不重锁、原F类门兼容、主角掩码、两端接住实际绿植碰撞，以及C03触发24名敌人后开箱清场和真实奖励。测试读取当前CompletionTrigger、形状和变换，不恢复旧GoalArea设置。已查看`.godot/challenge-check/corridor-gate-entrance.png`及`corridor-gates-room.png`，上下线条与图标透视一致。透视修正后的整套RoomCompletion图形回归曾因SlowHitAreaEffect/BoomDmgEffect异步错误超时，不计为该版本完整通过；没有修改这些特效逻辑。

## 22. 独立挑战进度HUD（2026-12-10）

战斗中的挑战显示从ChallengeRoomController动态创建的CanvasLayer/Label迁入`scenes/ui/hud/ChallengeHUD.tscn`。该场景作为BattleHUD的一个子场景，与BossHUD一样由统一HUD层管理；每个挑战房不再创建屏幕UI。正式酒店、Stage_test和继承它的Stage_challenge_test使用同一BattleHUD。Stage_test关闭EnableBattleHUD时，不再显示挑战进度。

```text
UIManager/HUDLayer
└─ BattleHUD
   └─ ChallengeHUD
      └─ Content                         VBoxContainer，整体位置/宽度/行距
         ├─ Title                        挑战名称
         ├─ Wave                         当前/总波次
         ├─ Time                         限时倒计时，可选非限时耗时
         ├─ Objectives                   目标行容器
         │  └─ ObjectiveRow…             ChallengeObjectiveRow.tscn实例
         └─ Status                       失败后继续清场的提示
```

职责及数据方向：

- ChallengeRoomController仍逐帧推进ChallengeRun.Tick并按原规则结算，不引用UIManager或ChallengeHUD。它通过challenge_progress_sources组登记，并提供CanDisplayProgressFor(actor)及只读GetProgressSnapshot()。
- ChallengeProgressSnapshot提供挑战名称、状态、实际波次、Elapsed、可选TimeLimit、各目标计数/锁定阈值和失败原因。HUD不解析StatusText，不重算家具保护比例，不调用Start/Fail/Complete或发奖。
- BattleHUD.AttachActor/SetPlayer将同一角色转交给ChallengeHUD.SetViewer；独立使用时组件也可在自身视口寻找玩家。组件约每RefreshInterval（默认0.1秒）筛选与该玩家、视口、实际挑战区域匹配的活动控制器。已有来源离开、失效、死亡或清场时立即收起；计数读取仅对当前来源执行。不是每帧遍历所有房间的家具。
- 未开始时隐藏；靠近宝箱的说明仍使用既有气泡。开始后显示进度；离开区域隐藏，返回仍显示原挑战；正常成功/失败在清场后收起。挑战提前中断但CombatActive仍为true时显示“挑战已失败，清场后解除封锁”，不将失败伪装成可重试。房间卸载释放来源，不残留文本；游戏暂停沿原计时和UI层规则停止刷新。
- 限时目标显示max(0,TimeLimit-Elapsed)，到0只改变显示，仍由原规则在清场时结算。非限时目标默认不显示计时，ShowElapsedForUntimed=true可显示统计耗时；机关挑战不显示波次。多目标使用多行，限伤、反制和家具均显示具体计数，家具不显示百分比。

编辑与预览：

| 调整项 | 编辑入口 |
|---|---|
| 整体位置、宽度、锚点、各行间距 | ChallengeHUD.tscn → Content |
| 默认字体、字号、颜色、描边 | 根节点Theme；默认仓耳字体，正文24、描边3 |
| 名称样式 | Content/Title；默认粗体30 |
| 波次、倒计时、失败提示 | Content/Wave、Time、Status的Theme Overrides |
| 所有目标行的字体、换行与独立样式 | ChallengeObjectiveRow.tscn；继承HUD主题，可在行上覆盖 |
| 刷新频率、非限时耗时开关 | ChallengeHUD根节点RefreshInterval、ShowElapsedForUntimed |
| F6纯显示预览 | scenes/tests/ChallengeHUDPreview.tscn |

组件默认位置为Content的X=32、Y锚点0.18再下移12像素，宽500，放在生命/经验与闪避指示下方。脚本只更新文本及必要显隐，不写回字体、位置、颜色或大小。预览实例设置PreviewMode=true，以固定示例数值读取同一份CSV文案，不查找玩家、不推进挑战；编辑器中的静态示例仅用于布局。BattleHUD正式实例保持false。显示节点全部MouseFilter=Ignore，不阻断攻击或世界交互。
验证记录：`RunChallengeChecks.ps1 -ChallengeHUDOnly`通过25项，`-RealPlayerChestOnly`通过9项，`-ObjectivesOnly`通过307项，均为隔离用户数据的无窗口运行，原生进程退出码0。HUD专项覆盖三个同时目标、计数/锁定件数、限时/非限时/机关、跨房切换、离开与返回、失败继续战斗、清场收起、暂停、卸载及预览；正式玩家专项确认BattleHUD内组件绑定原MainCharacter且普通开箱/技能详情暂停不被阻断。测试适配无窗口物理时序：移动离开交互区后等待实际物理步，不以几次高速渲染帧代替物理刷新。完整编译0错误、32条既有警告，增量编译0错误。没有更改家具、锚点、挑战目标或波次配置。

图形运行完成25项功能断言且进程退出码0，已检查`.godot/challenge-check/challenge-hud.png`的多目标显示；但同一进程的EnemyStageWarmer预热出现3条原生C#句柄未初始化错误，因此不计作完整图形回归通过，也未修改正式预热逻辑。图形日志单独保留在`hud-rendered-stdout.log`/`hud-rendered-stderr.log`；通过的无窗口HUD和正式玩家日志分别为`hud-*.log`、`hud-real-player-*.log`，均位于`.godot/challenge-check/`。未运行整层Stage_test随机生成回归。

## 23. 挑战文案统一维护（2026-12-10）

唯一运行文案源为 [data/challenge_texts.csv](data/challenge_texts.csv)，由 `scripts/systems/challenges/ChallengeTexts.cs` 读取。挑战名称、目标说明、HUD计数/计时、成功与失败状态、失败气泡、旧控制台提示及挑战配置错误共同使用这份表。挑战ID、目标枚举、次数、保留比例、时间、波次和抽取权重仍由原ChallengeDefinition/ChallengeSettings资源维护，文案不能改变判定。

| 列 | 维护方式 |
|---|---|
| Key | 稳定的唯一文案键，正式调用键不能随意改名或删除 |
| Text | 玩家看到的文案；保留占位符名称，可调整措辞、顺序和数值显示精度 |
| Parameters | 必须与Text实际占位符及代码调用契约一致，多个参数用`\|`分隔 |
| Usage | 编辑说明，不参与运行显示 |

常用定位：`name.*`为六类挑战名称；`description.*`为准备气泡的目标说明；`progress.*`与`hud.*`为独立HUD；`status.*`为状态文字；`failure.*`为结算原因；`bubble.failed_title`/`bubble.failed_body`为失败气泡两行；`error.*`为无法启动等原因；`legacy.progress.*`保留旧StatusText的排版；`join.*`为连接符，需保留有意设置的空格/换行。

例如`受伤次数 {current}/{target}`由实际受伤次数与上限填入；`剩余时间 {remaining:0.0} 秒`固定显示一位小数；`{seconds:0}`显示整数。支持普通参数和`0`、`0.0`、`0.##`等最多三位小数的数值格式。换行可以填字面量`\n`或CSV引号内的真实换行；`{{`/`}}`输出字面花括号，因此旧控制台的`{{KEY}}`会交给原按键组件继续处理。包含半角逗号、双引号或真实换行的单元格按标准CSV加双引号，内部双引号写成两个双引号。

维护流程：

1. 在Excel、表格编辑器或文本编辑器中打开CSV，通常只修改Text和Usage。
2. 保留四列表头和Key，保存为UTF-8、逗号分隔CSV。文件已带UTF-8 BOM，方便Excel识别中文。
3. 重新运行游戏或F6运行`scenes/tests/ChallengeHUDPreview.tscn`；运行预览也读取此表。Godot编辑器中静态标签仅用于布局，不是运行文案来源。
4. 运行`powershell -ExecutionPolicy Bypass -File scripts/tests/RunChallengeChecks.ps1 -ChallengeTextsOnly`校验。无需运行资源回写或重新导出参数表。

六个正式挑战资源改用NameTextKey，默认键为`name.<Objective>`。默认目标/进度键按Objective解析；若某个挑战需要独立措辞，可在CSV新增唯一键，再设置资源的DescriptionTextKey或ProgressTextKey，名称使用NameTextKey。名称不带参数；目标说明可用`max_hits`、`seconds`、`extra_waves`、`target`；HUD目标行可用`current`、`target`、`description`。新增行只声明实际使用的参数。DisplayName仅兼容旧资源与临时自定义名称；新增正式配置使用文案键，不复制一份名称到资源。资源复制与难度缩放保留这些键。

运行时首次使用加载并缓存，不在每次HUD刷新时读盘。`ChallengeTexts.TryReload(out error)`可供工具显式校验并重载；仅在整表通过后替换缓存。重复键、缺失必需键、空文案、列数/引号错误、遗漏或拼错占位符均拒绝加载。失败重载保留上一份有效目录；首次加载失败或调用未知键会在输出报错并显示`[key]`便于定位，不在脚本中维护另一份中文兜底。加载/格式错误按键去重报错。

此表是直接源文件，不加入九张从资源生成的参数CSV，也不会被`RunCsv.ps1`覆盖。当前导出预设通过`include_filter="data/challenge_texts.csv"`包含原始CSV，`FileAccess`在编辑运行与PCK虚拟文件系统中使用同一读取方式。`export_presets.cfg`是Git忽略的本机配置；换机器或新建预设时，应在导出的Resources → Filters to export non-resource files/folders中加入`data/challenge_texts.csv`。气泡、HUD和挑战业务仍按既有职责分开，文案目录不创建节点、不处理交互、不结算奖励。

验证：`RunChallengeChecks.ps1 -ChallengeTextsOnly`通过41项，覆盖六类资源、数值占位符、中文/引号/换行、无效表拒绝、失败重载保留有效缓存、临时改表后真实宝箱气泡/HUD/F6预览联动，以及PCK虚拟路径读取。原挑战规则`-ObjectivesOnly`通过307项，宝箱与气泡`-ChestVisualsOnly`通过94项，最终HUD回归`-ChallengeHUDOnly`通过25项，全部进程退出码0；日志保存于`.godot/challenge-check/texts-*.log`。没有执行整套Windows成品导出，PCK检查仅验证源CSV打包后的读取。

## 24. 回弹拉杆房（2026-12-13）

正式 [C_challenge_04](scenes/newlevels/C_challenge_04.tscn) 是图 3 限时过坑房。以下为 [SingleLeverFixture](scenes/tests/SingleLeverFixture.tscn) 的单杆测试布局，只用于验证协作和音效，不进入正式目录。房内可自由通行，无战斗波次、门禁、空气墙或随机战斗词条。通关条件为宝箱发出一次 `Opened`。按 F6 运行[挑战房统一试玩](scenes/tests/ChallengeRoomPreview.tscn)，选择「单杆测试」。

| 节点 | 可调项及作用 |
|---|---|
| ReboundLever | `ReturnSeconds` 默认 5 秒。短按拉下，按住且在范围内则暂停回弹。松手后再次压下可补满。完全回弹才结束本轮，允许重试 |
| ReboundLever / Visual / OutlineEffect | 玩家进入交互区或同伴指令光标选中时，仅描边 `Base`。两者都移开或拉杆退役时取消描边。颜色在 `OutlineEffect` 调整，宽度在 `Base` 材质调整 |
| ReboundLever / WarningSound | `WarnAtSeconds` 在拉杆根节点设置，默认最后 1 秒变红并播放一次提示。子节点可换音频或调音量 |
| LeverLink | 引用拉杆与箱子，随摆放计算路径。可调 `GaugeOffset` 和 `ArrowSpacing`。锁、持续按压、倒计时均读同一拉杆状态 |
| RewardChest / AccessPolicy | 宝箱保持 `StartsLocked = true`，策略的 `Lever` 引用本房拉杆。玩家在范围内交互，或受命的同伴到位时复查许可。只靠近不会打开 |
| RewardChest / CompanionTarget | 从通用宝箱场景继承。关闭宝箱根节点的 `AllowCompanionOpen` 即可禁用代开，玩家开箱与 Yui 压杆仍然可用 |

`OpeningStarted` 表示本次许可已受理。开箱动画可以跨过原截止时间，`Opened` 才表示掉落已生成。生成失败沿用宝箱的已解锁状态和已选奖励，可再次交互。掉落使用原宝箱奖励表。操作和取消规则见 [P2 架构](P2_ARCHITECTURE.md)。

## 25. 通用宝箱代开（2026-12-14）

所有 [RewardChest](scenes/environments/reward_chest.tscn) 实例继承一个同伴目标。实例根节点的 `AllowCompanionOpen` 默认开启。该选项仅允许委托，仍遵守锁定条件。未提供 `CompanionWindow` 的锁定箱不能提前代开。委托开箱需要装备破解。战斗挑战成功后原流程自动开箱，奖励可单独指定搬运。

### Yui 预览与刷新

Yui 单独靠近时显示只读说明，玩家自己的交互优先。装备刷新分支后，短按同伴键指定高亮箱体，Yui 到位后使用 Dialogic 气泡显示原挑战和确认键。取消不消耗次数。确认时重新校验原实例和挑战状态，从本房可用组合中排除当前组合后重新抽取。每箱开战前限一次，不更换奖励池。没有其他组合、使用外部机关或关闭 ChallengeChestAccess.AllowRefresh 时不提供刷新。

刷新后 Yui 留在箱边显示新内容，松开再按交互键才会尝试开战。远程开始仍要求玩家位于本房战斗范围。取消、新任务、目标失效或离房会关闭确认。

穿越房 03 的 `RoomCompletion.DisableCompanionOpenOnWaveStart` 已开启。Yui 先受命代开时，复用原开箱事件结束遭遇。玩家抢先触发第一波时，本房撤销尚未受理的代开，玩家仍可亲自开箱。该选项默认关闭，其他房间可独立决定是否限制。

## 26. 空气墙接触特效（2026-12-14）

`BattleArena.BlockedWarningScene` 接收根节点为 Node2D 的场景，留空时关闭提示。`BattleArenaBoundary` 处理接触点、法线内缩、贴墙保持、离墙淡出与回收。同一角色换墙时复用原特效，首次接触和换面时向特效内实现 `IWallContactEffect` 的节点发送 `SetWallSide(Side)`。墙角同时接触两面时优先保留上一面。

在 [WarmingC](scenes/actors/etc/WarmingC.tscn) 的 `WallContactVisual` 节点编辑四个材质槽。`Target` 指向实际绘制节点。上、下、左、右依次对应 `TopMaterial`、`BottomMaterial`、`LeftMaterial`、`RightMaterial`。展开对应材质的 Shader Parameters 调整透视。空槽恢复目标原始材质。各槽可使用不同 Shader，需要逐实例修改的材质勾选 Local To Scene。独立使用 WarmingC 或在 HologramExitGate 中使用时，未收到墙面通知，保留原有材质。

在同一节点的 `Wall Offsets` 分组中，`TopOffset`、`BottomOffset`、`LeftOffset`、`RightOffset` 分别调整北、南、西、东墙的图像位置，默认均为 `(0, 0)`。每次换墙都以 Target 的原始局部位置为基准。WarmingC 的原始位置为 `(0, -30)`，若设 `LeftOffset = (20, -5)`，则贴左墙时图像位于 `(20, -35)`。清空方向材质仍可使用偏移。局部偏移跟随父级的缩放、镜像和旋转。

`BattleArena.BlockedWarningOffset` 统一平移接触特效根节点，采用世界坐标。`BlockedWarningInset` 沿碰撞法线内缩。四向偏移只移动绘制节点，不影响接触判定。自定义场景应将 Target 指向特效根节点下面的 Node2D 或 Control，让根节点保留给空气墙定位。

使用新特效时可按需挂载 [WallContactVisual](scripts/fx/WallContactVisual.cs) 并指定 Target，或直接使用自带动画的普通场景。动画由特效自己启动，持续型提示交由边界回收。不同房间可通过继承特效场景调整材质，再分别指定 BlockedWarningScene。回归入口为 `scripts/tests/RunChallengeChecks.ps1 -CombatTriggersOnly`。
