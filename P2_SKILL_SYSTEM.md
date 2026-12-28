# Yui 技能系统实施规范

> 动画 ID、播放入口、动作需求与制作进度统一维护在 [Yui Spine 动画清单](P2_SPINE_ANIMATIONS.md)。本文保留技能触发和效果结算规则。

2026-12-17 核对。新版目标以本文为准。当前运行行为以仓库资源、脚本和对应测试为准。[架构文档](P2_ARCHITECTURE.md) 记录接线与表现细节，[早期路线图](P2_AND_GAMEPLAY_ROADMAP.md) 保留设计沿革。当前已接入选档迁移，测试只使用隔离存档。

## 1. 实施清单

**已实施**表示已有对应运行路径，**部分实施**表示仍有明确差距，**尚未实施**表示尚缺新版能力，**暂缓**表示等待前置系统或设计确认。状态按功能分别记录，已有测试通过不代表新版整体验收。

| 能力 | 状态 | 仓库现状与下一步 |
| --- | --- | --- |
| 技能目录 | 已实施 | [共享目录 Progression.Skills](resources/companions/Progression.tres) 包含生命恢复、护盾、诱饵、破解、飞行支援和投掷支援六项。旧挡伤已移除 |
| 星星、住宅与方案 | 已实施 | 分支独立定价，购买后仅当前方案选用。其他方案可免费选用已购形态，基础形态可切回 |
| 三个常开技能槽 | 已实施 | 住宅、独立场景和正式出击均为三槽，新档全空 |
| 玩家永久装备槽 | 已实施 | 按 1、3、5 个基础技能解锁，已接入库存、快捷键、滚轮、HUD 和跨场景快照 |
| 轮盘、目标交互 | 已实施 | [指令控制器](scripts/companions/P2CommandController.cs) 处理短按和轮盘，[挑战确认](scripts/companions/P2CommandController.Challenge.cs) 独立处理刷新与远程开始 |
| 生命恢复、复活、持续治疗圈 | 已实施 | 三种形态只自动触发。复活每局一次。治疗圈在自由行动时跟随玩家，在待命时原地开启 |
| 护盾 | 已实施 | 自动单次盾、未受击到期、免疫窗口、电击减速、近战反震 |
| 诱饵 | 已实施 | [P2DecoySkillHandler](scripts/companions/P2DecoySkillHandler.cs) 自主选点后化为全息投影吸引敌人，闪光和爆炸分支在预警结束时结算，玩家指令可缩短预警 |
| 破解、刷新挑战、地图破解 | 已实施 | [Intrusion](scripts/companions/P2IntrusionSkillHandler.cs) 保留代开宝箱，两个分支分别授权刷新挑战和破解治疗房面板 |
| 飞行基础与坠落救援 | 已实施 | [飞行会话](scripts/companions/P2FlightSkillHandler.cs) 与 [落地处理](scripts/companions/P2FlightLanding.cs) 已接入。救援分支已独立定价 |
| 投掷支援与两个分支 | 已实施 | [投掷支援](scripts/companions/P2ThrowSkillHandler.cs) 轮流使用可用武器，分支一只在投掷反制窗口起手，分支二改由玩家拾起并投出 Yui |
| 飞行分支二 | 暂缓 | 效果待定，暂不出售 |

## 2. 养成、存档与装备槽

