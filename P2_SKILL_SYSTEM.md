# Yui 技能系统实施规范

2026-12-17 核对。新版目标以本文为准。当前运行行为以仓库资源、脚本和对应测试为准。[架构文档](P2_ARCHITECTURE.md) 记录接线与表现细节，[早期路线图](P2_AND_GAMEPLAY_ROADMAP.md) 保留设计沿革。当前已接入选档迁移，测试只使用隔离存档。

## 1. 实施清单

**已实施**表示已有对应运行路径，**部分实施**表示仍有明确差距，**尚未实施**表示尚缺新版能力，**暂缓**表示等待前置系统或设计确认。状态按功能分别记录，已有测试通过不代表新版整体验收。

| 能力 | 状态 | 仓库现状与下一步 |
| --- | --- | --- |
| 技能目录 | 部分实施 | [共享目录 Progression.Skills](resources/companions/Progression.tres) 已统一，当前含 Heal、Shield、Guard、Taunt、Intrusion、Flight。撤下 Guard，诱饵已替换 Taunt，新增投掷支援。仅核对数量会漏掉差异 |
| 星星、住宅与方案 | 已实施 | 分支独立定价，购买后仅当前方案选用。其他方案可免费选用已购形态，基础形态可切回 |
| 三个常开技能槽 | 已实施 | 住宅、独立场景和正式出击均为三槽，新档全空 |
| 玩家永久装备槽 | 已实施 | 按 1、3、5 个基础技能解锁，已接入库存、快捷键、滚轮、HUD 和跨场景快照 |
| 轮盘、目标交互 | 已实施 | [指令控制器](scripts/companions/P2CommandController.cs) 处理短按和轮盘，[挑战确认](scripts/companions/P2CommandController.Challenge.cs) 独立处理刷新与远程开始 |
| 生命恢复、复活、持续治疗圈 | 已实施 | 三种形态只自动触发。复活每局一次，治疗圈接近后生成。外部 AI 离岗决策待接入 |
| 护盾 | 已实施 | 自动单次盾、未受击到期、免疫窗口、电击减速、近战反震 |
| 诱饵 | 已实施 | [P2DecoySkillHandler](scripts/companions/P2DecoySkillHandler.cs) 自主选点后化为全息投影吸引敌人，闪光/爆炸分支在到期或被玩家指令打断时生效 |
| 破解基础与刷新分支 | 已实施 | [Intrusion](scripts/companions/P2IntrusionSkillHandler.cs) 与挑战箱权限联动。旧减压、加压资源不属于新版选项 |
| 飞行基础与坠落救援 | 已实施 | [飞行会话](scripts/companions/P2FlightSkillHandler.cs) 与 [落地处理](scripts/companions/P2FlightLanding.cs) 已接入。救援分支已独立定价 |
| 投掷支援基础与反制优先 | 尚未实施 | 目录无对应技能，搬运武器不能代替自动投掷 |
| 警报、飞行分支二、投掷分支二 | 暂缓 | 警报等待场景开关与额外波次接口，另两项效果待定。暂不出售 |

## 2. 养成、存档与装备槽

- 新档三个 Yui 技能槽全部开放，初始均为空。同一方案内技能不重复。首次出击结束后开放购买，放弃也算。每击败一名符合条件的精英记一星，出击结束入账。调试发星沿用当前档，调试版保留首次出击前购买入口。
- 基础技能和每个分支分别付费，分支要求已购基础技能。已购形态含基础形态，在家免费切换。购买全方案共享，各方案分别保存装配顺序和选中的形态。出击锁定当前方案，调试换装例外。卸装不退款，不撤销永久槽。
- [技能定义](scripts/companions/P2SupportSkillDefinition.cs) 的 UnlockPrice 配置基础价，Branches 保存该技能的分支，[P2SkillBranch](scripts/companions/P2SkillBranch.cs) 的 Price 配置各分支价格，初值沿用该技能原强化价。OverrideHandler 可替换处理器。购买按技能 ID 和分支 ID 联合识别，装配时复制技能及所选处理器，副本不携带分支列表。
- 在 Godot 中展开 `AI_Executor → Progression → Skills`，也可直接打开 [技能资源目录](resources/companions/skills/)。单纯调整数值的分支内嵌于各技能的 `Branches`，可分别配置冷却、范围和强度倍率。替换行为的分支使用 [独立资源](resources/companions/skills/branches/)，由所属技能引用，无需在 P2 场景增加节点。
- [治疗](resources/companions/skills/Heal.tres) 的 `boost` 和 `quick` 分别对应复活和持续治疗圈，[破解](resources/companions/skills/Intrusion.tres) 的 `boost` 对应刷新挑战，[飞行支援](resources/companions/skills/Flight.tres) 的 `rescue` 对应坠落救援。保留这些 ID 以兼容已有存档。
- 正式选档时对 Companion.version 低于 2 的档案迁移一次，浏览列表不写盘。保留未花星星、出击资格与其他存档数据，清空旧 Yui 技能、分支和方案装配，不退已花星星。写盘成功后记录新版标识。新档与已迁移档重载不得再次清空。三个常开槽同时覆盖独立场景执行器、正式档和管理界面。

