# 移动平台承载配置

当前完整架构见 [地面系统架构](GROUND_SYSTEM_ARCHITECTURE.md)。玩家、敌人共用 FallController；物品、武器、地面特效统一使用 GroundObjectController。

## 固定传送带

将 [trans_belt](scenes/environments/trans_belt.tscn) 或 [trans_belt_fwd](scenes/environments/trans_belt_fwd.tscn) 实例放在可行走地板上。根节点原点是有效带面中心。纵向默认向下 `(0, 1)`，横向默认向右 `(1, 0)`。两者共用 [TransBelt.cs](scripts/environments/TransBelt.cs)。

- 在根节点设置 `Direction` 和 `Speed`（单位为本地像素/秒）。方向取反即可倒转。根节点和父级的旋转、缩放同时作用于带面和位移。关闭 `Enabled` 或设速度为 0 可暂停。
- 传送带和机器口共用 [IRunControl](scripts/environments/IRunControl.cs)。将同房间的[回弹拉杆](scenes/environments/rebound_lever.tscn)或[压力踏板](scenes/environments/pressure_plate.tscn)根节点拖入 **Control Source**。留空时传送带沿 `Direction` 自动运行，机器口执行 `Mode`。已接线的控制源失效、类型不符或跨房时，设备停机。
- 拉杆压下和松手倒数期间均激活，持续按住会续时，经过 `ReturnSeconds` 后回弹。踏板受压即激活，松开即复位。把踏板加入 [PressurePlateRoom](scripts/environments/PressurePlateRoom.cs) 的 `Plates`，由房间每个物理帧采样玩家、Yui 和落稳家具的脚点，统一更新 `Lit`。

| Control Mode | 开关未激活 | 开关激活 |
| --- | --- | --- |
| Run While Active（默认） | 停止 | 沿原方向运行 |
| Pause While Active | 沿原方向运行 | 暂停 |
| Reverse While Active | 沿原方向运行 | 以相同速度反向运行 |

反向只改变运动方向，保留 Inspector 配置的 `Direction`。接缝、高光与载物从当前位置同步换向。倒计时内再次拉下只续时。出货和吞货模式独立配置。

同一开关可控制多段传送带。将各段的 `ControlSource` 指向同一开关，分别配置 `ControlMode`。参见 [B 大堂四杆房](scenes/newlevels/B_challenge_04.tscn)。

- 在根节点的 **Belt Lines** 分组调整接缝宽度 `Seam Width`、接缝颜色 `Seam Color`、单侧高光宽度 `Highlight Width` 和高光颜色 `Highlight Color`。宽度按贴图像素计算，设为 0 可独立隐藏，颜色的 Alpha 控制不透明度。编辑器只预览样式，运行时才会滚动。
- `Surface` 指向独立的 Sprite2D。带面上的深色接缝和两侧高光同步滚动。相邻接缝的间距为 `MarkSpacing` 的一半，默认 96 像素。更换贴图时按像素修改材质 `surface_rect` 的左上角和宽高。
- `BeltArea` 指向 Area2D。编辑其 CollisionShape2D 调整脚底生效区。碰撞层和遮罩都为 0，保留 Monitoring。传送带不提供跨坑承托或导航面。
- 根节点 **Passengers** 下的五个开关默认开启。`CarryPlayers`、`CarryEnemies`、`CarryFurniture` 分别控制玩家、地面敌人和落稳的家具。敌人须接入 EnemyFallController 且身体有效。玩家倒地、被同伴抛起、坠落或死亡时停止输送。家具沿用自身承载开关、地面组件和投掷状态。
- **Carry Weapons** 输送地上的普通武器和投掷武器，拾取范围随武器同步移动。掉落动画、散落滑行、投掷飞行和回弹结束后才接入。已拾取、被搬运或等待归还的武器以及其他类型掉落物不参与。
- **Carry Ground Effects** 输送带有 `GroundObjectController` 的地面特效，包括地刺、烟雾及其眩晕区、重力场和屏障。保持 `Grounded` 和 `FollowPlatformEnabled` 开启，按需设置 `GroundAnchor` 和 `GroundOffset`。锚点在带面内时，特效根和判定子节点一起移动。已附着移动平台的特效继续跟随平台。
- 单独排除某个实例可给目标根节点加入 `ExcludedGroup` 指定的组，默认与移动平台共用 `platform_carry_excluded`。角色可逆行，脚底或锚点出界即停止输送。多条带重叠时按物理处理顺序仅生效一次，移动平台优先。家具按 `FurnitureObstacleMask`（默认 7）扫掠，带导航占地的家具或屏障开始或停止输送时请求合并烘焙。

