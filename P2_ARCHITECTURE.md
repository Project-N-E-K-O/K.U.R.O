# P2（2P 伴随角色）架构文档

> 2026-12-17 更新。新版技能、分支、永久装备槽和验收状态统一见 [Yui 技能系统实施规范](P2_SKILL_SYSTEM.md)。本文第三阶段和第 8 节描述现有接线，包含尚待迁移的旧规则。

## 第一阶段 · 本地指令和任务

当前入口为 [P2.tscn](scenes/actors/characters/P2.tscn)。可直接实例化在有玩家的场景中，给根节点的 `PlayerPath` 指定玩家。未指定或路径失效时，在同一物理世界的 `player` 组里查找。多玩家测试请显式绑定。状态采集、支援和指令共用该玩家。

### 交互与配置

- 默认同伴键为 **G**。长按打开轮盘，鼠标相对位移选择扇区，松开立即执行一次所选指令并记为短按默认，短暂显示选择。「前往」使用按下时锁定的世界落点，选扇区的位移不影响落点。长按明确选择优先于指向的物体。回到中心松开不执行，保持原选择。世界照常运行，靠边时轮盘内移，瞄准和松开后的指针保留打开轮盘时的屏幕位置。暂停、过场、文本输入或切房取消未提交的手势。
- 短按优先处理按下时高亮的同房目标，目标失效时取消该次操作。空地短按执行记住的指令，初始为前往。交互不改写已选指令。
- 瞄准与短按使用同一个目标。指令层只在悬停对象变化时通知 [ICommandHighlight](scripts/core/interactions/ICommandHighlight.cs)。武器与宝箱合并鼠标和玩家靠近的描边，彼此不改写交互权限。机关在 `CompanionInteractable2D.HighlightReceiver` 指定表现节点。轮盘打开时清除鼠标描边，下令后的落点指示器独立保留。
- [指令菜单](scenes/ui/hud/P2CommandMenu.tscn) 的 ActionName 与 CancelAction 使用 InputMap。可调整 LongPressSeconds、WheelRadius、CancelRadiusPixels、PointerGain、SwitchHintSeconds、提示与落点的间距 SwitchHintGap 和轮盘高亮颜色。可选指令均分圆周，技能由 ShowInCommandWheel 控制。
- 默认读取鼠标位置。测试或其他输入设备可给 `P2CommandController.VirtualCursor` 传入视口坐标，清空后恢复鼠标输入。菜单方向、目标选择和世界落点共用该坐标。
- [任务组件](scripts/companions/P2TaskController.cs) 的 `TravelTimeout` 限制单程行走时间，已就位的驻守不计时。拾取和交付距离分别使用 `PickupReach`、`DeliveryReach`。物件随行锚点、搬运速度、落点偏移在 [搬运组件](scripts/companions/P2WeaponCarrier.cs) 设置。眩晕时长在 P2 根节点的 `StunDuration` 设置。

### 移动指令与归队后的行为

| 菜单 | 移动目标 | 到达后 |
|---|---|---|
| 召回 `Recall` | 驻点房间内为该房间的驻点，其他房间为玩家 | 驻点房间内返回接令时绑定的锚点并恢复驻守，其他房间进入 `FollowRangeMax` 后归队 |
| 前往 `HoldPosition` | 下令时的指定位置 | 到达后驻守，允许原地支援 |

召回会松开机关、将拖运中的物品就地放下。非驻点房间归队后恢复自主行动。`MoveTo` 仍可供脚本使用。轮盘只列前往、召回和已装备的主动技能。

无活动任务时 `task` 为 `Idle`，自动追赶不占用任务。`Recall` 为一次性指令，旧 `Follow` 值已停用。判断能否接令仍读取 `available` 和 `stunned`。

### 指令反馈

- [P2 场景](scenes/actors/characters/P2.tscn) 的 `CommandMarker` 在玩家指令受理后标记指定世界位置。新落点替换旧实例，召回、中断或失败立即清除标记。标记与对话组件均可选。
- 行动回应复用 Yui 的 Dialogic 气泡，台词在 [p2_hint.dtl](dialogic/timeline/p2_hint.dtl) 的 `order_*` 标签。机关可通过 `OrderHint` 指定接令台词。新指令等旧气泡结束后接续，不抢占剧情。

#### 自定义落点指示器

1. 在 `CommandMarker` 的 Inspector 中，把独立的 `.tscn` 拖到 `IndicatorScene`。可以直接使用 `AnimatedSprite2D` 为根节点，也可使用 `Node2D` 包含动画、精灵或粒子。根节点原点对齐落点，需要偏移时移动子节点。请在场景内设置动画自动播放。
2. `Duration` 为两种表现共用的总时长，默认 0.95 秒。每次接令重新实例化场景，到期清除。若外部特效提前释放自身，本次播放随之结束。较长的动画需相应调大 `Duration`。
3. `FadeInRatio` 和 `FadeOutRatio` 分别控制淡入和淡出占总时长的比例。默认值为 0 和 0.22。比例之和超过 1 时按两者占比缩短至总时长。外部动画已有透明度曲线时可将两项设为 0。
4. 留空、空资源或根节点类型不合适时，回退到 `Fallback Arrows` 的手绘箭头。`Ink` 统一控制轮廓与填充颜色，默认实心绿色。关闭 `SolidFill` 可切换成透明底绿色排线。箭头大小、内圈半径、笔宽、移动距离和弹跳次数只作用于内置效果。

