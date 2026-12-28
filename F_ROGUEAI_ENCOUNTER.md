# F 层 RogueAI 二阶段战斗

玩家可以按任意顺序击碎三只主罐。左翼要穿过传送带，决定何时打断支援、抢伤害或随液浪撤退。右翼要搬运掩体换台，可以诱导机枪打罐。打碎对应主罐会永久解除该翼守卫，并招来本体的一轮封房横扫。

本文对应 [F_a1](scenes/levels/F_a1.tscn)、[F_boss_core](scenes/levels/F_boss_core.tscn) 和 [F_c1](scenes/levels/F_c1.tscn) 的二阶段战斗。上升平台的 Part1、Magnet 保持原流程。早期的 [双储备罐提案](JAR_MOZHUA_DESIGN.md) 留作设计记录。

## 进房与交火

| 玩家所在位置 | 主罐完整时 | 该房主罐碎裂后 |
| --- | --- | --- |
| 左翼 F_a1 | Cannon 回防，Part2 禁入，MachineGun 停火 | Cannon 永久停机，Part2 可以进房 |
| 核心 F_boss_core | Part2 和两台尚能行动的守卫可以同时进攻 | 本体仍可进房，不会因此关停翼房守卫 |
| 右翼 F_c1 | MachineGun 回防，Part2 禁入，Cannon 停火 | MachineGun 永久停机，Part2 可以进房 |

- 轨道只决定机械能到哪。普通攻击的感知和出手按实际同房判定。换房打断未完成的普通招，已出手的弹体和地面伤害只在出手房间结算。回防途中不攻击，轮子也不造成接触伤害。
- [F_a1](scenes/levels/F_a1.tscn) 向左、[F_c1](scenes/levels/F_c1.tscn) 向右各扩出 1200 像素。主罐、传送带、移动平台、Core 门线与守卫出生点保持原位。玩家可以绕过主罐，在罐后转身攻击。左炮与右机枪分别回到各翼局部 X = −4550 和 4410。进入 Core 后解除回防限位，仍受本台轨道约束。
- [Part2 轨道](resources/cutscene/F_boss_core_intro.tres)延伸至两翼外端，左翼横扫起点 X = −4200，右翼横扫终点 X = 4100。房间坐标由实际边界拼接，移动房间外壁时同时检查滑轨行程、房间边界、地面导航和相机。
- [守卫根节点](scripts/actors/enemies/EnemyF1RogueAITurret.cs) 的 `GuardWing` 默认关闭。[左炮](scenes/actors/characters/Enemy_F1_rogueAI_Cannon_wing.tscn)和[右机枪](scenes/actors/characters/Enemy_F1_rogueAI_MachineGun_wing.tscn)在继承场景中开启此项，进树时向所属翼房的 `OverloadRoom` 登记。每翼只有一个守卫名额，普通炮位与友方部署即使先入房也不占用名额。
- Core 从起手到收招错开两台守卫的强招。直射重炮、强化三路弹跳都与机枪强化长扫互斥。普通一路弹跳、机枪普通扫射、近战与本体攻击独立。过载不会强制两守卫停火。
- 守卫保留原近战击退、弱点窗口和可打断的临时充能罐。打断充能可令守卫眩晕，充能成功则获得强化。临时罐受伤不会扣主罐的血。主动击杀守卫和碎罐停机走不同流程，停机不会发放击杀结算。

## 左翼 · 两次接近，允许一次打穿

[左翼过场](resources/cutscene/F_a1_intro.tres) 使用[守翼 Cannon](scenes/actors/characters/Enemy_F1_rogueAI_Cannon_wing.tscn) 和[左主罐](scenes/environments/jar_mozhua_cannon.tscn)。常规打法是第一次突破后打破外壳，沿入口方向撤退，再次接近时拆掉内壳，趁第二轮蓄力打碎罐芯。能在首轮蓄力结束前打完三段，就能一次通过。没有强制撤退、锁血到退潮或按接近次数解锁的条件。

### 穿越传送带