### 玩家装备栏

| 不同基础技能累计解锁数 | 永久槽 | 出门可用 | 局内扩满 |
| --- | --- | --- | --- |
| 0 | 0 | 3 | 5 |
| 1～2 | 1 | 4 | 6 |
| 3～4 | 2 | 5 | 7 |
| 5 及以上 | 3 | 6 | 8 |

阈值 1、3、5 由养成资源 PermanentSlotThresholds 配置。只统计不同基础技能，分支和多方案不重复计数。永久奖励绑定存档，Yui 缺席或眩晕仍可用。局内扩容最多两格，出击结束只回收局内扩容。默认值见 [PlayerInventoryComponent](scripts/actors/heroes/PlayerInventoryComponent.cs)。

显示顺序为基础槽 → 局内新增槽 → Yui 永久槽。只绘制可用槽，永久槽只改底色，交互、高亮和装备权限一致。局内扩容在永久槽左侧插入空槽。例：第 4 格永久槽正在手持武器，扩容后第 4 格为空，武器、选中状态及道具冷却随原槽移至第 5 格。同步检查快捷栏容量、输入映射、滚轮切换、背包和 HUD。

[玩家库存](scripts/actors/heroes/PlayerInventoryComponent.cs) 在初始化和存档写入成功后读取永久奖励。MaxCarriedWeaponSlots 配置基础与局内槽的合计上限，默认 5。PermanentStart 是永久槽起始下标，GetUnlockedWeaponSlots() 返回当前总容量。扩容时在 PermanentStart 插入空位，保留后方物品栈和投掷冷却。跨场景快照先恢复局内格数与冷却，扩容卡重放只补缺少的层数。

[快捷栏](scripts/ui/QuickBarPanel.cs) 的 PermanentTint 控制永久槽未选中时的底色，选中沿用通用选中框。InputMap 中 quickbar_1 至 quickbar_8 默认对应数字键 1 至 8，可在设置页改键。quickbar_previous 和 quickbar_next 默认对应滚轮上、下。键盘、滚轮和 AI 切换共用玩家的可用槽检查。

## 3. 六项技能目标

下表为新版资源初值。数值、范围、权限、特效场景与挂点由 Inspector 或资源提供。未确定的数值留待调试，不能据此推定现有配置已经更新。

| 技能与入口 | 基础形态 | 分支一 | 分支二 |
| --- | --- | --- | --- |
| 生命恢复 · 自动 · 60 秒 | 生命低于 1/4 时恢复 30 点 | 替代常规治疗。致命伤时最高优先级赶到玩家处，恢复最大生命的一半，每局一次，眩晕和任务不阻断 | 低于 1/3 时赶到玩家处，生成缓慢跟随玩家的圆形治疗区，持续 10 秒，圈内每秒恢复 6 点。超过阈值仍持续，离圈停止受益 |
| 护盾 · 自动 · 45 秒 | 敌人接近时给予单次免伤盾，未受击持续 10 秒。首次受击后 1 秒内连续伤害均无效，沿用现有免伤盾表现 | 持盾期间每秒对周围敌人造成 10 点电击伤害并减速 30%，未受击时限降为 5 秒 | 持盾时近战攻击玩家的敌人眩晕 3 秒，未受击时限降为 5 秒 |
| 诱饵 · 自主 · 45 秒 | Yui 化为玩家全息投影，吸引附近允许转移目标的敌人 8 秒，期间免眩晕 | 到期或被玩家指令打断时闪光，附近敌人眩晕 3 秒 | 到期或被玩家指令打断时原地爆炸，造成范围伤害及击退 |
| 破解 · 目标交互 · 0 秒 | 装备后可代开允许交互的未锁宝箱 | 开战前可刷新兼容挑战配置，每箱成功一次，保留奖励池 | 有警报权限的房间可触发额外配置波次，正常掉落，暂缓 |
| 飞行支援 · 主动 · 10 秒 | 接近玩家后携带飞行 5 秒，玩家控制移动 | 坠落时自动接住，持续 5 秒，和主动飞行共用冷却 | 待定 |
| 投掷支援 · 自动 · 0 秒 | 仅使用非手持、冷却完毕的投掷武器，共用玩家道具冷却，不动一次性家具 | 优先瞄准处于反制窗口的敌人，沿用正常命中与反制判定 | 待定 |