### 让新场景支持协作

1. **范围**　酒店生成器提供 [RoomScope2D](scripts/scenes/RoomScope2D.cs)。独立单房无需额外节点。同一物理世界有多个独立房间时，每间挂一个 `RoomScope2D`，用本地 `Bounds` 定义范围。已分房时，未归属房间的位置不能下达区域任务。房间按实例区分，同模板不共享占用。
2. **机关**　在允许同伴操作的物件下挂 [CompanionInteractable2D](scripts/companions/CompanionInteractable2D.cs)。设置 `Mode` 为 `Once` 或 `Hold`，在 `Activated` 和 `Released` 信号里连接场景自身的开启与松开逻辑。可指定 `ActionPoint`、`Reach`、`OrderHint` 和 `Enabled`。需额外权限时覆写 `CanUse` 并保留基础校验。目标被禁用、离树或超出范围后停止操作。玩家自己的交互入口保持独立。
3. **物件**　两种世界物件在 `CompanionCarry` 中选择 `WeaponsOnly`、`Allow` 或 `Deny`。自定义物件实现 [ICompanionCarryable](scripts/items/world/ICompanionCarryable.cs)，加入 `world_items` 组，并在 `IsBeingCarried` 期间拒绝重复拾取。玩家点名后搬同一个实例，送到玩家身边后由玩家领取。中断恢复原位及处理模式。
   - **被动吸附**　P2 本体的 `CoinCollector` 是独立的 Area2D，使用第 22 层 `CompanionCoinCollector`，显式引用所属同伴，无实体阻挡。金币的 `AttractionArea` 同时检测玩家和拾取点，按最近的有效目标移动，等距优先玩家，只向玩家入账一次。半径、速度、领取距离、出生延时与遮挡沿用金币配置。压杆、待命、搬运、召回和眩晕期间均生效。与玩家保持同房即可，无需靠近玩家。隐藏、卸载、掉落飞行中或 `AllowCompanionPickup` 关闭时不通过同伴吸附。
   - **主动寻找**　空闲时才会主动走向金币。`AI_Brain.CoinSearchRadius` 约束主动寻找时金币到玩家和同伴的距离，设为 0 可单独关闭主动寻找。
4. **场景扩展**　变动的目标、输入、距离和时长通过引用、资源或导出字段提供。通用组件不匹配关卡名、房间 ID 或世界坐标。缺少组件时不授予交互权限。基础机关不会自动获得代开宝箱、确认消费、领取奖励或选牌权限。

### 任务时序

[指令控制器](scripts/companions/P2CommandController.cs) 通过 `Tasks.TryCommand(kind, point, target)` 请求前往、待命、一次操作、持续操作、搬运或召回。返回成功表示接令，完成以 `TaskChanged(id, kind, stage, message)` 为准。目标、权限和距离在抵达时复查。有效的新指令替换旧任务，失效指令保留原任务。角色物理更新统一写入位移，旧的自动搬运和移动建议无权改写目标。

同伴受击进入眩晕，攻击继续传递。移动类任务暂停后继续，搬运撤销并归还物件。持续机关默认立即松手，只有开启 `ResumeHoldAfterStun` 才会在恢复时重新核验并接续。就位后的驻守允许原地支援。切房、玩家死亡、传送或目标离树会清理区域任务与占用。

## 第二阶段 · 回弹拉杆房、代开与取回

[C_challenge_04](scenes/newlevels/C_challenge_04.tscn) 复用 [回弹拉杆](scenes/environments/rebound_lever.tscn) 和普通宝箱。单房可直接运行 [LeverRoomPreview](scenes/tests/LeverRoomPreview.tscn)。预览中的说明条只存在于测试场景，按键读取当前绑定。

- **压杆**　玩家使用世界交互键。Yui 短按同伴键接受持续操作指令。可用 `AimRadius` 放宽鼠标指向范围，角色仍须到 `ActionPoint` 的 `Reach` 内才会开始操作。眩晕、召回和离房释放机关，开箱受理后正常完成压杆任务。
- **授权**　[reward_chest.tscn](scenes/environments/reward_chest.tscn) 自带一个 [CompanionChestTarget](scripts/companions/CompanionChestTarget.cs)，实例根节点用 `AllowCompanionOpen` 控制是否可委托。装备破解后，指向高亮宝箱短按同伴键发出 `OpenChest`。已解锁箱可以直接执行，锁定箱需策略显式返回 `CompanionWindow`。本房的 [TimedChestAccess](scripts/environments/TimedChestAccess.cs) 读取对应拉杆的这一轮或下一轮编号。任务始终绑定原房间、原目标与该编号。就位后等待期间不计赶路超时。
- **掉落**　开箱任务只登记本次 `DropSpawned` 中可搬运的物件。金币沿用本体吸附，超出范围的金币留在原地。`CompanionTarget.AfterOpenOffset` 指定相对交互点的本地停留偏移，`AfterOpenWaitSeconds` 指定等候掉落的时长，设为 0 可取消等候。可搬运奖励落地后即可去取，保留快照、节点与投影，`RewardDragSeconds` 调整拖尾。送达后由玩家在原有气泡领取或选牌。
- **中断**　开箱前中断会撤销委托。已受理的开箱继续结算。召回、眩晕、新指令覆盖或离房中断拖运时，原物就地留下，可再次指向该奖励并短按交互。已领金币不回滚。代开开关只决定开箱权限，不影响玩家亲自开箱或单独委托搬运已落地的奖励。