1. 在 `F_a1/CannonSalvoTargets` 下按 **罐侧到入口** 排列六个 Marker2D。起手时按玩家在首尾连线上的进度选顺序。近罐从罐侧向入口逐发抛射，远罐从入口向罐侧抛射。换向点默认在中点。齐射期间锁定 `CannonPosts/Salvo` 的双轴位置并朝向入口，确保第一条带也在炮口前方。
2. 每发有独立的 [LandingIndicatorA](scenes/actors/etc/LandingIndicatorA.tscn)。抛物线飞行使用绝对 Z 层 3，压过传送机器的 2 层。落地只留 [EnergyOrbImpact](resources/effects/EnergyOrbImpact.tscn)，不叠加直射爆炸。液面通过 `GroundObjectController` 随传送带移动，在平地静止。带速和方向由场地决定。
3. 第一轮齐射起手同时尝试在 `CannonPosts/AssistJar` 放一只 **10 血支援罐**，沿用唯一组、进度表和 30 秒冷却。7.5 秒内打碎会令 Cannon 眩晕 5 秒。趁眩晕越线可直接打主罐，恢复后不补拦截。重进房间不重送首轮支援，后续独立选招仍按导航采样。
4. 越过 `BeltEdge` 的当帧取消齐射蓄力或停发剩余炮弹，已经离膛的继续落地。炮台移向 `Intercept` 的横坐标，对齐玩家纵坐标后锁定方向。退回带上 180 像素后才重新判为传送带路线，拦截冷却 4 秒。短时间反复越线不能刷新或取消已经起手的拦截。
5. 玩家退回带上后，左炮利用招间空档归位。滑轨两轴各自起步、限速、提前制动，停稳且朝向正确才可齐射。进房回防和越线拦截仍采用较快的速度。

### 罐前攻防与支援强化

支援成功获得 20 秒强化，招间停顿倍率 0.1，移动速度倍率 2。保留原近战和弱点窗口。弹跳蓄力开始时确定本次样式，途中强化结束也不变招。

| 攻击 | 普通 | 强化 |
| --- | --- | --- |
| 传送带齐射 | 1.2 秒蓄力，间隔 0.38 秒 | 间隔 0.30 秒，六发均不分裂 |
| 罐前拦截 | 炮口蓄力 0.8 秒，沿中路发射一颗弹，连续落地两次。无地面扇形、瞬时伤害或击退 | 同时发射斜上、正前、斜下三颗弹，每颗两跳，同样不显示扇形或分路预警 |
| 直射 | 保留一枚主炮、主落点预警、中心爆炸和完整液面 | 从中心向上、下、左、右各弹一颗，共四个小落点 |
| 破壳液浪 | 每层外壳各一轮 | 预警、速度、伤害均相同 |

小弹飞行 0.4 秒，不额外画落点圈。每次落地仅留半尺寸、半伤害的液面，基础每跳 4 点，跟随地面移动。落点越出本房、落在无支撑深坑或墙体内时截断该路。

### Cannon 本体与守翼版

- [Cannon 本体](scenes/actors/characters/Enemy_F1_rogueAI_Cannon.tscn)的 `SimpleMeleeAttackPro` 开启 `CrossBounce`。强化直射在主弹落地时分裂，普通直射和六发齐射不分裂。普通与强化弹跳共用本体的 `CannonFan` 节点。
- 独立部署和守卫在 Core 时，目标位于正前方 1200～2710 像素、纵向偏差不超过 240 像素时，弹跳以权重 25 参与选招。首跳横距取起手时的目标距离，最多 1820 像素，第二跳再前进 650 像素。越界会截断该路。带独立 `CombatProfile` 的投影沿用原攻击配置。
- [守翼版](scenes/actors/characters/Enemy_F1_rogueAI_Cannon_wing.tscn)继承上述招式，另配守翼控制器、齐射节奏与破壳液浪。在左翼，弹跳只用于越线拦截，使用完整首跳距离。破壳优先于拦截。

### 近战前压