正式参数中 [Heal.tres](resources/companions/skills/Heal.tres) 为 30 点、60 秒，[Shield.tres](resources/companions/skills/Shield.tres) 为 60 秒。实测时可以在资源中修改 CooldownSeconds，战斗回归使用独立副本检查正式冷却。[Taunt.tres](resources/companions/skills/Taunt.tres) 为诱饵，45 秒，处理器默认持续 8 秒。隐藏轮盘入口后仍需在执行层验证触发来源。复活须在死亡结算前裁决，跨房、换层或重装不得重置本局次数。

### 护盾实施细节

- [基础护盾](resources/companions/skills/Shield.tres) 只允许自动触发。敌人进入警戒范围（基础盾为 320）时，基础盾、电击盾和反震盾均沿用基础治疗的接近流程。Yui 播放 move 跟到玩家侧面后播放 action，默认在动作第 0.5 秒施盾，此时开始计算持续时间、分支脉冲和技能冷却。各分支可独立配置 ApproachSpeed、StandOff 和 ActionImpact。接近或前摇期间被打断、卸装或玩家已获其他护盾时取消，不消耗冷却。共用 [次数盾控制器](scripts/core/effects/ChargeShieldController.cs) 和 ShieldRingEffect，已有同级或更强护盾、正在免疫时不会刷新或消耗冷却。未受击持续 10 秒，分支均为 5 秒。首次受击后保留完整 1 秒免疫，连续命中不延长。玩家离房、卸下或其他来源覆盖时结束当前效果。
- [电击护盾](resources/companions/skills/branches/Shield_Shock.tres) 沿用 boost。自动触发和伤害按脚底坐标判定，椭圆横半径分别由 AutoDangerRadius 和 ShockRadius 配置（当前均为 600），纵半径按 ShockDepthRatio 0.7 缩放为 420。第 1 秒开始每秒对同房间、椭圆内的敌人各造成 10 点区域伤害。命中减速 30%，持续一个脉冲间隔，重复命中刷新。电弧由 [ShieldDischarge](resources/effects/ShieldDischarge.tscn) 复用 lightning_beam 着色器，空范围不放电，每个范围内的敌人各一条连线。放电椭圆以玩家视觉锚点为中心，横半径取放电时的护盾半宽，纵半径按 OriginDepthRatio（默认 0.5）缩放。每帧从椭圆上距敌人视觉锚点最近的点连至该锚点，敌人离开范围或死亡时停止绘制。
- [反震护盾](resources/companions/skills/branches/Shield_Counter.tres) 沿用 quick。近战攻击在伤害分发时标记为 MeleeContact，护盾格挡后对真实攻击者施加 3 秒眩晕，遵守眩晕免疫。子弹、光束和区域伤害不会触发反震。未格挡的近战仍按 DirectAttack 结算。两个分支各需 4 星，保留已有购买和预设。

### 诱饵实施细节

- 基础诱饵与两个分支均只自动触发，CastRange 为 0（仅同房）。同房存在至少一个可转移敌人且距 Yui 在 TriggerRadius（1200）内时自动施放；候选点在当前房间按 SampleSpacing（200）均匀采样，过滤房间外与玩家碰撞体命中的位置，按 Radius（900）内可转移敌人数评分，同分取离 Yui 最近的点。Yui 沿用基础治疗的接近和 action 前摇流程直接走向该点，第 ActionImpact 秒施展并开始 45 秒冷却；施展时没有可吸引敌人则不消耗冷却。
- 施放后 Yui 定身，隐藏 SpineSprite/OutlineLayer，保留影子和 HitArea，挂载 [YuiHologram](resources/effects/YuiHologram.tscn) 并朝最近敌人翻转；投影期间跳过受击与眩晕处理，进入半径的敌人会被补入吸引列表，敌人死亡、目标改变或离开房间时释放。投影到期或接受玩家新指令（含召回、手动飞行与守护）时，在投影原点结算一次分支效果。无效指令不打断。换房、卸装、玩家倒地/死亡/坠落或实例失效优先清理，不触发结束效果。
- [闪光诱饵](resources/companions/skills/branches/Decoy_Flash.tres) 到期或被玩家指令打断时生成 DiscoFlashRays 视觉，并对 FlashRadius（600）内同房敌人施加 3 秒眩晕（遵守 Stun 免疫，沿用 yui_decoy_stun 刷新）。[爆炸诱饵](resources/companions/skills/branches/Decoy_Explode.tres) 复用 BoomDmgEffect 内置伤害与击退（伤害 20、横半径 600、纵向按 0.8 缩放、击退 300px / 0.35 秒，仅 Enemy 且仅同房，攻击者为玩家），并生成 PulseRingVisual 扩散环。旧存档的 boost/quick 分支记录不再匹配 flash/explode。