### 通用宝箱接入（2026-12-14）

通用宝箱继承 CompanionChestTarget。仅接受明确指向同房实例的指令，不自动补选屏幕外目标。压杆、被动吸附金币和搬运指定地面物品不要求装备破解。

| 类型 | 开箱与取回 |
|---|---|
| 普通箱（如 Test_begin） | `StartsLocked = false` 或调用 `Unlock()` 后可委托。关闭 `AllowCompanionOpen` 立即阻止尚未受理的代开 |
| 战斗挑战（01、02） | 锁定时不提供代开。成功后仍由挑战逻辑自动开箱。指向掉落短按同伴键可单独取回 |
| 穿越房（03） | 左右入口可提前委托。玩家先触发波次时，`RoomCompletion.DisableCompanionOpenOnWaveStart` 关闭本箱的本次代开资格。Yui 先开箱则原有 `OpeningStarted` 让遭遇结束 |
| 回弹拉杆（04） | `TimedChestAccess` 是限时许可的唯一来源，等待只对一轮有效 |
| 自定义锁 | 普通锁先由外部系统解锁。需提前委托时，策略覆写 `CompanionWindow` 和 `CanUnlock`。前者定义指令所属轮次，后者在到位时判断能否执行。没有提供轮次的锁定箱默认拒绝 |

标准奖励表和物品掉落表共用 `DropSpawned`。通过物品工厂生成的实体在初始化后报告，仍需满足 `ICompanionCarryable` 的搬运条件。禁止搬运的物品留在原地。周围其他来源的掉落不进入本箱的取回清单。

### 验证与后续

- 运行 `scripts/tests/RunP2Checks.ps1`，加 `-Rendered` 可验证真实渲染，截图输出到 `.godot/p2-check/order-menu.png` 和 `order-chest.png`。测试使用隔离存档和实际 P2、玩家、金币及两类世界物件。
- [拉杆房回归](scripts/tests/P2LeverRoomProbe.cs) 随同一脚本运行。渲染模式另存 `preview-lever.png` 与 `lever.png`。技能预设、局外成长与 N.E.K.O. 接管按[路线图](P2_AND_GAMEPLAY_ROADMAP.md)推进。
- [通用代开回归](scripts/tests/P2ChestProbe.cs) 检查 Test_begin 多箱指定、途中取消授权、物品工厂掉落、两个战斗房的权限和穿越房左右入口。检查闯关后禁用代开可运行 `scripts/tests/RunChallengeChecks.ps1 -RoomCompletionOnly`。

## 第三阶段 · 模块化支援技能