编译后使用项目的 Godot Mono 运行 `--fixed-fps 60 --script res://scripts/tests/TransBeltProbe.gd`。加 `--headless` 可只测行为，有渲染时会在 `user://` 保存两帧带面画面。

## 机器口与开关

[正面机](scenes/environments/trans_belt_machine.tscn) 和 [背向机](scenes/environments/trans_belt_machine_bwd.tscn) 在根节点设置 **Mode**。正面机默认出货，背向机默认吞货。每个口可选 `Dispense`（定时出货）、`Intake`（接触吞货）或 `Idle`（待机，不吞不吐）。需要输送时，让家具脚底落在传送带的 `BeltArea` 内，出货时带面朝外，吞货时朝内。

[侧向机](scenes/environments/trans_belt_machine_fwd.tscn) 在实例根节点展开 **Left Port** 或 **Right Port**，无需开启“可编辑子节点”。左右口各自设置控制源、`Mode`、`InactiveMode`、家具池和吞吐参数。根节点将设置转交给对应的[独立机器口](scenes/environments/trans_belt_machine_port.tscn)，两口独立计时，吞入的物品不转送到另一端。

- 开关激活时执行 `Mode`，有效但未激活时执行 `InactiveMode`。侧向机对应 `LeftInactiveMode`、`RightInactiveMode`。例如只在压下开关时出货，设 `Mode = Dispense` 并保留默认的 `InactiveMode = Idle`。
- 出货口因开关未激活进入默认待机，或关闭 `Enabled` 时，保留出货计时。切换为吞货会清零计时。无控制源时直接把 `Mode` 设为 `Idle` 也会清零。已开始退场的家具继续完成动画。

### B 大堂行李安检

[行李安检房](scenes/newlevels/B_challenge_luggage.tscn) 的两段横带和两台机器的内侧口共用踏板 `Plate`，外侧口待机。横带开启 `CarryFurniture`，设为 `ReverseWhileActive`。踏板松开时向左输送，压下后向右输送。

| 内侧口 | 踏板松开时的 InactiveMode | 踏板压下时的 Mode |
| --- | --- | --- |
| 左机右口 `LeftMachine/RightPort` | Intake | Dispense |
| 右机左口 `RightMachine/LeftPort` | Dispense | Intake |

两个内侧口的家具池都只放[安检灯](resources/items/Furniture_B_SecurityLight.tres)。[LuggageRoom](scripts/environments/LuggageRoom.cs) 根节点的 **Max Lamps** 设置两端共享的在途上限，默认 1。达到上限时只暂停出货，吞货仍有效。换向时在途灯随带折返，被吞入的灯立即熄灭，回收完成后释放一个名额。要拉开灯距，可同时调大左机的 `RightIntervalSeconds` 和右机的 `LeftIntervalSeconds`，出口占位检查仍然生效。[宝箱](scripts/environments/PressurePlateChestAccess.cs) 的机关条件只看踏板是否受压，玩家仍需靠近开箱。

### 机身动画

三种机身共用 [机身材质](shaders/materials/trans_belt_machine.tres)。编辑器可预览运转抖动。运行时，[Sprite2D 脚本](scripts/environments/TransBeltMachineVisual.cs) 按各口实际执行的 `RunningMode` 选择形变。侧向机左右口可同时一吞一吐，切换模式只清除该口上一次的蓄力和回弹。两个口都停机时抖动停止。动画只影响机身贴图，阴影、碰撞和吞吐位置保持不动。