普通和强化近战共用 [RogueCannonMeleeAttack](scripts/actors/enemies/attacks/RogueCannonMeleeAttack.cs)。只有挂在水平滑轨上的敌方 Cannon 启用 `Sprite2D/MeleeAttackArea/Approach`。按场景的 0.6 缩放，胶囊从中心向左右各延伸约 1830 像素，上下各 360 像素。进入范围后近战可以参与选招，实际命中仍看原来的 `MeleeDmgArea` 和动画事件。

0.8 秒预热的前 0.6 秒沿横轨逼近、沿滑槽对齐玩家，最后 0.2 秒停稳，给玩家留出闪避时间。已经贴近时不后退，玩家绕到背后时停止追击。切房、眩晕、停机或破壳抢招会中断前压。破壳换成液浪时炮台原地蓄力。

前压从静止加速，按剩余时间和剩余路程提前刹车。默认约 0.22 秒加到最高速，从最高速刹停约需 0.23 秒。玩家突然贴近时，炮台会滑入期望间距内，最多滑到玩家当前横坐标。降低加速度会让起步更慢，降低减速度会让制动更早、滑行更长。两者都会影响可追击距离，调低后要复验起手范围边缘能否打到静止玩家。

### 蓄力与炮口

直射、齐射、弹跳、液浪沿用 [EnergyOrbCharge](resources/effects/EnergyOrbCharge.tscn) 和 `SpineBoneNode2/Marker2D`。用 2 秒的 `preheat` 或 `d_preheat` 作为动作基准。Cannon 的 `AnimationController.WarmupSourcePath` 指向本机攻击控制器，装配后再绑定，兼容守翼版替换脚本。收到子招起手通知即切换预热动作，光球与骨骼同帧起播，保留原片段 0.5 秒的亮起延迟。出膛或中断时清除旧球，换招从头蓄力。下表帧数从起手算起，60 Hz 观察允许相差一帧。

| 攻击 | 蓄力时间 | 光球首次可见 |
| --- | --- | --- |
| 直射及强化直射 | 2 秒 | 约第 30 帧 |
| 齐射 | 1.2 秒 | 约第 18 帧 |
| 一路与三路弹跳 | 0.8 秒 | 约第 12 帧 |
| 破壳液浪 | 2.5 秒 | 约第 37～38 帧 |

两次破壳共用守翼场景中 `CannonFlood → Effects[0] → PropertyOverrides` 的 `scale = Vector2(2, 2)`。这个倍率仅作用于炮口蓄力光球。离膛弹、液面、预警与其他招式保持原尺寸。

近战使用 `skill` 或 `d_skill`，后摆时改跟随 `SpineBoneNode3/MeleeMuzzle`。保持原速，第 30 帧亮球，约第 51 帧命中。单独投放支援罐没有抬炮动作，只显示充能条。首轮同步放罐时由齐射播放一次蓄力。

### 地面预警的配置

Cannon 仅在破壳液浪时使用 [GroundWarning](resources/effects/GroundWarning.tscn)。直射主弹和传送带齐射保留各自的 `LandingIndicatorA` 落点圈。普通、强化弹跳和四向分裂小弹都不画地面预警。