> 现有目录的 Guard 仍在运行，Taunt 已替换为新版诱饵，投掷支援尚未实施。具体差异见 [实施清单](P2_SKILL_SYSTEM.md#1-实施清单)。

在 [P2.tscn](scenes/actors/characters/P2.tscn) 选中 `AI_Executor`。将 [技能资源](resources/companions/skills/) 中需要的技能拖入 `EquippedSkills`，数组下标对应槽位，固定三个槽，默认全空。可在场景实例上配置，修改共享资源会影响后续装配。执行器装配时复制技能与所选处理器，倍率只作用于副本。

- `Progression → Skills` 是可供装配的目录，旧装配面板通过 `SupportSkills` 只读访问，仅加入目录不会授予技能。独立场景从初始装配读入槽位，拒绝重复 ID。仅在允许换装的场景开启 `AllowLoadoutChanges` 后可调用 `EquipSlot(index, skillId)`，传空字符串卸载。正式出击由存档预设接管并锁定装配，见第 8 节。
- 长按选择并在松开时施放，短按空地再次施放。方向类技能使用本次按下时的世界落点。治疗、护盾、诱饵与破解默认不出现在轮盘。
- 每个技能分别设置冷却、施放距离、移动任务中能否施放、外部决策权限与施放表现。距离为 0 只放宽距离，仍校验同房。冷却随物理时间推进，手动和自动共用，失败不消耗，卸下重装不刷新。超距时保留原任务。

| 资源 | Handler 参数与边界 |
| --- | --- |
| Heal | 严格低于 1/4 自动恢复 30 点。复活和持续治疗圈由独立分支处理器替代基础治疗，参见[生命恢复实施细节](P2_SKILL_SYSTEM.md#生命恢复实施细节) |
| Shield | 自动触发。IdleSeconds 控制未受击时限，ImmunitySeconds 控制受击后的免疫窗口。AutoDangerRadius 为 0 时关闭自动施放。共用玩家次数盾，卸下仅移除自己仍持有的效果。分支配置见[电击与反震](P2_SKILL_SYSTEM.md#护盾实施细节) |
| Guard | 前方临时 Area2D 按 Size、ForwardOffset、ArcDegrees、Layer 和 Duration 拦截通过 DamageDispatcher 判定、命中后结束的正面来袭。范围伤害、穿透及直接扣血不提供全局免疫。新指令、眩晕、换房会撤销 |
| 诱饵（Taunt） | TriggerRadius、Radius、SampleSpacing、Duration 与各分支结束效果决定自主选点、吸引范围、持续与结束表现，接近沿用治疗流程。敌人自行开启 AllowDistraction，普通保安 1～3 已开启。追踪与选招读取 CombatTarget，伤害结算和计分仍使用实际玩家；投影期间 HitArea 充当被攻击目标。自定义瞄准逻辑需读 AimPosition |
| Intrusion（破解） | 基础形态允许代开。刷新分支通过 OverrideHandler 启用 AllowChallengeRefresh。仅显示在目标交互中 |
| Flight（飞行支援） | 手动时先接近玩家，再由玩家控制移动。持续 5 秒，冷却 10 秒。坠落救援分支共用冷却。飞行只忽略 `flight_passable` 声明的身体碰撞，攻击判定仍有效。FlightVisuals 指定玩家视觉挂点，AirEffect 可留空 |

可选的 `CastEffect` 接受 Node2D 场景，`EffectOnPlayer` 选择挂点，`EffectSeconds` 限制存在时间。持续型技能的 `ActiveEffect` 随实际效果结束回收。表现可以自行提前结束或留空。技能逻辑不查找特效子节点，不读写着色器参数，碰撞尺寸由技能单独配置。自定义技能继承 `P2SupportSkillHandler`，运行状态交给各自的执行器管理。

### 飞行姿势与高度

- 接住玩家后，再次短按同伴键从当前高度平稳下降，优先于指向目标和已选指令，重复短按不会延长下降。到时和短按均沿用正常落地曲线。
- 飞行或平稳下降时玩家受伤，玩家与 Yui 立即进入各自的 `Hit`。玩家从当前高度加速下坠，满高度用时由 `DropDuration` 控制，触地且击退结束后才能回正。Yui 在脱手处播放 `Hit` 节点的 `FlightCarryHitAnimation`（`flight_carry_hit`），玩家触地时立即恢复地面碰撞，Yui 继续做惯性运动。玩家已触地且脱手动画播放完毕后，Yui 才开始按 `SeparationDuration` 从惯性运动终点平滑回位。Yui 不额外结算伤害或眩晕。两种退出都复用落点检查、碰撞恢复和分离流程，冷却不变。
- 飞行技能资源的 `Release Inertia` 组控制额外位移。脱手后停顿 `ReleaseDelay`（0.05 秒），在 `ReleaseRiseDuration`（0.24 秒）内上弹 `ReleaseLift`（默认 120，单位同 `Lift`），随后用 `ReleaseSettleDuration`（0.35 秒）回落到峰值的 `ReleaseSettleRatio`（65%）。可用 `ReleaseLiftCurve` 覆盖整个上弹和回落过程，横轴为归一化时间，纵轴为高度比例。设 `ReleaseLift` 为 0 可仅保留 Spine 的垂直动作。
- 脱手时采样玩家实际水平速度，按 `ReleaseVelocityRetention`（45%）继承并按 `ReleaseDrag`（每秒 5）指数衰减。主精灵与描边同步偏移，阴影只跟随水平漂移并随高度缩放。Yui 碰撞根节点在回位前保持原位。
- Yui 的 `Hit` 状态在进入时选定动画，按 Spine 当前轨道的实际播放进度退出。无法读取进度时，普通受击使用 `HitDuration`（0.43 秒），脱手使用 `FlightCarryHitDuration`（0.73 秒）。
- 手动发动时 Yui 先接近玩家头顶，坠落救援直接接住玩家。接住时 MainCharacter 进入独立的 `Flight` 状态，循环播放角色的 `IdleHoldingAnimationName`（默认 `idle_holding_item`）。移动、转向沿用地面碰撞，空手也能维持姿势。攻击、冲刺、投掷、拾取和受击动作不会切换姿势。伤害和死亡结算仍有效。
- 两个角色各自通过 `FlightVisuals` 指定 SpineSprite、OutlineLayer，通过 `FlightShadow` 指定地面阴影。升降只影响绘制位置与阴影缩放，根节点负责地面运动。技能资源的 `Lift` 是玩家本地高度（默认 300），Yui 同步相同的世界位移，`CarryOffset` 以世界单位设置头顶相对位置，当前为 `(0, -395)`。基础形态使用 [Flight.tres](resources/companions/skills/Flight.tres) 的 Handler，坠落救援使用 [Flight_Rescue.tres](resources/companions/skills/branches/Flight_Rescue.tres) 的 OverrideHandler，两者可独立调节。
- `Duration` 包括 `TakeoffDuration` 和 `LandingDuration`，可分别指定 `TakeoffCurve` 和 `LandingCurve`，空曲线使用平滑插值。`ShadowMinScale` 是最高点阴影相对原始缩放的比例。正常落地后玩家恢复操作，Yui 在 `SeparationDuration` 内回到跟随位置。中断时立即还原。

### 飞行通行与落地

- 静态半墙将实际阻挡玩家的 `PhysicsBody2D` 加入全局分组 `flight_passable`。同一场景有多段碰撞时只勾选可穿过的身体。保留原有导航分组及碰撞层。普通墙、闸门和空气墙无需加入。
- `SampleEnemy`、`WorldItemEntity` 和 `RigidBodyWorldItemEntity` 通过 Inspector 的 `AllowFlyOver` 自动注册，默认开启。现有四个标注 `IsBoss` 的场景已手动关闭。新场景可按实例更改。刚体物品使用自身提供的 `PlatformCollisionBody`。不要再手动给这些物品的子节点重复标组。
- 起飞时读取同一物理世界的成员，飞行中增量处理新实例、权限切换和卸载。结束或中断时只还原本次新增的碰撞例外。
- 玩家落在可破坏家具上时破坏家具。落在半墙、敌人或不可破坏家具上时，先检查最近的合法位置，再向周围搜索并扫掠路径，不能越过关闭的门。技能资源的 `LandingStep`、`LandingRings`、`LandingDirections` 控制搜索间距、圈数和每圈方向数。悬空时由原坠落系统接管。

## 历史参考 · 重构前的运行逻辑

以下内容用于查阅旧动画、对白和调用关系。接入时以上面的各阶段说明为准。

> 下文与[早期路线图](P2_AND_GAMEPLAY_ROADMAP.md)保留旧设计背景。代开权限、刷新和轮盘行为请以上文为准。

## 1. 概述

P2 是一个 AI 伴随角色（Spine 骨骼 `Enemy_A1_yui`），独立场景挂载在 Stage 场景的 World 下（与玩家 MainCharacter 是兄弟节点）。核心能力：

- **移动**：自由游走（环形区域）+ 跟随模式（双模式切换）+ 射线碰撞（自由游走时）
- **动画**：状态机驱动 5 个 Spine 动画（walk/move/action/hit/stun）
- **决策**：LLM（本地 Ollama）优先 + 规则脚本兜底
- **动作**：治疗（技能路径）、护盾、气泡提示、武器拾取拖拽、移动
- **受击**：可被敌人攻击（碰撞体 + HitArea + TakeDamage）

## 2. 场景结构（scenes/actors/characters/P2.tscn）

```
CharacterBody2D (P2CompanionController)           ← 总控制器（移动/朝向/动画/受击/气泡）
├── Anchor_Hint (Marker2D)                       ← 气泡锚点（Dialogic 气泡显示位置）
├── Anchor_ItemDrop (Marker2D)                   ← 武器放置锚点（拖拽武器生成位置）
├── Shadow (Sprite2D)                            ← 地面阴影
├── OutlineLayer (Node2D)                        ← 描边层（4 个 OutlineSpineSprite 同骨骼）
│   └── OutlineSpineSprite_Left/Right/Up/Down
├── SpineSprite (SpineController.gd)             ← 主精灵（Spine 播放接口）
│   └── SpineBoneNode (bone5)                    ← 武器挂载骨骼
├── HintBubble (P2HintBubble.tscn)               ← 世界空间气泡（预留，实际气泡走 Dialogic）
├── AI_Brain (P2SupportBrain)                    ← 决策层（规则评估 + LLM 请求）
├── AI_Executor (P2SupportExecutor)              ← 执行层（意图白名单 → 动作）
├── AI_DecisionBridge (P2SupportDecisionBridge)  ← LLM 意图 → 本地意图映射 + 校验
├── AI_WeaponCarrier (P2WeaponCarrier)           ← 武器搬运（拾取/骨骼挂载/拖回/放置）
├── GameStateProvider (GameStateProvider.cs)     ← 玩家/敌人/背包状态快照（LLM 事实层，原挂玩家，已迁移）
├── OllamaClient (OllamaGenerateClient.cs)       ← LLM 通信层（Ollama /api/generate，原挂玩家，已迁移）
├── AiDecisionBridge (AiDecisionBridge.cs)       ← LLM 请求编排（状态采集 + prompt 组装 + 响应解析，原挂玩家，已迁移）
├── GameStateDebugPanel (CanvasLayer)            ← GameState 快照调试面板（原挂玩家，已迁移）
├── AiOutputDebugPanel (CanvasLayer)             ← LLM 输出调试面板（原挂玩家，已迁移）
├── HitArea (Area2D)                             ← 受击判定区
│   └── CollisionShape2D (RectangleShape2D)
├── StateMachine (StateMachine.cs)               ← 行为状态机（动画驱动）
│   ├── Idle (P2IdleState)    → walk 循环
│   ├── Walk (P2WalkState)    → walk/move（跟随模式播 move）
│   ├── Action (P2ActionState) → action（决策动作播放）
│   ├── Hit (P2HitState)      → hit（受击硬直）
│   └── Stun (P2StunState)    → stun（预留）
├── DebugPanel (P2DebugPanel.tscn)               ← 调试面板（隐藏）
└── LoadoutPanel (P2LoadoutPanel.tscn)           ← 技能/装备面板（隐藏）
```

## 3. 各节点职责详解

### 3.1 P2CompanionController（根节点脚本）

**移动系统**（`_PhysicsProcess`，位移唯一驱动者，状态机不参与位置计算）：
- **双模式**：自由模式（`FreeRoam`，环形区域游走）与跟随模式（`Follow`，超 `MoveRangeMax` 后接近玩家）
- **持续跟随**：根据玩家锚点、朝向、`FollowOffset` 和浮动计算移动目标。用 `FollowRangeMin` 和 `FollowRangeMax` 限制目标偏移长度，实际位置通过 `TargetSmoothing`、`FollowSmoothing` 和速度上限平滑追踪。进入距离带后继续更新目标。
- **移动目标四层优先级**：显式决策目标 → 环形范围约束 → 常态游走（定时随机点）→ 跟随点
- **速度区分**：`FreeRoamSpeed`（游走）< `FollowSpeed`（跟随，保证追上玩家）
- **跟随超时**：`FollowMaxDuration` 后强制退出跟随
- **边界碰撞**：自由游走时向移动方向发射线（`ApplyRayCollision`），命中墙体贴墙停住；拾取/跟随/action 期间不检测（可穿墙执行任务）

**朝向**：统一跟随移动 X 轴（Scale.X 翻转主精灵 + 描边层），不跟随玩家朝向

**受击**：`TakeDamage`（DamageDispatcher 通过 `HasMethod` 命中）→ 扣 `ReportedCurrentHp` + 免疫窗口 + 切 Hit 状态

**气泡**：`PushHint`（预定义 dtl 文本）/ `PushHintDirect`（动态文本），队列 + 过场抑制 + 隐藏取消

### 3.2 AI_Brain（决策层）

- 每 `EvaluateIntervalSeconds(0.5s)` 评估一次
- 开启模型决策时按请求间隔预取建议，经映射与校验后处理。脚本默认间隔为 1 秒，[P2 场景](scenes/actors/characters/P2.tscn) 中设为 10 秒。
- 治疗和护盾由执行器按各自处理器的条件检查。AI_Brain 负责外部决策与空闲提示，不能直接触发治疗。提示冷却和技能冷却分开计算。

### 3.3 AI_Executor（执行层）

意图白名单（`TryExecute`）：

| 意图 | 动作 |
|---|---|
| `trigger_support_skill` | 只接受授权给决策桥的已装备技能。自动专用形态拒绝直接请求 |
| `show_hint` / `show_hint_raw` | Dialogic 气泡 |
| `move_to` | 移动决策（`away_enemy` / `offset:x:y`） |
| `fetch_weapon` | 武器拾取（交给 AI_WeaponCarrier） |
| `hold` | 无动作 |

- 治疗/护盾执行成功 → `TriggerAction()`（两阶段：切跟随接近玩家 → 距离 ≤ `FollowRangeMin` → 播 action 动画）
- 治疗统一走技能路径（玩家背包食物路径已废弃）；技能 CD（导出）

**护盾视觉挂载（2026-09 修订）**：`SpawnActionEffect` 经 `Kuros.Fx.VisualAnchorAttach.Attach` 挂载——
特效根挂 `VisualEffectPosition` 容器且**坐标留原点**（y_sort 容器中节点 Y 即排序键，根摆锚点会被排到角色后被遮挡），
锚点偏移（`GetVisualAnchorWorld`）由内部子节点 Position 承载。**禁止**用 `AddChild` 重挂承载偏移（重挂保留全局变换会反向抵消）。
详见 `EFFECT_STANDARD.md` 第十节。护盾场景由根节点 `ActionEffectScenes` 数组配置（`[0]` 护盾、`[1]` 治疗、`[2]` 装备加成，P2.tscn 配置），换视觉=换数组引用。

### 3.4 AI_DecisionBridge（LLM 映射）

| LLM 意图 | 本地意图 |
|---|---|
| `retreat` / `reposition` | `move_to`（远离敌人） |
| `loot` | `fetch_weapon` |
| `use_skill` | `trigger_support_skill` |
| `heal` / `use_item` / `use_support_item` | `trigger_support_skill`（旧协议映射，治疗处理器拒绝直接施放） |
| `attack` / `switch_weapon` | `hold` |

映射后过本地校验（无敌人禁技能）。

### 3.5 AI_WeaponCarrier（武器搬运）

状态机：`Idle → GoingToWeapon → Returning → 放置 → Idle`
- 前往武器（`SetMoveTarget`）→ 拾取（读实体 ItemDefinition，实体 QueueFree）→ 骨骼挂载（HoldScenePath 实例 / Icon 回退，挂 SpineBoneNode）→ 拖回（每帧追踪玩家）→ 放置（`Anchor_ItemDrop` 位置生成世界武器实体）→ 发 `WeaponPlaced` 信号
- 拾取期间 `IgnoreMoveRange = true`（忽略范围约束 + 空气墙，可穿墙执行）
- 检测：`world_items` 组，两类实体（WorldItemEntity / RigidBodyWorldItemEntity）都支持；`IsThrowWeapon` 或 `Category=="Weapon"`；范围 `[CarryRangeMin, min(CarryRangeMax, MoveRangeMax)]`；取最远

### 3.6 StateMachine（状态机）

- 复用项目通用 StateMachine（`Initialize(Node)` 签名，P2 状态用 `Owner` 访问控制器）
- 状态只做**行为/动画层**，不计算位移；`UpdateMotionState` 只在 Walk/Idle 间切换，不打断 Action/Hit/Stun

## 4. 数据流总览

```
LLM（每 1s Ollama）→ AI_DecisionBridge 映射+校验 ─┐
规则（每 0.5s，AI_Brain）─────────────────────────┤
												▼
									AI_Executor.TryExecute（白名单）
												│
					┌───────────────┬───────────┴──────────────┐
					▼               ▼                          ▼
			  触发 action     PushHint 气泡              SetMoveTarget / 拾取
			（两阶段接近玩家）  （Dialogic）            （Controller 移动 → 状态机动画）
```

## 5. 命名规范

- `Anchor_*`：Marker2D 锚点（Anchor_Hint / Anchor_ItemDrop）
- `AI_*`：决策/执行组件（AI_Brain / AI_Executor / AI_DecisionBridge / AI_WeaponCarrier）
- 视觉（Shadow/OutlineLayer/SpineSprite/SpineBoneNode）、StateMachine 状态、UI（DebugPanel/LoadoutPanel）保持原名
- 脚本内相对 NodePath 约定：组件在 P2 子节点下引用兄弟用 `../名字`；引用 P2 根用 `..`；引用玩家用 `../MainCharacter`（Stage 中兄弟）

## 6. 未来扩展指南

### 6.1 添加新台词（对话）

**方式 A：预定义文本（推荐）**
1. 在 `dialogic/timeline/p2_hint.dtl` 添加 label（如 `"encourage"`）
2. 代码调用 `P2.PushHint("encourage")`（Brain 规则 / Executor 动作中）
3. 受 `GlobalHintCooldownSeconds` + 队列上限（`MaxHintQueueSize`）约束

**方式 B：动态文本**
1. `P2.PushHintDirect("任意中文文本")`——通过 Dialogic 变量 `p2_hint_text` 注入
2. 无需改 dtl，适合 LLM 个性台词

**兼容要点**：气泡锚点已配置（`Anchor_Hint`），新台词零场景改动。

### 6.2 添加新动作（行为）

> **数值归属约束（2026-09）**：技能独特数值（护盾量/时长、治疗量、伤害量…）属于**技能定义/携带配置**，
> 不要写进 Executor 逻辑或跨技能共享导出。Executor 只做"读配置 → 执行行为"；
> 同一技能需要多套数值时，应通过配置覆盖而非新建 Handler。
> 当前护盾次数和格挡后免伤时间由 `P2SupportExecutor` 提供。旧 `P2ShieldSkillHandler` 仍传入 `ShieldAmount` 和 `ShieldDurationSeconds`，实际次数盾未使用这两个参数。后续携带设计见第 7 节。

**标准五步**（现有 fetch_weapon / move_to 即此模式）：
1. **`SupportDecision.cs`**：新增工厂方法（如 `SupportDecision.Defend(...)`）——设置 `Intent` 字符串
2. **`AI_Executor.cs`**：白名单加 `case "defend"` → 执行方法（或转发给专用组件）
3. **可选：新组件**——动作复杂时新建 `AI_XxxCarrier` 类（挂 `AI_` 前缀节点），Executor 转发调用
4. **`AI_Brain.cs`**：加规则分支（带条件 + 导出冷却）
5. **`AI_DecisionBridge.cs`**：如需 LLM 触发，加意图映射

**兼容要点**：
- 新组件相对路径引用：兄弟用 `../AI_Xxx`；Controller 用 `..`；玩家用 `../MainCharacter`
- 需要播动作动画 → `P2.TriggerAction()`（两阶段接近玩家）
- 需要移动 → `P2.SetMoveTarget(...)`；需要穿墙执行 → 配合 `IgnoreMoveRange`（在 Carrier 流程中管理）

### 6.3 添加新状态/动画

1. Spine 骨骼加动画 → `P2State` 子类（挂 StateMachine 子节点，命名如 `Defend`）
2. `UpdateMotionState` 目前只认 Walk/Idle——新状态若需移动动画，在对应状态内处理（如 P2WalkState 按模式切 walk/move 的先例）
3. 新状态不会被 `UpdateMotionState` 打断（Action/Hit/Stun 同理）

### 6.4 兼容性注意事项

| 项 | 注意 |
|---|---|
| **相对路径** | 节点重命名需同步所有脚本默认 NodePath 与场景配置（5 处脚本 + 场景） |
| **速度参数** | 自由游走 `FreeRoamSpeed` < 跟随 `FollowSpeed`（保证追上玩家） |
| **CD** | 新规则冷却用导出参数（如 `XxxCooldownSeconds`），不写死 |
| **决策优先级** | 新规则插入 Evaluate 顺序时注意 return 短路（生存 > 防御 > 资源 > 提示） |
| **边界/范围** | 新动作需要穿墙时管理 `IgnoreMoveRange`；自由游走才被空气墙拦 |
| **实体类型** | 涉及世界物品时同时支持 WorldItemEntity 与 RigidBodyWorldItemEntity（无继承，需分别处理） |

## 7. 已知预留/未接

- **Stun 状态**：就位无触发源（未来接眩晕/受控效果）
- **P2HintBubble**：独立场景存在但无调用方（气泡走 Dialogic）
- **P2 自愈**：P2 受击扣 HP 但无治疗自身的手段（治疗目标是玩家）

## 8. 住宅管理与出击

> 选档时按 [新版养成、存档与装备槽](P2_SKILL_SYSTEM.md#2-养成存档与装备槽) 迁移。旧档只重置 Yui 技能、分支和装配，保留星星余额与出击资格。

- [住宅装配控制器](scripts/companions/P2LoadoutController.cs) 挂在 Stage_home 的 CompanionLoadoutController。Executor 引用该实例的 AI_Executor，HomeInteraction 引用对应的 CompanionManagement。默认从 HomeInteraction.Rules 取养成规则，独立场景也可指定 Progression。进入场景、选档和管理面板保存关闭后通过 ApplyRunLoadout 装配，不调用 BeginRun，也不加载酒店会话。切档重置独立场景的冷却和复活次数，同档调整方案保留两者。
- 驻点房间内，AllowCommandsWhileStationed 与 AllowSkillsWhileStationed 分别控制接令与施放。任务、飞行、治疗圈接近及生效期间让出驻点移动，返岗后才恢复管理提醒。ReturnAfterTask 默认开启，普通任务结束后等待 ReturnDelay（默认 2 秒）再返回。前往到点后持续待命，直到指令被替换。主动召回跳过等待，即使关闭自动返岗也会生效。任务绑定实际房间与 Marker2D，换房或锚点卸载时取消。
- [住宅交互场景](scenes/ui/P2HomeInteraction.tscn) 挂在住宅的同伴实例上。只有玩家靠近本房间驻点且 Yui 已到岗、没有执行任务或飞行时，才参与交互焦点选择并允许打开技能管理。离站时仍可通过同伴轮盘执行指令。管理期间暂停，关闭或离树时归还本次暂停。酒店只使用已选方案。
- [养成规则](resources/companions/Progression.tres) 由 P2 的 `AI_Executor.Progression`、住宅的 `Rules`、酒店的 `StageSession.Progression` 和调试面板的 `DefaultRules` 共用。调试面板优先使用当前会话或住宅的规则。新增技能时将技能资源加入 `Skills` 一次即可。在各技能资源上设置 `UnlockPrice` 和 `Branches`，分支自行配置价格与处理器。技能按 `SkillId` 保存，分支按技能内唯一的 `Id` 保存，改显示名不影响旧档。方案与槽位按顺序保存，新增方案建议追加。
- 每个技能首版提供一阶强化。分支支持冷却、施放距离、强度倍率。处理器用 `ScalePower` 决定强度的意义。出发时复制技能和处理器，在副本上应用倍率，保留原有特效引用。空槽或失效技能不会自动装入别的技能。
- 正式出击中，玩家每击败一个启用 `GrantsCompanionStar` 且计分的精英，记录 1 颗星星。出击结束时入账。`PermanentSlotThresholds` 配置玩家永久装备槽奖励阈值，默认 1、3、5，只累计不同基础技能。玩家库存通过 SaveManager 读取奖励，出门 3～6 格，局内最多另加两格。扩容先于永久槽插入，手持、预输入和投掷归还索引随槽移动。详见[玩家装备栏](P2_SKILL_SYSTEM.md#玩家装备栏)。
- 住宅房间在自身作用域内放置属于 `StationGroup` 的 Marker2D。Yui 到点等候，离房恢复原行为。空槽有可装技能、可买技能或可付费强化时显示 Dialogic「...」。提醒期间停止该同伴的其他提示，清空队列，丢弃新台词，保留正式剧情。选择「本次不再提醒」仅影响这次停留。
- 后续 N.E.K.O. 可从 GameState 的 `home_reminder` 读取 stars、empty_slots、unassigned、affordable_skills、affordable_upgrades。仅当 should_remind 为真时按 reminder_id 提醒一次。玩家明确拒绝才调用对应 GameStateProvider 的 `DeclineHomeReminder(reminder_id)`，过期或重复请求无效。此接口不执行购买和装配。
- 新存档有三个空槽。首次正式结算后开放购买，已有出击记录或死亡、通关计数的旧档也开放，不补发历史点数。余额、解锁、方向、槽位和方案跟随存档。选定目标槽位后点击技能行的装入按钮，替换只影响当前方案。购买记录全方案共享，每套方案独立选择基础或已购分支。
- 用 `scripts/tests/RunP2Checks.ps1 -Progress` 在隔离存档中依次检查结算、购买、住宅交互。加 `-Rendered` 会生成 `.godot/p2-check/progress.png`。