- 新档三个 Yui 技能槽全部开放，初始均为空。同一方案内技能不重复。首次出击结束后开放购买，放弃也算。每击败一名符合条件的精英记一星，出击结束入账。调试发星沿用当前档，调试版保留首次出击前购买入口。
- 基础技能和每个分支分别付费，分支要求已购基础技能。已购形态含基础形态，在家免费切换。购买全方案共享，各方案分别保存装配顺序和选中的形态。出击锁定当前方案，调试换装例外。卸装不退款，不撤销永久槽。
- [技能定义](scripts/companions/P2SupportSkillDefinition.cs) 的 UnlockPrice 配置基础价，Branches 保存该技能的分支，[P2SkillBranch](scripts/companions/P2SkillBranch.cs) 的 Price 配置各分支价格，初值沿用该技能原强化价。OverrideHandler 可替换处理器。购买按技能 ID 和分支 ID 联合识别，装配时复制技能及所选处理器，副本不携带分支列表。
- 在 Godot 中展开 `AI_Executor → Progression → Skills`，也可直接打开 [技能资源目录](resources/companions/skills/)。单纯调整数值的分支内嵌于各技能的 `Branches`，可分别配置冷却、范围和强度倍率。替换行为的分支使用 [独立资源](resources/companions/skills/branches/)，由所属技能引用，无需在 P2 场景增加节点。
- [治疗](resources/companions/skills/Heal.tres) 的 `boost` 和 `quick` 分别对应复活和持续治疗圈，[破解](resources/companions/skills/Intrusion.tres) 的 `boost` 和 `map` 分别对应刷新挑战和地图破解，[飞行支援](resources/companions/skills/Flight.tres) 的 `rescue` 对应坠落救援。保留既有 ID 以兼容已有存档。
- 正式选档时对 Companion.version 低于 2 的档案迁移一次，浏览列表不写盘。保留未花星星、出击资格与其他存档数据，清空旧 Yui 技能、分支和方案装配，不退已花星星。写盘成功后记录新版标识。新档与已迁移档重载不得再次清空。三个常开槽同时覆盖独立场景执行器、正式档和管理界面。
- 对 v2 存档，[选档迁移](scripts/companions/P2Progress.cs)只移除旧挡伤 `support_guard` 的购买记录、分支和各方案中的形态与装配。已购基础技能退 2 星，已购的 `boost`、`quick` 各退 4 星，最多退 10 星。多套方案共用一次退款，只有残留装配或分支时不退星。已获得的永久装备槽保留，后续解锁按清理后的基础技能数计算。清理与退款一同写入，失败时保留原档以便重试。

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
| 生命恢复 · 自动 · 60 秒 | 生命低于 1/4 时恢复 30 点 | 替代常规治疗。致命伤时最高优先级赶到玩家处，恢复最大生命的一半，每局一次，眩晕和任务不阻断 | 低于 1/3 时生成以 Yui 为中心的治疗区，自由时跟随、待命时原地开启，持续 10 秒，圈内每秒恢复 6 点。超过阈值仍持续，离圈停止受益 |
| 护盾 · 自动 · 45 秒 | 敌人接近时给予单次免伤盾，未受击持续 10 秒。首次受击后 1 秒内连续伤害均无效，沿用现有免伤盾表现 | 持盾期间每秒对周围敌人造成 10 点电击伤害并减速 30%，未受击时限降为 5 秒 | 持盾时近战攻击玩家的敌人眩晕 3 秒，未受击时限降为 5 秒 |
| 诱饵 · 自主 · 见技能资源 | Yui 化为玩家全息投影，吸引附近允许转移目标的敌人 8 秒，期间免眩晕 | 青白预警后闪光，附近敌人眩晕 3 秒 | 橙红预警后原地爆炸，造成范围伤害及击退 |
| 破解 · 目标交互 · 0 秒 | 装备后可代开允许交互的未锁宝箱 | 开战前可刷新兼容挑战配置，每箱成功一次，保留奖励池 | 地图破解，操作治疗房的控制面板，揭示本层完整地图，包含隐藏房 |
| 飞行支援 · 主动 · 10 秒 | 接近玩家后携带飞行 5 秒，玩家控制移动 | 坠落时自动接住，持续 5 秒，和主动飞行共用冷却 | 待定 |
| 投掷支援 · 15 秒 | 自动轮流使用非手持、冷却完毕的投掷武器，优先保护玩家。共享道具冷却，不动一次性家具 | 仅在投掷反制窗口内锁定敌人。窗口关闭后仍向原目标投出，实际命中决定能否反制 | 替代自动投掷。空闲、前往途中或到点待命时均可拾起 Yui。直接放下或投掷后眩晕结束时继续原指令 |

正式参数中 [Heal.tres](resources/companions/skills/Heal.tres) 为 30 点、60 秒，[Shield.tres](resources/companions/skills/Shield.tres) 为 60 秒。实测时可以在资源中修改 CooldownSeconds，治疗与护盾战斗回归使用独立副本检查正式冷却。[Taunt.tres](resources/companions/skills/Taunt.tres) 的冷却读取 `CooldownSeconds`，投影默认持续 8 秒。隐藏轮盘入口后仍需在执行层验证触发来源。复活须在死亡结算前裁决，跨房、换层或重装不得重置本局次数。

### Yui 受击与眩晕

- Yui 不扣生命、不挡子弹、不替玩家截停冲刺。有效普通攻击每次计 1 次，伤害大小不影响计数。默认最近 6 秒内累计 3 次，最后一次 `hit` 和击退回正结束后进入 3 秒 `stun`。屏幕不显示累计次数，只有眩晕期间出现环绕星星。
- 在 [P2 场景](scenes/actors/characters/P2.tscn) 的 `CombatReaction` 节点调整 `HitsToStun`、`HitWindowSeconds`、`AccumulatedStunDuration`。阈值设为 0 关闭累计眩晕。换房、复活救援和直接眩晕清空计数。普通受击、眩晕及其后的 `HitInvincibilityDuration`（默认 0.5 秒）不重复计数。友方、诱饵、投掷落地与飞行脱手的专用表现不累计。
- 击退按招式的方向、距离和时长结算，距离乘 `KnockbackMultiplier`（默认 1.5），可用 `MaxKnockbackDistance` 限制单次距离，0 表示不额外封顶。受击区沿路径扫掠 `ObstacleMask` 中的实体，遇墙或房间边界提前结束位移。普通受击期间若击退尚未结束，动画停在最大后仰处，位移结束后回正。
- 眩晕招式命中 Yui 时直接循环播放 `stun`，按招式的眩晕时长恢复。保安盾冲、艺伎闪击和砸地通过 `OnHitStunSeconds` 复用各自的时长配置。分别判定玩家和 Yui 是否命中，玩家闪开时 Yui 仍可能被眩晕。
- 两种状态都暂停移动任务并中断普通支援。眩晕中无法下令、施放普通技能或发起坠落救援。已施加的护盾、已展开的治疗圈与冷却继续按自身时长运行。装备且尚有次数的复活可立即接管，解除眩晕、击退与减速，取消未结算的累计眩晕。投出 Yui 后的落地眩晕和飞行脱手保留各自的专用流程。
- 同一拳冲刺途经和终点共享一次判定。持续区域按自身伤害间隔结算，每次仍需通过受击保护。减速区域可单独降低移动速度，离开或卸载后解除，命中附带的限时减速按原招式计时。不同减速同时存在时取最强。抓取仍只针对玩家。