- 在 **Sprite2D → Material → Shader Parameters** 调整振幅 `Vibration Px`、频率 `Vibration Hz`、内收强度 `Pinch` 和形变范围 `Mouth Width`。`Drive`、`Intake Ports`、`Mouth A` 和 `Mouth B` 由脚本写入。
- **Intake** 用 `Bulge Px` 控制嘴角外张幅度。正面机沿指示灯上方的接缝张开，门帘两侧内收。侧向机的上盖、横缝和底边向外翻。
- **Dispense** 用 `Dispense Bulge Px` 控制出货鼓起幅度。正面门帘下沿向下鼓，侧向机沿对应出口向外鼓起。两项幅度均按贴图像素计，当前共用材质均设为 100。
- **背面机** 使用 [机身 Shader](shaders/materials/trans_belt_machine.gdshader) 的独立上盖形变。吞货时顶边两角向外上方挑起，中央略低，两侧在细横缝附近收回。`Intake Shape` 控制家具接触范围，顶边和底缝的位置由贴图决定。出货时在 `Spawn Point` 上方向上鼓起。两种动作都保持下方粗横缝和背板的轮廓。
- 在 **Sprite2D** 调整 `Anticipation Seconds`（蓄力，默认 0.20 秒）和 `Rebound Seconds`（回弹，默认 0.38 秒）。出货前检查出口是否畅通。吞货时用 `Intake Lookahead` 向外预查靠近的家具，默认 120 像素，设为 0 可关闭预查。已在吞货区内的家具会立即触发吞货和回弹，无需等待蓄力。

### 吞货

- **Intake Shape** 指向 `SpawnPoint/IntakeArea/CollisionShape2D`。移动或缩放检测范围时，优先调整位置与形状的 Size。碰撞掩码由父 Area2D 提供，默认只查 WorldItem。保持形状启用，脚本在物理帧直接查询接触，无需开启 Monitoring。
- 仅吞入同房间已落稳、具有实体碰撞的家具。玩家、敌人、武器、空中和搬运中的物件不受影响。家具一接触就停止碰撞、输送、受击和拾取，变黑并向检测范围中心缩小淡出。**Intake Seconds** 默认 0.35 秒。吞货不触发打碎效果或掉落。
- 停机后不再接收新货，已开始的退场动画会完成。重新开启时会检查仍在入口的家具。游戏暂停时动画也暂停。

### 出货和控制

- 在出货机根节点用 **Spawn Point** 指定同房间的 Marker2D，生成物的原点与该标记重合。**Interval Seconds** 按运行秒数计时，独立机器口默认 3 秒，正面机设为 5 秒，首次出货也等待一个间隔。
- **Furniture Pool** 接收 `resources/items/` 下的家具 `.tres`。独立机器口默认包含 B、C、D 系列 11 项小型家具（`ThrowTier = 1`）。侧向机模板默认左出右吞，左口单独配置了 10 项，右口沿用 11 项。按 `ItemDefinition.IsFurniture` 筛选并等概率抽取一个有效条目。只放一项可固定类型。无有效家具或标记时不出货。
- **Clearance Shape** 以标记为中心，按 **Obstacle Mask** 检查环境、敌人、玩家和世界物品，忽略 **Machine Body** 指定的本机碰撞体。被挡住时跳过当次出货，下一个间隔再检查，不累积欠货。更换大型家具时按占地调整检测范围。清空形状即可关闭检查。

使用 `--fixed-fps 60 --script res://scripts/tests/TransBeltMachineProbe.gd` 检查出货、占位、输送和拉杆控制。切换到 `TransBeltIntakeProbe.gd` 可检查父场景保存重载、双口吞吐互换、跨房与非法控制源停机、待机、暂停和卸载。有渲染时会在 `user://` 保存关键帧。

使用 `--fixed-fps 60 --script res://scripts/tests/TransBeltIntakeProbe.gd -- --switch-only` 单测拉杆控制和两口切换。踏板联动、灯在吞入途中换向和房间卸载由 `./scripts/tests/RunPitChallengeChecks.ps1 -LuggageOnly` 覆盖。