### 生命恢复实施细节

- [基础治疗](scripts/companions/P2HealSkillHandler.cs) 在生命严格低于 1/4 时触发。与复活、护盾共用 [接近和施法参数](scripts/companions/P2TreatmentHandler.cs)，通过 Heal.tres 的 Handler 单独配置。Yui 播放 move 赶到玩家侧面，跟随移动中的玩家，在 action 第 0.5 秒回血、显示特效并开始冷却。按实际回复量统计，保留装备增幅。已有任务、飞行或守护时等待，施法被打断、换房、卸装、玩家回满或死亡时取消，不消耗冷却。普通治疗不提供免死或倒地保护。
- 三种形态均拒绝轮盘、手动请求和外部直接施放。沿用已有购买标识，原 `boost` 对应复活，原 `quick` 对应持续治疗圈。
- [通用治疗粒子](scripts/fx/HealingParticles.cs) 可直接实例化到任意 Node2D 或 Marker2D 下，继承挂点变换。颜色、大小、数量和上浮参数在特效场景根节点调整。单次播放结束自动释放，循环特效由调用方释放或随父节点卸载。
- 基础治疗与复活场景的 HealEffect 引用 [HealingBurst](resources/effects/HealingBurst.tscn)，每次圈内实际回血的 TickEffect 引用 [HealingTick](resources/effects/HealingTick.tscn)。FieldEffect 引用 [HealingArea](resources/effects/HealingArea.tscn)，生成前通过 IRadiusEffect 传入技能半径。清空对应引用只关闭该项表现。
- 玩家在免伤、合并结算后和生命通知前裁决致命伤。优先按挂载顺序尝试自身的复活效果，全部不可用时才请求同房绑定的 Yui。首个成功的来源立即消耗一次机会。自身效果当帧回血，Yui 救援延迟回血。没有可用来源才进入正常死亡流程。
- [通用复活场景](resources/effects/RevivalEffect.tscn) 的 HealthRatio 按触发时最大生命计算，四舍五入且至少恢复 1 点。每个 EffectId 每局一次，消耗记录存在 RunSession，独立场景随玩家实例保存。新增独立来源时继承此场景并设置独立、稳定的 EffectId。重复实例、换层和重装共用同一来源的次数。
- [濒死守护](scenes/builds/normal/NormalDeathDefyEffect.tscn) 覆盖 HealthRatio 为 1，取消原有冷却与额外无敌。[Yui 复活分支](resources/companions/skills/branches/Heal_Revive.tres) 通过 RevivalScene 引用默认比例 0.5 的场景。救援时 Yui 解除眩晕、取消任务、结束飞行，以 ApproachSpeed（2400 世界像素/秒）播放 move 接近，停在玩家侧面 StandOff（320 世界像素）处。action 播放到 ActionImpact（0.5 秒）且倒地达到最短时间后结算。
- [Downed](scripts/actors/heroes/states/PlayerDownedState.cs) 期间玩家 HP 为 0、IsDowned 为真、IsDeadOrDying 为假。倒地复用 death 动画，屏蔽操作、普通治疗与伤害。玩家端保存已确认的恢复量，最短倒地 MinimumSeconds 为 1 秒。卸装、同伴卸载或换房时由玩家端保底结算，救援停止推进时 RescueTimeout（3 秒）兜底。起身回 Idle，默认提供 RecoveryProtection（1 秒）受击保护。未挂载 Downed 的旧玩家场景沿用立即复活。
- [治疗圈](scripts/companions/P2HealingFieldHandler.cs) 在 [Heal_Field.tres](resources/companions/skills/branches/Heal_Field.tres) 的 OverrideHandler 调整。到达距离为 65。地面椭圆的水平半径为 Radius（220），垂直半径为 Radius × DepthRatio（0.56 倍）。治疗判定和投影共用这两个参数。生成时开始冷却，第 1 至 10 秒各判定一次，生效期间禁止重复开圈。
- HoverHeight 为世界像素高度（450），LiftSeconds 控制升降时间（各 0.35 秒）。VisualElevation2D 抬升立绘与描边，影子原地缩小，根节点保持地面跟随。IProjectedArea 接收实时高度和纵深比例。飞行支援接管前恢复原姿态，飞行结束后仍在生效的治疗圈重新升起。切房、卸装、玩家死亡或实例卸载时回收并还原姿态。