### 治疗和护盾的施放距离

[玩家支援处理器](scripts/companions/P2PlayerSupportHandler.cs) 共用距离判断。基础治疗、基础盾、电击盾和反震盾各自保留血量、敌情等条件，在各自的 Handler 或 OverrideHandler 中单独配置 `SupportRadius`，默认 320 世界像素。

- `CastRange` 限制最远响应距离。基础治疗为 0（同房不限距离），护盾默认 600。范围内满足技能需求时，若玩家距 Yui 不超过 `SupportRadius`，Yui 就地开始动作。
- 超过施放半径时，自由行动的 Yui 可以接近玩家，进入范围即停下施放。`ApproachSpeed` 控制速度，`StandOff` 只决定接近时瞄准的侧面偏移，偏移最大取施放半径。待命时等玩家走近，等待期间不占用动作或消耗冷却。
- 开始播放 `action` 后锁定此次支援，玩家在同房内走远也不会触发追赶或取消。动作到达 `ActionImpact` 时才结算效果和冷却。换房、卸装、普通受击、眩晕、有效新指令或目标失效会中断。复活走独立的紧急救援流程。

### 护盾实施细节

- [基础护盾](resources/companions/skills/Shield.tres) 只允许自动触发。敌人进入以玩家为中心的警戒范围（AutoDangerRadius，基础盾为 320）时，按[施放距离](#治疗和护盾的施放距离)判断能否支援。默认在动作第 0.5 秒施盾，此时开始计算持续时间、分支脉冲和技能冷却。各分支可独立配置 ApproachSpeed、StandOff 和 ActionImpact。接近或前摇期间被打断、卸装或玩家已获其他护盾时取消，不消耗冷却。共用 [次数盾控制器](scripts/core/effects/ChargeShieldController.cs) 和 ShieldRingEffect，已有同级或更强护盾、正在免疫时不会刷新或消耗冷却。未受击持续 10 秒，分支均为 5 秒。首次受击后保留完整 1 秒免疫，连续命中不延长。玩家离房、卸下或其他来源覆盖时结束当前效果。
- [电击护盾](resources/companions/skills/branches/Shield_Shock.tres) 沿用 boost。自动触发和伤害按脚底坐标判定，椭圆横半径分别由 AutoDangerRadius 和 ShockRadius 配置（当前均为 800），纵半径按 ShockDepthRatio 0.7 缩放为 420。第 1 秒开始每秒对同房间、椭圆内的敌人各造成 10 点区域伤害。命中减速 30%，持续一个脉冲间隔，重复命中刷新。电弧由 [ShieldDischarge](resources/effects/ShieldDischarge.tscn) 复用 lightning_beam 着色器，空范围不放电，每个范围内的敌人各一条连线。放电椭圆以玩家视觉锚点为中心，横半径取放电时的护盾半宽，纵半径按 OriginDepthRatio（默认 0.5）缩放。每帧从椭圆上距敌人视觉锚点最近的点连至该锚点，敌人离开范围或死亡时停止绘制。
- [反震护盾](resources/companions/skills/branches/Shield_Counter.tres) 沿用 quick。近战攻击在伤害分发时标记为 MeleeContact，护盾格挡后对真实攻击者施加 3 秒眩晕，遵守眩晕免疫。子弹、光束和区域伤害不会触发反震。未格挡的近战仍按 DirectAttack 结算。两个分支各需 4 星，保留已有购买和预设。

### 诱饵实施细节

- 15 个普通敌人场景开启 AllowDistraction，精英、Boss 和 F 系列 Boss 部件保持关闭。IsBoss 或 GrantsCompanionStar 为真时，即使误开权限也不会接收诱饵。选招、移动和瞄准使用 CombatTarget 与 AimPosition，已锁定的攻击保留快照，伤害仍按实际接触结算。
- MoveAttack 的实时追踪以敌人实体形状与诱饵受击区接触为停止条件。保持攻击计时与命中窗口，不给投影添加实体碰撞；解除诱饵后继续追踪实际玩家。

- 基础诱饵与两个分支均只自动触发，CastRange 为 0（仅同房）。同房存在至少一个可转移敌人且距 Yui 在 TriggerRadius（1200）内时自动施放；按 SampleSpacing（200）在房间网格中只统计敌人 Radius（900）范围内的候选点，优先覆盖更多敌人，同分选离 Yui 最近的可达点。
- 沿用治疗接近与 action 前摇。以玩家实际形状和变换扫掠实体，按 GroundProbeSpacing（40）检查房间边界与无支撑坑洞。直线受阻时在路径中点两侧以 SampleSpacing 为步长，最多各尝试 DetourRings（4）个单转折绕行点，失败再试下一候选。设为 0 则只走直线。
- 每步移动前复核实际移动段，前摇期间持续复核落点与可吸引目标。ActionImpact 生效帧再次检查实际落点，成功吸引敌人才开始冷却。选点失败、路径阻塞或目标全部离开时，等待 RetrySeconds（0.5 秒）后重新参与自动检测。换房、玩家指令和卸装仍沿用原有中断流程。
- 诱饵战斗回归直接装配正式目录中的基础技能及分支，按当前资源的冷却、持续时间、眩晕及特效覆盖值验证结算，不另设测试参数。
- 施放后 Yui 定身，隐藏整个 `VisualGroup`（含主骨架、手持物与描边），保留影子和 HitArea，挂载 [YuiHologram](resources/effects/YuiHologram.tscn) 并朝最近敌人翻转；投影期间免眩晕，敌方攻击只触发受击表现，进入半径的敌人会被补入吸引列表，敌人死亡、目标改变或离开房间时释放。基础诱饵没有预警，收到有效指令立即结束。
- 两个分支在 Override Handler 的 Warning 分组中独立配置预警。自然结束前 `NaturalWarningSeconds`（2.5 秒）开始加速闪烁，计入 `Duration`。8 秒投影从第 5.5 秒开始预警，第 8 秒原地结算一次。
- 首条有效玩家指令立即切换到急促闪烁。取原截止时间和指令时间加 `CommandWarningSeconds`（0.5 秒）中更早的一项。第 3 秒下令在第 3.5 秒结算，第 7.6 秒下令仍在第 8 秒结算。两个时长均可设为 0，分别关闭自然预警或取消指令等待。
- 等待期间 Yui 保持伪装、定身、吸引和免眩晕。新的有效指令只替换待执行动作，倒计时和明暗节奏不重置。召回、移动、驻守和交互可立即显示目标，结算后才开始执行和计算任务耗时。手动飞行在执行时复核，等待期间不启动飞行或消耗冷却。
- 自动坠落救援与复活立即接管。换房、卸装、实例失效或玩家倒地、死亡、坠落时同样清理投影和待执行指令，不结算分支效果。见[指令与结算回归](scripts/tests/P2SkillProbe.cs)和[救援回归](scripts/tests/P2DecoyRescueProbe.cs)。
- 投影根节点可实现 `IDecoyWarning`，技能时钟负责倒计时和结算。两个分支通过 Hologram 的 Property Overrides 设置 `WarningColor`，闪光为亮青白，爆炸为亮橙红。投影上的 `WarningStartHz`、`WarningEndHz` 控制自然节奏，`UrgentStartHz`、`UrgentEndHz` 控制指令节奏。受击时暂时降低预警着色，保留红蓝重影。
- [Yui 投影控制器](scripts/fx/YuiHologram.cs)负责诱饵骨架、待机动作与技能预警。施放成功时立即开始吸引敌人，亮线用 `RevealSeconds`（默认 0.3 秒）从脚扫到头。稳定后保持原有蓝青色、描边与 47% 不透明度。受击时全身闪断，红蓝重影分离后收拢。单次 `HitSeconds` 默认 0.22 秒，两次开始至少相隔 `HitInterval`（默认 0.35 秒），期间的命中不重播也不排队。生成与受击可同时播放。
- Yui 与 [ReplicaCore](CORE_DELIVERY.md#replicacore) 共用[全息参数资源](resources/effects/HologramProfile.tres)及[合成逻辑](scripts/fx/HologramVisualEffect.cs)。扫描线与着色由 `Surface` 材质配置，每个实例独立复制 `Composite` 材质控制扫描进度、红蓝分离与预警。分支仍可在入树前通过 Property Overrides 覆盖扫描范围、重影偏移、时间和预警颜色，修改不影响其他投影。ReplicaCore 的电量、实体碰撞和退场残影不参与诱饵逻辑。
- 运行 `./scripts/tests/RunReplicaCoreChecks.ps1 -Visual -Rendered` 对照 Yui、玩家原件、持械分身及不同型号敌人的表现。运行 `./scripts/tests/RunP2Checks.ps1` 检查诱饵受击、吸引与独立技能时序。
- 投影场景根可实现 `IDecoyHitFeedback`。同伴 `SkillHitArea` 常驻第 23 层 `PassThroughFeedback`，投影期间仅响应干扰，不受击退、减速或眩晕。敌方攻击按真实命中区域、攻击生效帧和同房条件通知，不吸收子弹、截断光束或触发伤害事件。玩家攻击和无伤害的预警不触发。衍生攻击在入树前通过 `IAttackerProvider` 传递实际攻击者。详见[正式场景回归](scripts/tests/P2HologramProbe.cs)。
- 在分支 Override Handler 的 Hologram 和 End Effects 中分别配置 EffectSpawnConfig。每项的 Scene 使用 Node2D 根，Property Overrides 仅在该实例入树前应用。根属性直接填属性名（如 Damage），子节点用相对路径加属性名（如 InkBlast/Duration）。Effect Offset 相对投影原点，结束特效自行回收。实现 IAttackerProvider 的根节点收到玩家作为攻击者。更换场景时同步核对属性名、类型与目标阵营。闪光眩晕独立于视觉，结束场景不依赖伤害或眩晕数值。
- [闪光诱饵](resources/companions/skills/branches/Decoy_Flash.tres) 结算时在投影原点播放 [Flash_A](resources/effects/Flash_A.tscn)，对 `FlashRadius` 内同房敌人施加 `StunSeconds` 秒眩晕，遵守 Stun 免疫并沿用 yui_decoy_stun 刷新。[爆炸诱饵](resources/companions/skills/branches/Decoy_Explode.tres) 复用 BoomDmgEffect 伤害与击退，数值和目标阵营由分支的 End Effects 配置，并生成 BoomB 视觉。旧存档的 boost/quick 分支记录不再匹配 flash/explode。

### 生命恢复实施细节

- [基础治疗](scripts/companions/P2HealSkillHandler.cs) 在生命严格低于 1/4 时触发。通过 Heal.tres 的 Handler 配置[施放距离](#治疗和护盾的施放距离)。默认在 action 第 0.5 秒回血、显示特效并开始冷却。按实际回复量统计，保留装备增幅。赶路、执行专用任务或飞行时等待，施法被打断、换房、卸装、玩家回满或死亡时取消，不消耗冷却。普通治疗不提供免死或倒地保护。
- 三种形态均拒绝轮盘、手动请求和外部直接施放。沿用已有购买标识，原 `boost` 对应复活，原 `quick` 对应持续治疗圈。
- [通用治疗粒子](scripts/fx/HealingParticles.cs) 可直接实例化到任意 Node2D 或 Marker2D 下，继承挂点变换。颜色、大小、数量和上浮参数在特效场景根节点调整。单次播放结束自动释放，循环特效由调用方释放或随父节点卸载。
- 基础治疗与复活场景的 HealEffect 引用 [HealingBurst](resources/effects/HealingBurst.tscn)，每次圈内实际回血的 TickEffect 引用 [HealingTick](resources/effects/HealingTick.tscn)。FieldEffect 引用 [HealingArea](resources/effects/HealingArea.tscn)，生成前通过 IRadiusEffect 传入技能半径。清空对应引用只关闭该项表现。
- 持续治疗圈和探灯共用[手绘描边](scripts/fx/InkProjection.cs)。在 `HealingArea.tscn` 根节点的 `Ink` 分组独立调节治疗圈。`FrameIrregularity` 非零时只控制线条起伏和笔压，设为 0 恢复平滑。`RingWidth` 和 `SideWidth` 分别控制绿环与光锥的线宽，`CornerBreak` 控制断笔长度，`Retrace` 控制回锋粗细。治疗范围仍由技能的椭圆决定。
- `HealingArea.tscn` 默认开启 `RandomizeStrokeSeed`。每次施放在 `StrokeSeed` 基础上随机偏移一次，移动、起降和逐秒回血沿用本次笔触。编辑器预览或关闭随机时只使用固定种子。
- 地面绿环使用绝对 Z 1，光锥和独立的粒子层使用绝对 Z 3。高度变化时同步更新两层描边，稳定悬停时仅重绘粒子，笔触和微闪由独立材质驱动。在 `Projection Motion` 中调节换帧间隔、笔触幅度、微闪频率和强度。把 `StrokeMotionPixels` 与 `FlickerStrength` 分别设为 0 可关闭对应动画。运行[双圈预览](scenes/tests/ProjectionMotionPreview.tscn) 可分别切换两项效果。
- 运行 `scripts/tests/RunP2Checks.ps1 -Healing -Rendered` 可在 `.godot/p2-check/` 查看场景配置 `healing-projection.png`、低起伏 `healing-low.png` 和平滑 `healing-plain.png`。
- 玩家在免伤、合并结算后和生命通知前裁决致命伤。优先按挂载顺序尝试自身的复活效果，全部不可用时才请求同房绑定的 Yui。首个成功的来源立即消耗一次机会。自身效果当帧回血，Yui 救援延迟回血。没有可用来源才进入正常死亡流程。
- [通用复活场景](resources/effects/RevivalEffect.tscn) 的 HealthRatio 按触发时最大生命计算，四舍五入且至少恢复 1 点。每个 EffectId 每局一次，消耗记录存在 RunSession，独立场景随玩家实例保存。新增独立来源时继承此场景并设置独立、稳定的 EffectId。重复实例、换层和重装共用同一来源的次数。
- [濒死守护](scenes/builds/normal/NormalDeathDefyEffect.tscn) 覆盖 HealthRatio 为 1，取消原有冷却与额外无敌。[Yui 复活分支](resources/companions/skills/branches/Heal_Revive.tres) 通过 RevivalScene 引用默认比例 0.5 的场景。救援时 Yui 立即退出普通受击或眩晕状态，并结束飞行。已到达且允许支援的待命点保留，其余任务取消。以 ApproachSpeed（2400 世界像素/秒）播放 move 接近，停在玩家侧面 StandOff（320 世界像素）处。action 播放到 ActionImpact（0.5 秒）且倒地达到最短时间后结算。
- [Downed](scripts/actors/heroes/states/PlayerDownedState.cs) 期间玩家 HP 为 0、IsDowned 为真、IsDeadOrDying 为假。倒地复用 death 动画，屏蔽操作、普通治疗与伤害。玩家端保存已确认的恢复量，最短倒地 MinimumSeconds 为 1 秒。卸装、同伴卸载或换房时由玩家端保底结算，救援停止推进时 RescueTimeout（3 秒）兜底。起身回 Idle，默认提供 RecoveryProtection（1 秒）受击保护。未挂载 Downed 的旧玩家场景沿用立即复活。
- [治疗圈](scripts/companions/P2HealingFieldHandler.cs) 在 [Heal_Field.tres](resources/companions/skills/branches/Heal_Field.tres) 的 OverrideHandler 调整。自由时接近到 ArrivalDistance（65）后开圈。待命时玩家进入有效椭圆即可开圈。开圈判定和每次治疗共用水平半径 Radius（400）与垂直半径 Radius × DepthRatio（400 × 0.7 = 280）。生成时开始冷却，第 1 至 10 秒各判定一次，生效期间禁止重复开圈。
- HoverHeight 为世界像素高度（500），LiftSeconds 控制升降时间（各 0.35 秒）。VisualElevation2D 抬升 Yui 的 `VisualGroup`，影子原地缩小，根节点保持地面跟随。IProjectedArea 接收实时高度和纵深比例。飞行支援接管前恢复原姿态，飞行结束后仍在生效的治疗圈重新升起。切房、卸装、玩家死亡或实例卸载时回收并还原姿态。

### 投掷支援实施细节

- 三种形态均在成功出手后进入技能冷却，由 `Throw.tres` 的 `CooldownSeconds` 配置，默认 15 秒。切换武器或提前恢复武器冷却不会缩短技能冷却。
- [基础形态](resources/companions/skills/Throw.tres) 3 星，[反制投掷](resources/companions/skills/branches/Throw_Counter.tres) 5 星。两者仅自动发动。处理器的 `EvaluateLast` 让其他自动技能先判定，Yui 空闲且无需跟随治疗时才会投掷。一次动作只投一件。
- 从上次成功出手的下一格循环查找已开放的武器槽。跳过手持、待切换、预留、冷却中和非投掷武器。射程读取道具和玩家构筑。对当前武器，`Priority` 默认选同房间内离玩家最近、可对齐且在射程内的敌人，也可配置为离 Yui 最近。没有可达目标才检查下一件武器。
- Yui 沿世界纵轴短移，`MaxAlignmentDistance` 默认 300，`ApproachSpeed` 默认 2400。和诱饵共用 [地面与碰撞检查](scripts/companions/P2SupportPath.cs)，`GroundProbeSpacing` 默认 40。抬手时面向原目标并在搬运挂点显示武器，缺少挂点仍可出手。`ActionImpact` 默认 0.2 秒，抬手后允许目标偏离本行 `RowTolerance` 默认 40。超出射程或行差、原目标失效、原栈移位或被选中、普通受击、眩晕、换房、卸装均取消，不消耗冷却或替换目标。
- 分支一的 `CounterOnly` 只在选择目标时查询敌人当前攻击接受的伤害来源和阶段。窗口关闭不取消本次动作。武器命中后仍走原有受伤打断流程，不提前结算反制。
- [发射器](scripts/items/ThrowWeaponLauncher.cs) 从 Yui 所在行水平发出一次性副本，玩家保留伤害归属。抛物线武器按目标横坐标落地，即时特效沿用原航程。仅成功出手才开始原武器栈的冷却，回旋镖回收时也只清除该栈的冷却。

#### 分支二 · 投掷 Yui

- [分支资源](resources/companions/skills/branches/Throw_Thrown.tres) 的 ID 为 `thrown`，价格 5 星。装备后替代自动投掷，沿用玩家的拾取、投掷、放下操作。玩家须与自己的 Yui 同房，家具槽空闲，技能冷却结束。
- 近身拾取时，Yui 和可拾取物品按到玩家的世界距离比较，高亮与拾取使用相同规则，同距优先普通物品。玩家与 Yui 之间的墙体阻挡拾取，普通家具和敌人不阻挡。隔空抓取优先使用有效瞄准目标，不扩大 Yui 的拾取范围。
- Yui 自由行动、执行派遣的 `MoveTo` 或执行允许原地支援的“前往”指令（途中及到点待命）时均可被拾取。压杆、搬运、挑战专用的强制驻留和技能占用仍禁止拾取。预览、拾取失败和拾起其他物品不影响原指令。
- 拾起 Yui 时，[任务控制器](scripts/companions/P2TaskController.cs) 将原移动任务挂起，保留任务编号、房间和目标点。直接放下后立即继续，投掷后先在落点眩晕，恢复行动后再返回。行走超时从恢复行动时重新计算。“前往”到点后继续待命，单次 `MoveTo` 到点后完成。已取消、换房或房间卸载的任务不恢复。
- 可拾取时高亮场上的 P2，颜色由分支处理器的 `PickupColor` 控制，默认白色。离开范围或拾起后恢复原描边。[手持物品](resources/items/Furniture_Yui.tres) 开启 `HoldInheritsAnchorFacing`，由玩家的骨骼挂点带动左右翻转。飞行、回弹和落地眩晕期间，Yui 始终面朝出手时的投掷方向，玩家中途转身不会影响她的朝向。
- [支援会话](scripts/companions/P2ThrownSkillHandler.cs) 隐藏原 P2，暂停跟随、支援和指令，绑定临时家具栈。直接放下立即恢复，不眩晕、不计冷却。卸装、换房、死亡或清场时释放绑定，保留原同伴实例。前摇期间绑定失效不会投出替代品。
- [投掷实体](scenes/items/Furniture_Yui.tscn) 使用[小型家具配置](resources/items/Furniture_Yui.tres)，出手后撞敌或撞墙回弹，回弹结束或投空落地时恢复原 P2 并进入 `Stun`。分支的 `LandingStunDuration` 默认 2 秒。[手持场景](resources/effects/Furniture_Yui_Hold.tscn) 播放 `struggle`，飞行循环播放 `thrown`，飞行动画缺失时使用前倾的 `move`。
- [回归测试](scripts/tests/P2ThrownProbe.cs) 覆盖拾取优先级、持有与放下、冷却、换房、投掷取消、撞击、投空和卸载。

抓取点、表情和循环动作要求见 [被抓取时的挣扎](P2_SPINE_ANIMATIONS.md#被抓取时的挣扎)。

### 地图破解

- [地图破解](resources/companions/skills/branches/Intrusion_Map.tres) 取代原计划的警报分支，单独购买需 3 星。与刷新挑战二选一，均保留基础代开。无需打开轮盘，指向同房的[控制面板](scenes/environments/FloorMapConsole.tscn)短按同伴指令键。
- Yui 飞到面板的 `ActionPoint` 后停留，右上角小地图放大至屏幕中央，隐藏地图内容，在液晶屏垂直正中央显示分段进度条和百分比。面板的 `HackSeconds` 默认 3 秒，包含放大过程，赶路不计时。召回、改派、普通受击、眩晕、换房、卸下该分支或目标失效都会结束操作，恢复已知地图并缩回，再次下令从零开始。
- [GridMinimap.tscn](scenes/ui/hud/GridMinimap.tscn) 的 Map Hacking 组配置进度格数（默认 20）和满格停留时间（默认 0.2 秒）。居中时地图最多占视口宽高的 72%。
- 破解成功后 Yui 立即恢复自由跟随。地图保持放大，满格停留结束后恢复已知房间。扫描线用 1 秒从上向下扫过地图，经过的未知房间各用 0.24 秒淡入。最后一排显现后完整地图停留 1.5 秒，放大和缩回各 0.2 秒。小地图继续显示本层全部房型、图标、墙段和通道，包括隐藏房。保留实际探索颜色和入口条件。同层其他面板共享结果，换层重置。装配和显示职责见[楼层规范](HOTEL_FLOOR_SYSTEM.md)。

### 前往后的自动支援

轮盘或短按下达“前往”，到达待命点后才开放原地支援。每次动作结束仍保留原任务，沿用已装备技能的触发条件、判定顺序和冷却。只要满足条件，Yui 可以连续支援，无需玩家重复下令。

| 技能 | 到达后的行为 |
| --- | --- |
| 诱饵及分支 | 以 Yui 当前站位为投影中心。至少一个可吸引敌人同时处于触发范围和吸引范围内才起手，不再搜索其他落点 |
| 投掷支援与反制投掷 | 只选择射程内、行差不超过 `RowTolerance` 的目标，不移动对齐。反制分支仍只在反制窗口内起手 |
| 投掷 Yui | 可直接拾起待命中的 Yui。放下或落地眩晕结束后，她会回到原目标点继续待命 |
| 普通治疗、护盾及其分支 | 玩家进入各自的施放范围，且满足低血或遇敌条件时原地施放。起手后玩家离开范围仍完成本次支援 |
| 持续治疗圈 | 玩家低于 1/3 生命且进入有效椭圆时原地开圈，Yui 留在待命点。离圈时计时继续，回圈后只恢复剩余治疗 |
| 复活、自动坠落救援 | 可临时离开待命点。救援结束且原任务和房间仍有效时返回，玩家新指令、手动飞行或换房取消返回 |

待命不会主动开箱、拉杆、搬运或追逐金币。被动金币吸附保持有效。脚本专用待命默认不开放自动支援。回归覆盖[原地待命](scripts/tests/P2StandbyProbe.cs)、[同行投掷](scripts/tests/P2ThrowProbe.cs)和[救援后归位](scripts/tests/P2StandbyRescueProbe.cs)。

### 行为与权限

- 住宅进入场景、选档或保存并关闭管理面板时装配当前方案，技能试用不开始出击。驻点允许使用同伴指令和技能。选择“召回”会中断当前任务或飞行，直接返回本房间的驻点。非驻点房间仍召回到玩家身边。一次性任务结束后默认等待 2 秒自动返岗，“前往”指令会持续待命。配置见[住宅管理与出击](P2_ARCHITECTURE.md#8-住宅管理与出击)。

- 长按以原指针为中心，靠边内移，按相对位移均分可选扇区。世界照常运行，瞄准保留原屏幕位置。松开有效选择立即执行并记忆，前往使用按下时的世界落点，到点驻守。召回与飞行各自使用自身目标。短按优先执行鼠标命中且高亮的有效交互，否则执行记忆指令，初始为前往。临时交互不覆盖记忆。只有主动技能进入轮盘。
- 无破解仍可压杆、吸附金币、搬指定掉落。Yui 单独靠近挑战箱可读说明，离开关闭。派往可刷新箱后，仅显示 Yui 确认气泡，附原挑战名称与内容。确认和取消读取 InputMap，按键释放后接受新输入。取消、换房或目标失效不消耗次数。成功后留在箱边，再次确认才远程开战。挑战抽取与奖励流程见 [挑战房规范](CHALLENGE_ROOM_SYSTEM.md)。
- 飞行只在地面根节点同步移动，姿势、升降与摆动由视觉节点实现。同父级同 Z 时临时让 Yui 先绘制，落地或中断恢复。可越过坑洞和获准物体，墙、门和空气墙仍阻挡。到期悬空正常坠落，落点可破坏家具按落地逻辑处理。配置见 [飞行通行与落地](P2_ARCHITECTURE.md#飞行通行与落地)。
- 无外部 AI 时诱饵在本房选择尽量覆盖敌人的合法位置。外部 AI 可提交位置及治疗圈离岗决策，本地复核实例、房间、时效和权限。换房只清理投影，召回会使分支进入急促预警。自由行动时，Yui 开圈后按自身 FollowSpeed 持续跟随玩家 10 秒，回血超过阈值也继续跟随。玩家任务优先，前往到点后只允许原地支援。治疗圈以 Yui 为中心随她移动，离圈错过的治疗不补发。外部 AI 离岗决策和最终优先级待确认。复活始终优先。
- Yui 的伤害按玩家击杀结算掉落、经验、精英星星和清场，明确要求玩家亲自操作的挑战单独判定。新增效果使用可选场景和独立处理器，缺少表现资源不得阻断玩法。

## 4. 建议实施顺序与验收

1. 先改存档与住宅交易。用 [养成探针](scripts/tests/P2ProgressProbe.cs) 替换旧的一槽、2/4 扩槽、免费跨分支断言。验证旧档迁移两次、余额不足、重复购买、不同方案形态、切档和重新启动。
2. 接入装备槽与 HUD。逐行验证上表，覆盖已装备永久槽右移、局内扩满、回家重置、无 Yui、调试中途解锁。验证不可用槽隐藏且无法选中。
3. 更新目录与处理器。用 [技能探针](scripts/tests/P2SkillProbe.cs) 验证自动治疗、护盾和诱饵，覆盖阈值两侧、连续致命伤、进出治疗圈、连续受击、诱饵自然结束和中断、手动指令替换、投掷竞争及反制窗口。
4. 回归 [宝箱](scripts/tests/P2ChestProbe.cs)、[拉杆房](scripts/tests/P2LeverRoomProbe.cs) 与 [任务](scripts/tests/P2TaskProbe.cs)。覆盖不同父级变换、同模板重复实例、目标卸载、跨房取消、救援冷却和外部决策迟到。最后验证弃局、阵亡与通关均只结算一次。

在项目根目录运行 [隔离测试脚本](scripts/tests/RunP2Checks.ps1)。第一条验证养成、装备槽和重启读档，八格渲染结果保存到 `.godot/p2-check/equipment.png`。第二条验证任务与技能，包含[投掷竞争、轮换和真实反制](scripts/tests/P2ThrowProbe.cs)及[回旋镖方向和原栈冷却](scripts/tests/P2ThrowEffectProbe.cs)。第三条运行[地图破解专项](scripts/tests/P2MapProbe.cs)，检查治疗房接线、指令权限、中断、同层共享、扫描淡入、隐藏房和换层重置。截图保存在 `.godot/p2-check/` 下的 `map-hacking.png`、`map-scan-start.png`、`map-scan.png` 和 `map-revealed.png`。

```powershell
./scripts/tests/RunP2Checks.ps1 -Rendered -Progress
./scripts/tests/RunP2Checks.ps1 -Rendered
./scripts/tests/RunP2Checks.ps1 -Rendered -MapConsole
```