## 平台职责

FallMovingPlatform 以场景中摆放的局部位置为起点，以起点加上 `TravelOffset` 为终点。所有承载位移由平台统一分发，按实际目标 PlatformTarget 每物理帧去重。平台既处理脚下站立者，也处理已登记的固定附着特效。

| 参数 | 含义 |
| --- | --- |
| TravelOffset / Speed | 往返终点偏移与速度 |
| Phase | 初始相位，范围 0～1。默认 0，从起点出发。0.25 在去程中点，0.5 从终点返回，0.75 在回程中点，1 等同于 0 |
| ShowPhasePreview | 默认开启。在 2D 编辑器中预览相位、轨道和移动方向，关闭后回到原始摆放位置 |
| SupportPath | 平台的绿色 FallSupportArea |
| CarryPlayers / CarryEnemies / CarryWorldItems | 分类承载开关，默认全部开启 |
| ExcludedGroup | 默认 platform_carry_excluded，明确排除指定对象 |
| FurnitureObstacleMask | 家具身体扫掠阻挡层，默认 7 |

选中平台实例，在 Inspector 调整 `Phase` 或 `TravelOffset`，台面会实时更新。青色实心点表示起点，空心圈表示终点，箭头表示初始移动方向。行程为零时不显示轨迹。预览只改变绘制位置，节点的 `Position`、选框和编辑手柄仍在轨道起点。编辑子节点或导航面时可暂时关闭 `ShowPhasePreview`。

运行时平台首次入树按相位定位，随后承托区、导航面和附属机关一起入树。房间可以在自身的 `_EnterTree` 为各平台设置 `Phase`。例如图 03 编辑器显示实例配置的错峰位置，简单档运行时会统一从相位 0 起步。该参数只决定初始位置和方向，保留原行程。相同实例离树再进入时从离开时的位置和方向继续运行。

player / enemies 的活体需要可处理且实际身体形状有效，使用 MoveAndCollide。不把 AttackArea / HitArea 的形状当作身体，禁用身体的 Boss 不会被平台携带。Dying 尸体使用已启用 FallController 缓存的初始身体资格，允许死亡阶段关闭碰撞后继续随平台平移；已隐藏、已坠落或死亡结算完成者不承载。

world_items 通过 IPlatformPassenger 提供 CanRidePlatform、PlatformGroundPosition、PlatformTarget 和 ApplyPlatformDisplacement。分组本身不足以判断飞行状态。

## 物品和武器

WorldItemEntity 与 RigidBodyWorldItemEntity 不再自动添加 GroundObjectController。现有 64 个物品/武器场景已显式挂载，已有武器动画配置保留。新场景需要自行添加该 Node 组件；无组件时既不参与坠落，也不参与平台携带。家具暂未配置专属替身，可按场景补充。

- PlatformCarryEnabled：默认 true，控制物品自身承载资格。
- PlatformGroundProbePath：可选地面节点，同时作为默认坠落地面位置。
- WorldItemEntity：没有自身滑行速度、未拾取、可见且有效时允许携带。无身体时整体平移，有身体时沿用身体碰撞移动。
- RigidBodyWorldItemEntity：非投掷、回弹、隐藏归还、散落未稳阶段，且内部刚体冻结时允许携带。实际 StaticBody 形状优先作为地面点，其次内部刚体；位移扫掠后同步包装根与内部刚体。
- GroundObjectController 的 FollowPlatformEnabled、Grounded 也会过滤物品承载，且不受组件节点名称影响。
- 物品不会额外登记为固定附着对象，避免与平台按 world_items 携带的路径叠加。
- CanFall 与 CanRidePlatform 独立：滑行物品仍会坠落；关闭平台承载不等于免坠落。

## 地面特效

将 GroundObjectController 作为 Node 子节点挂在需要处理的特效下。原 GroundEffectController / PlatformEffectFollower 场景挂载已迁移。