### 行为与权限

- 住宅进入场景、选档或保存并关闭管理面板时装配当前方案，技能试用不开始出击。驻点允许使用同伴指令和技能。选择“召回”会中断当前任务或飞行，直接返回本房间的驻点。非驻点房间仍召回到玩家身边。一次性任务结束后默认等待 2 秒自动返岗，“前往”指令会持续待命。配置见[住宅管理与出击](P2_ARCHITECTURE.md#8-住宅管理与出击)。

- 长按以原指针为中心，靠边内移，按相对位移均分可选扇区。世界照常运行，瞄准保留原屏幕位置。松开有效选择立即执行并记忆，前往使用按下时的世界落点，到点驻守。召回与飞行各自使用自身目标。短按优先执行鼠标命中且高亮的有效交互，否则执行记忆指令，初始为前往。临时交互不覆盖记忆。只有主动技能进入轮盘。
- 无破解仍可压杆、吸附金币、搬指定掉落。Yui 单独靠近挑战箱可读说明，离开关闭。派往可刷新箱后，仅显示 Yui 确认气泡，附原挑战名称与内容。确认和取消读取 InputMap，按键释放后接受新输入。取消、换房或目标失效不消耗次数。成功后留在箱边，再次确认才远程开战。挑战抽取与奖励流程见 [挑战房规范](CHALLENGE_ROOM_SYSTEM.md)。
- 飞行只在地面根节点同步移动，姿势、升降与摆动由视觉节点实现。同父级同 Z 时临时让 Yui 先绘制，落地或中断恢复。可越过坑洞和获准物体，墙、门和空气墙仍阻挡。到期悬空正常坠落，落点可破坏家具按落地逻辑处理。配置见 [飞行通行与落地](P2_ARCHITECTURE.md#飞行通行与落地)。
- 无外部 AI 时诱饵在本房选择尽量覆盖敌人的合法位置。外部 AI 可提交位置及治疗圈离岗决策，本地复核实例、房间、时效和权限。换房只清理投影，召回提前结算分支效果。治疗圈接近阶段暂时保留已有任务，任务结束后复核血量。开圈后 Yui 按自身 FollowSpeed 持续跟随玩家 10 秒，回血超过阈值也继续跟随。明确任务仍优先。治疗圈以 Yui 为中心随她移动，离圈错过的治疗不补发。外部 AI 离岗决策和最终优先级待确认。复活始终优先。
- Yui 的伤害按玩家击杀结算掉落、经验、精英星星和清场，明确要求玩家亲自操作的挑战单独判定。新增效果使用可选场景和独立处理器，缺少表现资源不得阻断玩法。

## 4. 建议实施顺序与验收

1. 先改存档与住宅交易。用 [养成探针](scripts/tests/P2ProgressProbe.cs) 替换旧的一槽、2/4 扩槽、免费跨分支断言。验证旧档迁移两次、余额不足、重复购买、不同方案形态、切档和重新启动。
2. 接入装备槽与 HUD。逐行验证上表，覆盖已装备永久槽右移、局内扩满、回家重置、无 Yui、调试中途解锁。验证不可用槽隐藏且无法选中。
3. 更新目录与处理器。用 [技能探针](scripts/tests/P2SkillProbe.cs) 更新旧手动治疗、挡伤与嘲讽用例。覆盖阈值两侧、连续致命伤、进出治疗圈、连续受击、诱饵自然结束和中断、投掷竞争及反制窗口。
4. 回归 [宝箱](scripts/tests/P2ChestProbe.cs)、[拉杆房](scripts/tests/P2LeverRoomProbe.cs) 与 [任务](scripts/tests/P2TaskProbe.cs)。覆盖不同父级变换、同模板重复实例、目标卸载、跨房取消、救援冷却和外部决策迟到。最后验证弃局、阵亡与通关均只结算一次。

在项目根目录运行 [隔离测试脚本](scripts/tests/RunP2Checks.ps1)。第一条验证养成、装备槽和重启读档，八格渲染结果保存到 `.godot/p2-check/equipment.png`，第二条验证任务与技能。养成探针已更新，技能探针仍含旧战斗设计断言，更新前不能据此宣布新版完成。

```powershell
./scripts/tests/RunP2Checks.ps1 -Rendered -Progress
./scripts/tests/RunP2Checks.ps1 -Rendered
```