- [通用预警](ENEMY_ATTACK_TEMPLATE_GUIDE.md#通用地面预警)保持单色红、纵深比 0.70，无箭头或闪烁。液浪的 `Warning.FrontIrregularity` 当前为 0.45，同时控制扩散红弧和绿浪边缘的起伏。固定危险区外框与入口安全线不动。
- [液浪场景](resources/effects/RogueCannonFlood.tscn)的 `Warning` 子节点使用矩形。运行时长度取自罐后房间边界到 `FloodLimit` 的距离，全宽为 `FloodHalfHeight` 的两倍。底色覆盖整个危险区，红弧从落点朝入口推进。炮弹落地后实际液面逐步替代预警，入口安全区不着色。
- [液浪着色器](shaders/materials/rogue_cannon_flood.gdshader)和 [Covers](scripts/fx/RogueCannonFlood.cs) 用相同的波峰曲线计算覆盖，左右波峰错开，接近终点逐渐展平。两层错速采样 `noise_combined.png` 产生内部流纹和泡沫，细纹始终留在覆盖范围内。调整实际范围时改场景锚点和 `FloodHalfHeight`。

### 破壳与液浪

- 左罐为 **300 / 300 / 10**，Inspector 中的 `Stages` 是累计阈值 300、600、610，另有出生段 0。单击溢出不跨层，沿用两次破壳动画的短暂无敌。中罐与右罐仍为 100 / 100 / 10。左罐拒绝来自本房 Cannon 的伤害，包括已发炮弹和延迟爆炸。击杀炮台不扣主罐血量。
- 每次实际破壳通知存活的 Cannon，打断普通招并预警 2.5 秒。随后从炮口发射一枚能量弹，飞行 0.30 秒至 `CannonPosts/FloodImpact`（左罐前 350 像素，未配置时回退至主罐锚点）。飞行中保留预警，落地后从该点开始扩散。全程不叠加普通爆炸、落点圈或小液池。波前向 `CannonPosts/FloodLimit` 推进 5 秒，覆盖罐后与六条带，右侧入口留安全区。到达后维持 0.2 秒，退色 0.3 秒期间不伤人。
- 首次命中造成 15 点基础伤害，沿入口方向短推 520 像素。留在积液里每 0.65 秒受 6 点基础伤害，持续向入口推，不重复打硬直。可以纵向移动、Dash，也能抢在浪前无伤撤离。
- 连破两层保留两个独立轮次。第二轮等第一轮退潮后再完整预警。蓄力时离房或眩晕先撤销预告，回房或恢复后重新预警。击杀 Cannon 或打碎罐芯会取消所有尚未发射的轮次。**已离膛的能量弹照常落地，液浪自然退潮，Part2 同时可以锁房、进场和过载。**

## 右翼 · 投盾换台

[基础机枪](scenes/actors/characters/Enemy_F1_rogueAI_MachineGun.tscn)配置扫射节奏和弱点。普通和强化均预热 2 秒，使用 `preheat` 动画提示起手，全程无瞄准线。每轮 `attack` 动画的三个 `hit` 各发一枚子弹，普通持续 3 秒共 **9 发**，强化持续 10 秒共 **30 发**。两招收招均为 0.53 秒。弱点从起手后 0.3 秒开放，普通到 5.1 秒，强化到 12.1 秒。中断时停止后续发射并关闭攻击弱点，已离膛弹体继续飞行。

[右翼过场](resources/cutscene/F_c1_intro.tres)使用[守翼机枪](scenes/actors/characters/Enemy_F1_rogueAI_MachineGun_wing.tscn)。敌方机枪沿枪口朝向发射，沿用 [EnergyBullet](resources/effects/EnergyBullet.tscn) 的弱追踪和随机偏移，不在预热时锁点。基础弹速为 1200 像素/秒。守翼机枪将两招的 `ShotSpeed` 覆盖为 2400，以便从远端压制入口。进入 Core 后，同一台机枪保留弹速，关闭额外感知范围和回防限位，只有强化长扫占用 `HeavyFire`。平台运动不改变射击节奏。

1. 入口 [出货机](scenes/environments/trans_belt_machine.tscn) 的家具池只放 [Lv1 盾墙](resources/items/Furniture_F_Shield.tres)。用普通家具操作拾取、放下或投掷，无瞄准辅助。玩家也能用原有闪避或 Yui 能力突破。
2. 盾墙落稳后挡人、挡弹并跟随平台。手持、受击脱手下落、飞行和回弹期间没有遮挡。保留 `Destructible = false`，开启 `HitFeedbackWhenIndestructible`。玩家攻击和机枪弹命中时，盾墙闪白、抖动并播放金属撞击音，不扣耐久。
3. 盾墙沿用 Lv1 家具回弹，落地顺势前滚，撞墙或命中目标后反向弹开。投向移动平台时要预留前滚距离和落稳时间。可重复投向主罐和敌人，每次按普通 Lv1 伤害结算。掉坑时播放通用坠落动画，使用 `fall_shield` 外观。
4. [RoomFurnitureSupply](scripts/environments/RoomFurnitureSupply.cs) 跟踪本次出货的原件。举起、放下、投出、受击脱手都占用同一个名额。玩家落坑时回收旧件，回岸后恢复供货。盾掉坑、离开右翼、房间卸载时也收回旧件。重载不保留旧栈，不可通过复制、分裂或撤回构筑获得第二面永久盾。详见[投掷生命周期](THROW_ITEM_LIFECYCLE.md)。

## 主罐与封房

三个过场分别生成 [JarLeft](resources/cutscene/F_a1_intro.tres)、[JarMiddle](resources/cutscene/F_boss_core_intro.tres)、[JarRight](resources/cutscene/F_c1_intro.tres)。只有归入本体 `PartGroup` 的主罐最终碎裂才结算。击中外壳、破掉中间阶段、拆护甲均不算一次碎罐。

| 碎罐序号 | 本体血量 | 本轮过载 |
| --- | --- | --- |
| 首次 | 40 → 30 | 普通，单程 4 秒 |
| 第二次 | 30 → 20 | 普通，单程 4 秒 |
| 第三次 | 20 → 10 | Down 过渡 0.8 秒后执行 Pro，往返共 8 秒 |

1. 玩家和投掷家具都可以打出最后一击。右翼允许 MachineGun 误伤碎罐，左翼禁止 Cannon 伤害自己的主罐。碎裂当帧关停本翼守卫，取消后续发射，已离膛的弹、对应落点和既有液面照常结束。机器、传送带与移动平台继续工作。
2. 本体打断普通招，优先处理过载。玩家站在门线上时不关门。确认玩家进入可锁房间后先封出口，再沿轨进场。尚未破罐的另一翼仍受禁入保护，未执行的过载保留到可以锁房时。
3. 进房后才启动完整蓄力预警。光柱在视野外时，屏边方向标和进度环提示来向。收招、死亡或中断即放开本轮门禁。
4. 连续碎罐时按序保留每轮版本。正在执行的横扫不会被下一罐重启。两轮之间可输出或换房，下一轮重新选择玩家所在房间。若第三罐在横扫期间碎裂，先完成当前横扫再下降。提前击杀本体会取消所有未执行的过载。

## 本体招式与反击窗口

- **预警开坑**。F 战斗房里的 `RogueAISlamA` 改为一次 [InkTrapdoor](scenes/environments/InkTrapdoor.tscn)。先固定落点并显示边缘，完全张开才会坠落。门边、深坑、移动台、墙体及无可达回岸点的位置不能选用。即将张开时重新检查，地形失效则撤销。原干扰区 SlamB 与 Pro 保留。独立场景和部署技能继续使用旧版 SlamA。
- **近身下砸**。进入范围才可起手。Pro 保留五次动画命中，延长每一圈的时长。只拉长 Active 会额外触发命中，调节时使用 `StrikePeriod` 和 `StrikeLoopCount`。
- **Down 横移射击**。装甲存在时被持续贴身，先给出左右方向预告，然后沿本房轨道短移并打两枚短追踪弹。靠墙选择空间足够的一侧。与下砸互斥，停稳后有反击窗口，独立冷却后可再次使用。护甲破坏后停止横移，沿用 1 秒破甲保护。三间房都能继续追击。

## 调参入口

以下是首轮实测配置，数值仍可按手感调整。项目距离单位为像素，时间单位为秒。

| 位置 | 初值 | 观察点 |
| --- | --- | --- |
| [守卫根节点](scripts/actors/enemies/EnemyF1RogueAITurret.cs) | `ReturnSpeed` 5000，`ReturnAcceleration` 32000，`GuardAdvance` 左 1550、右 1600，机枪开启 `ReturnToFarEnd` | 回防后不能一路跟到门口 |
| [左炮回位](scripts/actors/enemies/EnemyF1RogueAICannon.cs) | `SalvoReturnSpeed` 1300 像素/秒，`SalvoAcceleration` 3600 像素/秒² | 回到上方炮位时观察起步、制动和停稳 |
| [近战前压](scripts/actors/enemies/attacks/RogueCannonMeleeAttack.cs) | `MeleeAttack` 和 `MeleeAttackPro` 各自的 `Warmup Approach` 组，`ApproachSpeed` 2500 像素/秒，`ApproachAcceleration` 11500 像素/秒²，`ApproachDeceleration` 11000 像素/秒²，`StopDistance` 400 像素，`SettleSeconds` 0.2 秒 | 近身直跑会被追上，停步时 Dash 可躲开 |
| [守翼重炮](scenes/actors/characters/Enemy_F1_rogueAI_Cannon_wing.tscn) | `SalvoWarmup` 1.2，`ShotInterval` 0.38 / 0.30，`FlightTime` 0.95，`ArcHeight` 800 | 仅齐射缩短蓄力，主炮直射仍蓄力 2 秒 |
| [左翼炮位](scenes/levels/F_a1.tscn) 与[过场](resources/cutscene/F_a1_intro.tres) | `CarriageFarOffset` 70，`RouteHysteresis` 180，`InterceptCooldown` 4，`FloodHalfHeight` 1210 | 修改轨道时检查炮口、两条坑沿和入口安全区 |
| [罐前拦截](scripts/actors/enemies/attacks/RogueCannonFanAttack.cs) 与[小弹](scripts/actors/enemies/attacks/EnergyOrbShot.cs) | `FirstHop` (1820, 380)，`SecondHop` (650, 240)，`MinRange` 1200，`TargetMargin` 240，四向弹距 510 | 起手后可以绕开，弹跳之间能找到回罐路线 |
| [液浪](resources/effects/RogueCannonFlood.tscn) | `CannonFlood.FlightTime` 0.30，`TravelSeconds` 5，`CurrentSpeed` 1180，`TickSeconds` 0.65，蓄力在守翼炮的 `CannonFlood` 调整 | 常规输出能撤出，高输出仍有机会打穿 |
| [机枪](scripts/actors/enemies/attacks/RogueMachineGunAttack.cs) | 预热 2，射击 3 / 10，恢复 0.53，`ShotSpeed` 为 0 时沿用弹体速度，守翼为 2400 | 普通 9 发、强化 30 发，入口有压力，能借盾换台 |
| F_c1 的 `trans_belt_machine` | `IntervalSeconds` 1 | 出货后由传送带送出，同一时间只借出一面盾墙 |
| [战斗房组件](scripts/managers/OverloadRoom.cs) | `GateClearance` 220，`RoomBounds`、`JarAnchor` 和 `IsWing` 由房间接线 | 门线安全、同房命中、翼罐对应停机 |
| [Part2](scenes/actors/characters/Enemy_F1_rogueAI_part2.tscn) | 护甲 500，蓄力 3，连续过载间隔 1，跨房追速 1500 | 提前击杀不等过载播完 |
| [开坑](scripts/actors/enemies/attacks/RogueAITrapdoorAttack.cs) 与下砸 | 预警 0.95，近身半径 580，五连间隔 1.2 | 有撤出路线，五击可逐次判断 |
| [横移](scripts/actors/enemies/attacks/RogueAIEvadeAttack.cs) | 480 范围内持续 0.7，预警 0.4，横移 760 / 0.8，恢复 1.2，冷却倍率 6 | 每发只追踪 0.2，能追上并反击 |

## 回归与试玩

从项目根目录运行 [RunRogueEncounterChecks.ps1](scripts/tests/RunRogueEncounterChecks.ps1)。默认构建后使用独立存档目录，`-SkipBuild` 复用最近一次构建，`-Rendered` 同时输出实机截图。脚本检查进程退出、完成标记和错误日志。

炮口时序用例固定 `--fixed-fps 60`。比较其他帧率时，从光球实例生成到首次可见按渲染帧计数，并核对同帧 Spine 片段时间。30 FPS 实拍齐射在第 9 个渲染帧亮球，120 FPS 记录为第 36 帧，均为 0.30 秒，预热片段时间同为 0.50 秒。30 FPS 下一次渲染包含两个物理步，直接套用 60 FPS 断言会在齐射记录到物理步 16，早于预期的 18 ± 1。

| 用例 | 判据 |
| --- | --- |
| [三房联动](scripts/tests/RogueEncounterChecks.gd) | 按过场配置实例化轨道，重命名房间，测试两翼罐外通行、守卫回防、Part2 行程、误伤最后一击、门线、连破三罐、换房重锁、提前击杀、跨房追击 |
| [守卫](scripts/tests/RogueTurretChecks.gd) | 六落点正反序、预警与液面、停机保留已发射弹、同房守卫登记、两版机枪弹数与弱点、无瞄准线、入口命中、切房停射、Core 两台强招错开 |
| [左翼实战](scripts/tests/RogueCannonChecks.gd) | 用跑动、转向和普攻打支援罐。攻击 30 破一层后撤退，再次进场绕到罐后收尾，若原地连续攻击则被推离。攻击 50 持续输出一次打穿。另测连破、眩晕、击杀、切房、液浪与过载并行 |
| [支援与越线](scripts/tests/CannonAssistChecks.gd) | 首轮只出一罐，打断与自然强化，跨线取消齐射，反复跨线不取消拦截 |
| [通用预警](scripts/tests/GroundWarningChecks.gd) | 四种形状、纵深与范围切换、平滑与不规则扩散、淡出、多实例、旋转与缩放、进度静止时逐像素一致、蓄力时卸载 |
| [本体与守翼共用招式](scripts/tests/CannonBaseChecks.gd) | 独立部署与 Core 内守卫实际出手、左右朝向、四向分裂、一路和三路弹跳、强化与长扫互斥 |
| [炮口时序](scripts/tests/CannonChargeChecks.gd) | 按物理帧对照 Spine 动作、光球亮起与消失、炮口跟随、破壳打断、近战命中时机 |
| [近战追击](scripts/tests/CannonMeleeChecks.gd) | 左右起手、沿滑槽追击、停步和受击帧、Dash 躲避、眩晕、停机及左翼破壳抢招 |
| [拦截与弹跳](scripts/tests/CannonBounceChecks.gd) | 普通一路两跳、强化三路各两跳且无扇形预警、短蓄力可见、四向各一跳，落点截断，实踩小液面伤害 |
| [液浪](scripts/tests/CannonFloodChecks.gd) | 离膛、落地、二次预警中断重启、预警与伤害边界、入口无伤、持续推移、Dash、无敌及炮台移除。渲染模式还对照左右波峰、实际受击边界和预警 |
| [本体](scripts/tests/RogueAIPart2Probe.gd) | 安全落点、撤招、真实坠落、两轮横移、破甲、五次命中时序 |
| [唯一盾墙](scripts/tests/ShieldSupplyProbe.cs) | 传送带出货、挡弹与受击反馈、手持脱手、回弹与反复投掷、平台承载、坠落动画、构筑、离房及重载 |

### 左翼节奏对照

固定 60 帧、种子 735，从入口跑向支援罐，普攻打断后继续跑向左罐。下表只改变主角基础攻击力和破壳后的操作。计时从入口起跑算起，无装备特效或 Yui 协助。数值用于比较同一路线，实战攻速、站位和家具挡路都会改变结果。

| 攻击力 | 第一层破后 | 本轮场景实测 |
| --- | --- | --- |
| 30 | 继续普攻 | 打到剩 10 血时被首轮液浪推开，来不及补刀 |
| 30 | 立即撤退 | 无伤抵达安全区，退潮后再进场，绕开液池从罐后补刀，约 29.8 秒破罐 |
| 40 | 继续普攻 | 约 12.3 秒破罐，首轮能量弹已离膛，仍需避开液浪 |
| 50 | 继续普攻 | 约 11.2 秒破罐，两轮均未发射 |

人工试玩重点是从入口正常冲到罐前的完整路线。分别尝试有盾和无盾过坑，记录机枪最后一发经过平台后，下一轮扫射到达前能否完成换台。左翼从两侧折返，确认液面交错时仍能读出通路。三罐顺序自由，尤其要观察把翼罐留到最后时，在该翼承受往返过载的难度。