| 字段 | 含义 |
| --- | --- |
| TargetPath | 组件相对路径，默认 ..，指定实际控制的 Node2D |
| GroundAnchor / GroundOffset | 地面 Marker 与世界偏移；平台跟随、坠落使用同一点 |
| FollowPlatformEnabled | 默认 true |
| AutoBindOnFirstPhysicsFrame | 默认 true；只自动尝试一次固定附着 |
| DestroyOnPlatformLost | 默认 false；开启时平台丢失直接销毁，不播放替身 |
| FallEnabled | 默认 true，沿用重构前工作区当前值；可单独关闭 |
| Grounded | 默认 true，普通特效飞行阶段需关闭 |
| FallEffectScene / FallAnimationName / FallEffectOffset | 可选独立坠落替身、动画名与相对地面点的世界偏移 |

FireWallA/B 保留对应 Marker 引用。GroundAnchor 不改变 TargetPath，只改变地面检测位置。平台位移仍作用于完整 Target，包括视觉和伤害区域。

特效首次绑定后保持附着，不因锚点越过平台边缘反复脱离，也不会被后来路过的平台自动吸走。通过 TryBindToPlatformBelow() 显式重绑，通过 Detach() 解除绑定。平台已是目标祖先且目标继承其变换时，不额外叠加位移。多个组件共享实际目标去重。

Grounded=false 时暂停承载与坠落；落地设置 true 并调用 RefreshGroundDetection()。运行时从休眠状态开启功能或外部传送后同样主动刷新。该方法默认尝试绑定；传 false 只刷新地面检测。TargetPath 运行时更换需重建组件。

## 检测与坠落

GroundContactSensor / FallDetectionGate 通过黄色范围激活精确检测；所有对象统一自动创建仅监听黄色层的脚底探针，远处只同步坐标，身体停用不影响探针。无需手动添加 Area2D，原有 GroundProbePath / GroundAnchor 仍决定检测位置。出生、传送和动态黄区加载会补查。相同帧、相同脚底坐标复用查询结果。

无有效绿色承托且脚底在红区时，组件请求坠落。物品通过 IGroundFallReceiver 拒绝飞行、回弹、等待归还等阶段；普通特效由 Grounded 控制。坠落停用本体处理与碰撞并释放，配置替身时在世界独立播放并按区域 FallDuration 回收。

FallStarted 信号可用于取消外部任务。物品掉坑不触发普通爆炸或归还链；特效已生成到外部世界的攻击不自动清理。平台失效后默认解除附着并重新检查地面，不自动绑定其他平台。

仅支持平台平移。目标若另有绝对位置 Tween、TopLevel 子节点或世界空间粒子，需要协调自身位移方式。

## 验证

### 平台独立导航面

`FallMovingPlatformA/NavigationRegion2D` 加入 `navigation_rebake_excluded` 组，家具生成或销毁触发的 `NavigationRebakeCoordinator` 全场重烘焙会跳过它，普通关卡导航仍正常更新。该组应加在导航区域节点上。

平台的 NavigationPolygon 使用本节点子树作为几何来源（Source Geometry Mode = Root Node Children），不收集全场的深坑导航障碍。平台移动依靠子节点变换同步导航位置，无需反复烘焙。修改平台轮廓时仍可手动烘焙。

2026-11-05 在 Test_begin 复现：旧配置进入场景后导航多边形从 1 个变为 0 个，节点仍存在。修复后验证重复全场烘焙保持 1 个多边形、普通区域仍重烘焙、平台移动后导航位置更新、局部手动烘焙有效。测试实例单独指定行程，未更改关卡的平台行程配置。

2026-11-04：平台承载 51 项、特效跟随 20 项、玩家 Fall 44 项、敌人 Fall 32 项、统一对象接入 45 项断言通过，共 192 项。覆盖全部 11 种已接入敌人和 7 种投掷武器。

部分既有材质在 headless 下有 custom_samplers 诊断，既有 DotBleedEffect 清理存在粒子数量设为 0 的报错；与此次逻辑无关，未修改这些效果。临时自动测试场景、专用脚本与日志在验证后清理，保留手动 PlayerFallTest.tscn。
