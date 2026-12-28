# 卧室核心快递

在 `scenes/levels/A_begin.tscn` 中选中 `CoreParcel`。靠近未打开的快递盒时显示白色描边和交互键。开箱动画开始时关闭盒子描边，重新靠近或换批时保持关闭。玩家在演出期间可移动。核心落地后才能靠近查看说明气泡并交互装配。换核时，旧核心从玩家身上弹回刚腾出的格子，在两个随机落点中选择离原落点更远的一个。开箱和换核都不检测路径或落点上的障碍物。

玩家可以空手离开，不发跳过金币。当前 `DefaultBuildClass` 为 `Normal`，空手时仍有通用升级卡。住宅开启了 `HideExperienceUntilCore`，首次装配时经验条从左侧弹入，换核不重播。其他场景可以单独选择是否隐藏。

## 新增或替换核心

1. 在 `resources/builds/buildcore/` 新建 `BuildCoreDefinition`。填写唯一的 `CoreId`、名称、说明、`BuildClass` 与可抽取卡牌的 `AllowedEffectClasses`。
2. 将继承 `ActorEffect` 的场景赋给 `CoreEffectScene`。在效果自己的 `OnRemoved` 中撤销它添加的属性、监听和临时物体。预览中的核心关闭 `Equippable`，通过 `LockedReason` 自定义提示。
3. 将以 `Node2D` 为根的外观场景赋给 `OrbScene`。可参考 `scenes/builds/orbs/`，底层使用 `shaders/materials/` 中的动态材质，上层使用 `assets/builds/parcel/` 中的中心透明 PNG 外壳。当前外壳原图为 1024 × 1024，在 `Shell` 上缩放至 256 × 256。将同一张 PNG 赋给 `Icon` 供出击记录使用。缺少场景时依次使用 `Icon` 和箱子的 `FallbackIcon`。需要独立战斗仪表时通过 `BuildSelectionManager.CoreChanged` 绑定。
4. 加入 `scenes/managers/BuildSelectionManager.tscn` 的 `CorePool`。箱子的 `Choices` 留空时按池顺序展示所有已注册核心，也可拖入池中相同的资源指定子集和顺序。无需修改开箱或拾取代码。

## MachineCore

装配机械核心后，[圆形热量表](scenes/ui/hud/MachineHeatGauge.tscn)复用地面核心的 [PNG 外壳](assets/builds/parcel/Machine.png)。HUD 外壳直径约 60 像素，无投影，读数保持 12 像素。[仪表脚本](scripts/ui/MachineHeatGauge.cs) 从当前角色的 `MachineCoreEffect` 读取热量，按实际 `MaxHeat` 计算百分比。卡牌扩容或减容后，点火和超频阈值随之改变。百分比只影响显示，按热量点数结算的卡牌仍使用原值。

| 热量 | 仪表表现 |
| --- | --- |
| 低于上限 | 显示整数百分比。低热时图案不透明度为 72%，从 60% 热量起逐渐恢复原色，数字保持清晰。液面、波幅和滚动速度随热量比例上升。 |
| 达到上限 | 数字淡出，圆心亮起，火焰越过外壳上缘。降温时从当前动画进度收回。 |
| 超过上限 | 火焰变为红黑色，重新显示百分比，刚越界时至少显示 101%。外壳、火焰与数字同步抖动，降回上限立即归位。 |

在 [BuildCoreHUD](scenes/ui/hud/BuildCoreHUD.tscn) 的 `MachineOffset` 调整仪表相对角色的侧向间距和圆心高度。左侧空间不足时仪表移至右侧。选中 `MachinePanel` 可调整点火和收回时长 `IgnitionSeconds`（默认 0.48 秒）、换色时长 `PaletteSeconds`（默认 0.12 秒）、液面频率范围 `WaveFrequencyHz` 和火焰频率 `FlameFrequencyHz`。波形、火舌和配色由[热量材质](shaders/ui/machine_heat.gdshader)控制。

`LowHeatOpacity` 控制低热图案的不透明度，`ShakePixels` 和 `ShakeFrequencyHz` 控制超频抖动幅度和频率。抖动只移动 `ShakeRoot`，不改变角色跟随锚点。缩放 `Art` 可独立调整外壳和火焰大小，`ValueLabel` 保持原字号。

## ThrowCore

装配投掷核心后，[圆形充能表](scenes/ui/hud/ThrowChargeGauge.tscn)使用地面核心的 [Throw 外壳](assets/builds/parcel/Throw.png)，直径约 60 像素。外壳和[充能扇面](shaders/ui/throw_charge_sector.gdshader)共用 `Art` 图层。方块、家具和等级独立显示。仪表跟随角色，在 [BuildCoreHUD](scenes/ui/hud/BuildCoreHUD.tscn) 的 `ThrowOffset` 调整间距和圆心高度。

- [投掷核心效果](scripts/builds/buildcore/ThrowCoreEffect.cs)负责充能和消耗。[仪表](scripts/ui/ThrowChargeGauge.cs)从正上方逆时针填充扇形，按有效上限等分，已亮扇面的占比为（可用格数 + 当前格的恢复进度）÷ 有效上限。默认一格，堆栈扩容后最多四格。
- 外壳、扇形和[玻璃反光](shaders/ui/throw_glint.gdshader)沿用机械核心的透明度曲线。总进度在 60% 以内时使用 `LowChargeOpacity`（默认 72%），随后平滑变亮，充满时完全不透明。左上椭圆高光与小光点和机械核心共用[高光形状](shaders/ui/core_glint.gdshaderinc)，显示在图标上方、等级下方。
- 中心在 32×32 像素的范围内等比显示 [方块](assets/ui/throw_bar/方块.png)、[方块+](assets/ui/throw_bar/方块+.png) 或 [方块++](assets/ui/throw_bar/方块++.png)。有可用充能时全亮，耗尽后使用 `EmptyBlockOpacity`（默认 50%）。
- 举起家具时，扇面在外沿保持清晰，在圆心以较低强度叠加到[不透明的青灰色底盘](shaders/ui/throw_furniture_plate.gdshader)。上半部较亮，衬托按可见区域等比居中的家具原图。下半部渐变至深青色，显示白色投掷等级。扇面材质的 `plate_tint` 控制圆心着色强度。底盘、家具和等级独立于 `Art`，充能耗尽时也保持清晰。放下后隐藏底盘，恢复当前档位的方块和深色底。
- 选中 `ThrowChargeGauge` 可调整 `FurnitureIconSize`（默认 28×18 像素）和 `FurnitureOutlineWidth`（默认 1 像素）。[图标材质](shaders/ui/throw_furniture.gdshader)保留深色内缘和浅色外缘。
- [家具图标范围](resources/ui/ThrowIconBounds.tres)保存各贴图的可见矩形，避免首次举起时读取整张大图。新增未收录的家具可在首次显示时自动测量。同路径换图后，在该资源的 Inspector 中点击「重新计算家具图标范围」并保存。

## ReplicaCore

第二格为 [投影协议核心](resources/builds/buildcore/ReplicaCore.tres)，通过 [ReplicaOrb](scenes/builds/orbs/ReplicaOrb.tscn) 组合 [投影外壳](assets/builds/parcel/Replica.png) 与 [双分身图案](assets/builds/parcel/ReplicaProjection.png)，由 [投影材质](shaders/materials/Replica.gdshader) 控制扫描亮线和蓝色残影的明暗变化。旧药剂配置不在核心池中。无卡可用两类投影，升级池提供 Normal 通用卡和 20 张 Replica 专属卡。

| 操作 | 结果 |
| --- | --- |
| 短按核心技能键（默认 F） | 空场时松键，在鼠标指向处生成自身投影。B004 可指向自己附身，B006 可部署两具。已有活动投影时收回整组 |
| 倒地标记出现后靠近，按住核心键 | 8 秒内开始，持续 0.8 秒扫描。按下时锁定高亮样本，计时中被打入硬直、闪避、离开范围或松开会中断，原倒计时不重置。扫描优先于召唤和收回 |
| 离开高亮处长按 | 有样本且空场时，长按触发瞬间在鼠标指向处召唤该型号。没有样本不部署。有投影时先收回，再次按键才能部署 |
| 扫描另一个型号 | 只替换保存的唯一样本。当前投影保留原有招式、目标策略和耗电率 |
| 主动收回 | 默认立即退场。装备 A006 时，原实例继续战斗，腾出部署位置，再次按键能部署新投影 |
| 断电、离房、换核或卸载 | 立即清理活动和残留投影、各自的仇恨与在途攻击。离房保留样本和电量，换核或开始新一局清空 |

### 投影仪表与倒地标记

[投影仪表](scenes/ui/hud/ReplicaGauge.tscn)跟随当前玩家，位置由 [BuildCoreHUD](scenes/ui/hud/BuildCoreHUD.tscn) 的 `ReplicaOffset` 控制。核心和地面标记均无说明文字，唯一读数为剩余电量百分比。

| 位置 | 图形与状态 |
| --- | --- |
| 中央 | 空闲时显示保存的样本，没有样本时显示蓝色双人图案。部署期间，本体和附身显示半透明双人图案，敌人投影显示半透明的在场型号。单体与双体共用图案。仅头像受 `deployed_opacity` 影响，默认不透明度 60% |
| 扫描 | 中央显示目标头像和扫描线，地面标记单独显示扫描进度。扫描期间保留强化刻度和过载计时条，断电期间仍可扫描。扫描成功只更新保存的样本，有活动投影时收回后可见新样本 |
| 四角与电量 | 默认四角青色，靠近扫描目标时亮白。电量不高于 `WarningAt`（默认 30%）且未断电时，四角和读数为橙色，内底仍为深蓝。耗尽后外壳和内底变为暗红，默认图标、已存样本和扫描中的目标头像均呈淡红色，扫描线保持青色。电量恢复到 `RestartAt`（默认 30%）后可重新部署，内底恢复深蓝，头像恢复正常配色 |
| 断电召唤反馈 | 断电时，短按松开召唤自身投影，或长按触发已存样本召唤，都会让整只仪表左右抖动一次并逐渐归位。`LockShakePixels` 默认 4 像素，`LockShakeSeconds` 默认 0.24 秒。连按重新播放，按住不重复。扫描不触发抖动，开始扫描或恢复供电时立即归位 |
| 左侧 | C003 样本优化按当级上限开放一至三段，每段表示 10 个百分点。每次成功扫描从下向上填充五分之一段，满级最多 30%。升档只延长刻度，换样本、换核后重新装配和切房均保留进度。仅减免敌人投影的持续耗电 |
| 右侧 | C004 同型校准用绿点表示，每点对应一层。扫描时保留当前层数，成功换型后清零，中断不改变层数 |
| 底部 | 橙色短线随过载窗口缩短，扫描不暂停计时，窗口结束时消失。断电且未扫描时隐藏强化和过载提示 |

[倒地标记](scenes/builds/replica/ReplicaScanMarker.tscn)独立于尸体存在。底座宽高比默认 1∶0.7，由 `RingAspect` 控制。空闲时椭圆弧显示剩余寿命，附近最近的目标放大并出现白色取景框。按住核心技能键后，地面弧切换为扫描进度，仪表内只显示头像扫描线。平时扫描线轻微错位，最后 1.6 秒头像呈波浪状抖动并收束消失。已经锁定的目标在原期限后仍可扫完，成功后立即退出选取并在 0.24 秒内淡出。可在标记场景调节 `FocusScale`、`JitterPower`、`WaveWarningSeconds` 和 `FinishSeconds`。

仪表和地面共用一张 [256×256 头像图集](assets/builds/replica/ReplicaPortraits.png)。[型号表](scenes/builds/replica/ReplicaModels.tres)的 `PortraitIndex` 从左到右逐行编号，每行 4 格，0 为双人图案，1–15 对应可扫描型号。运行时直接采样，每个标记使用独立材质参数，无需复制敌人或创建额外视口。

### 投影与电量

在 `ReplicaCore.tscn` 根节点的 Battery 分组调节 `OverloadSeconds`（默认 1 秒）和 `OverloadStepPercent`（默认 10 个百分点）。从成功部署时开始计时，每次窗口内重开都刷新时间，单体启动费依次为 0%、10%、20%、30%……。双体按实际生成数量应用 B006 或 C006 倍率，第二具放不下只收单体价。附身、外放和敌人投影共享计数，跨房保留剩余时间。持续耗电减免不抵扣启动费。超过窗口后下一次免费，窗口或步长设为零可关闭过载。

收回、扫描和失败均不增加或刷新过载。电量必须高于启动费，避免扣至零清除残留。仪表只提示过载剩余时间，不列出下次费用。

- [核心效果](scripts/builds/buildcore/ReplicaCoreEffect.cs) 统一维护输入、扫描、部署与共享电池。[核心场景](scenes/builds/ReplicaCore.tscn) 可调部署范围、投影伤害比例、扫描时间与距离、耗电、回充和重启阈值。电量按满电的比例计。默认本体每秒消耗 10%，离场每秒恢复 10%。只有彻底耗尽才锁到 30%。
- [本体投影](scripts/builds/replica/PlayerReplica.cs) 独立碰撞并跟随本体进入的动作。每个普通攻击命中帧平移判定形状，本体挥空时仍可从另一排打中。伤害取强化后数值的 50%，两人命中同一敌人均结算。共用本体的同招控制。投掷和一次性道具只同步动作，投影没有独立库存或武器电池。
- 两种外放投影的首个落点共用以玩家脚底为中心的椭圆环。水平半径 `MinDeployRange` / `MaxDeployRange` 默认 240 / 480 px，纵横比 `DeployVerticalRatio` 默认 2/3，垂直半径为 160 / 320 px。环内取鼠标原位置，太近或太远沿原方向取边界，正中心取角色朝向。落点出房、处于无承托的坑面或身体空间被占用时，默认取消部署且不扣电。装备 B007 后，首具外放玩家投影还会尝试原落点附近的合法位置。
- A003 根据角色当前卡牌等级增大外圈。其他来源可调用 `SetDeployRangeBonus(id, 0.25f)` 增加 25% 外圈半径，同来源覆盖，不同来源相加。卸下时调用 `RemoveDeployRangeBonus(id)`。内圈和已在场投影不受影响。
- 两类外放投影都与本体和普通敌人互相阻挡。敌人投影还会挡住其他敌人投影和外放玩家分身。C006 两具按各自型号的实际脚底占位，贴住时立绘可能前后遮挡。A006 残留期间继续占位，纯视觉淡出不占位。玩家分身之间仍可同点连开，B004 附身无独立脚底。
- 仅本体与外放玩家分身之间额外限制主动靠近的速度，[分身场景](scenes/builds/replica/PlayerReplica.tscn) 的 `OwnerSpacing` 默认 140 px，调为 0 时仅保留脚底碰撞。控制台直接生成的友军仍允许玩家穿行。
- 本体分身、敌人投影与 Yui 诱饵共用[全息参数](resources/effects/HologramProfile.tres)。核心的 `RevealSeconds` 默认 0.2 秒，显形期间可以行动和攻击，Yui 仍按共享配置 0.3 秒显形，投影不透明度 65%，Yui 为 47%。敌方有效伤害接触投影时出现 0.22 秒干扰，分色偏移 15 px，最短触发间隔 0.35 秒。投影不扣血、不挡弹。引敌与额外扣电仅在装备 A005 时生效。
- 核心场景的 `WarningAt`、`UrgentAt` 默认在 30% 和 10% 电量时逐级加快闪烁。实际退场时取消实体与攻击，默认留下 0.16 秒无碰撞残影。离房和换核直接清理。
- [型号表](scenes/builds/replica/ReplicaModels.tres) 以实际场景匹配 20 种型号，其中 15 种可扫描。RogueAI 两阶段和三个轨道部件关闭 `Scannable`，仍可在测试控制台部署。每个条目配置名称、每秒耗电和选敌方式。护身找离玩家最近的威胁，切后排找离玩家最远的威胁，普通追击找离投影最近的敌人。使用原敌人的攻击与导航。无卡投影不承伤，不参加清场计数。
- 两种侍者投影有同房战斗目标时才支援召唤者。默认血量低于 50% 时接近到 400 像素内，连续读条 1.5 秒，恢复最大生命的 10%。[支援状态](scripts/actors/enemies/states/EnemyAssistState.cs) 的 `DeploymentHealPercent` 设为 0 可关闭。治疗成功后由核心统一计时，默认冷却 10 秒，收回、换样本和再次召唤都不重置。离开施法距离后重新读条，失去战斗目标会中断。支援不扩大攻击权限。
- [倒地事件](scripts/actors/enemies/states/EnemyDyingState.cs) 在致死击退结束、进入 Dying 时提供位置和型号。标记独立计时，原尸体的寿命、掉落时刻不变。无需玩家补刀。友军、坠坑、脚本清场和直接撤离均不提供样本。RogueAI 特殊型号支持部署，未进入真实倒地流程的部件没有扫描机会。
- 同局重建玩家时，[构筑选择管理器](scripts/managers/BuildSelectionManager.cs) 将本局投影状态交给新核心。仪表重新绑定当前玩家的效果，恢复样本头像和电量。

### 通用投影卡

[正式奖励池](scenes/managers/BuildSelectionManager.tscn) 使用 `BuildClass = Replica`，每张基础权重 10，暂用 `assets/art/godot_icon.png`。资源的 `TierValues` 同时驱动卡面和实际档位。构筑管理器先恢复核心再恢复生效卡，切换核心后按角色当前效果取值。

| 卡牌 | 初始档位与升级 | 生效边界 |
| --- | --- | --- |
| [A001 节能模式](resources/builds/BuildReplica_A_001.tres) | 普通，降低 10% / 20% / 30% | 同时调整在场持续耗电、离场自然回电。与快充共用效果场景，反向替换继承层数加一，最多三级 |
| [A002 快充模式](resources/builds/BuildReplica_A_002.tres) | 普通，提高 10% / 20% / 30% | 沿用每个型号的基础耗电。两种模式均不缩放命中回电或受击扣电 |
| [A003 广域投射](resources/builds/BuildReplica_A_003.tres) | 普通，外圈增大 25% / 50% / 75% | 保持纵横比、内圈、碰撞与地面检查 |
| [A004 手动充电](resources/builds/BuildReplica_A_004.tres) | 普通，命中回满电的 3% / 5% / 7%，间隔 1 秒 | 无活动及残留投影时，本体对同房敌人的直接攻击、手持投掷物攻击或投掷命中生效。格挡、区域、追加、投影与友军伤害不计。断电后仍需达到 30% 才解锁 |
| [A005 诱饵投影](resources/builds/BuildReplica_A_005.tres) | 稀有，每个投影持续吸引最多 2 / 3 名普通敌人 | 420 像素内有空位时每 0.2 秒补位。沿用分心权限，不抢其他诱饵。敌方正伤害穿透接触额外耗电 4%，全部投影共用 0.5 秒间隔，与干扰闪烁独立 |
| [A006 残留指令](resources/builds/BuildReplica_A_006.tres) | 稀有，主动收回后继续战斗 1.5 / 2.5 秒 | 每次按收回时的档位独立计时，旧投影仍同步操作或自主选敌。能多次部署并存。只对当前活动投影自然扣电，残留仍触发 A005，全部退场才回电 |

仅剩残留投影时，仪表恢复空闲头像，隐藏残留数量。扫描只换保存的样本，不刷新残留时间。每次实际退场单独取消对应攻击，断电时同时退场且不产生新的残留。用 `./scripts/tests/RunReplicaCoreChecks.ps1 -Cards -Rendered` 复测选牌、取代、持续引敌、多投影、断电、房间切换和恢复，并保存三选一卡面和 HUD 截图。

### 玩家投影卡

B 组使用同一奖励池和图标，七张牌各自升级。短按部署时确定数量、形态和尺寸，收回、断电和离房对整组生效。长按召唤的敌人投影不受这些卡影响。

| 卡牌 | 稀有度与数值 | 生效条件 |
| --- | --- | --- |
| [B001 夹击](resources/builds/BuildReplica_B_001.tres) | 普通，免持续耗电 0.6 / 0.9 / 1.2 秒 | 本体与任一玩家投影在同一段攻击中都对同一敌人造成有效伤害。触发起共享冷却 4 秒，A005 受击费用照扣 |
| [B002 背身接应](resources/builds/BuildReplica_B_002.tres) | 普通，一级 | 各分身正面没有目标时镜像本段攻击形状，背后可命中才转身。前方格挡也算占位。只改变方向，不追加伤害 |
| [B003 连打供能](resources/builds/BuildReplica_B_003.tres) | 普通，持续耗电降低 15% / 25% / 35% | 玩家投影命中后持续 1.5 秒。重复命中刷新时间。与 A001、A002 及 B006 的倍率相乘 |
| [B004 附身](resources/builds/BuildReplica_B_004.tres) | 稀有，一级，每层与外放共用 `PlayerDamageRatio`，默认 50% | 松键时指向身体才附身。无独立碰撞、诱饵或换位，仍可配合 B002。选区按视觉节点局部坐标配置，脚侧空地仍可外放 |
| [B005 换位](resources/builds/BuildReplica_B_005.tres) | 稀有，冷却 16 / 12 秒 | 正伤害通过免疫、格挡后，和最近的安全外放玩家分身互换并采用其朝向，仅免本次伤害。近处不可用再试远处。双方落点、坑面和墙体检查失败时仍受伤，不消耗冷却。残留不参与 |
| [B006 多重映射](resources/builds/BuildReplica_B_006.tres) | 史诗，增加 1 具，双体持续耗电 ×1.2 | 每具保留原伤害。第二具先试本体对称点，受阻时在椭圆环内按距离尝试最多 48 个位置，找不到时只部署第一具，按单具耗电。附身第二层延迟 0.15 秒追击原目标 |
| [B007 巨大投影](resources/builds/BuildReplica_B_007.tres) | 史诗，一级，玩家投影尺寸 ×1.6 | 外放和附身都放大骨架、武器、攻击区及偏移和激光。仅外放放大脚底和穿透受击区。附身能额外命中本体够不到的敌人，单独命中不算夹击。双体和残留均保持巨大。敌人投影、伤害倍率、耗电和部署距离不变 |

B007 从下一次部署起生效。外放首具落点受阻时，在一具巨像的脚底跨度内由近到远尝试最多 80 个候选点，保持在部署环内。找不到合法点就取消，不消耗电量。B006 副位以第一具的实际位置为准，仍走对称落点和副位搜索。大脚底能阻挡角色，投影受击仍只反馈、子弹继续穿透。A005 的扣电次数上限不变，较大的受击区可能提高触发频率。

A006 残留可为当前玩家投影触发 B001 和 B003。收回清除本组减耗和免耗时间，B001、B005 的冷却跨部署和房间保留。追击出手前若分身实际退场或目标失效，不再结算。双层附身只消耗一次武器资源。外放本体、附身和双体均使用同一张半透明双人图案。

运行 `./scripts/tests/RunReplicaCoreChecks.ps1 -PlayerCards -Rendered` 检查选牌、分路攻击、夹击、受阻部署、附身追击、换位、残留和切房。用 `-Giant -Rendered` 复测卡面、空手与武器、诱饵、附身、双体、残留、房间恢复，用 `-GiantBody` 验证部署、堵路与换位。用 `-Burst` 在 2.4 秒内开关八轮，记录单体和双体的残留数、剩余电量及一次空手攻击的实际总伤害。截图和日志保存在启动脚本输出的本次运行目录。

## 敌人投影卡

C 组只强化长按召唤的样本。以下效果通过 [型号表](scenes/builds/replica/ReplicaModels.tres) 和各自的卡牌资源配置，不修改普通敌人场景。

| 卡牌 | 数值 | 规则 |
| --- | --- | --- |
| [C001 瞬间爆发](resources/builds/BuildReplica_C_001.tres) | 普通，+40% / 60% / 80% | 每具从登场开始，4 秒线性衰减到零。残留沿用年龄。以实际命中时的数值结算 |
| [C002 跃迁追击](resources/builds/BuildReplica_C_002.tres) | 普通，冷却 5 / 4 / 3 秒 | 追击 0.5 秒仍未进入攻击范围，找投影周围 600 像素内最近的合法敌人，按自身攻击区选择安全落点并转向该目标。出招中不触发，找不到落点不消耗冷却 |
| [C003 样本优化](resources/builds/BuildReplica_C_003.tres) | 普通，减耗上限 10% / 20% / 30% | 拿牌后每次成功扫描降低 2 个百分点的持续耗电，达到当级上限后不预存。换样、换核和切房保留。启动费用与诱饵受击费用不减 |
| [C004 同型校准](resources/builds/BuildReplica_C_004.tres) | 稀有，最多 2 / 3 次 | 再扫当前型号每次 +15% 伤害，首次获取样本不加成。切房保留，换型立即清空，原场上队伍继续作战。与 C001 相加 |
| [C005 预载指令](resources/builds/BuildReplica_C_005.tres) | 稀有，一级 | 每具首次出手优先用型号指定的合法招式，条件不足时照常选招，不另设卡牌冷却 |
| [C006 同型增援](resources/builds/BuildReplica_C_006.tres) | 史诗，额外一具，双体耗电 ×1.2 | 副体优先在主投影邻排出现，再在部署环内寻找合法位置。两具各自原伤害、选敌、攻击和跃迁，共享治疗限制。放不下副体时按单体支付过载与持续费用 |
| [C007 极限执行](resources/builds/BuildReplica_C_007.tres) | 史诗，攻击动作速度 +50%，攻击间隔和独立招式冷却减半，持续耗电 ×1.4 | 加速攻击动画、前后摇、攻击位移和连续发射。飞行物、抓住后的连击和控制、支援治疗沿用原速。持续耗电与 A001/A002、C003、C006 相乘 |

C005、C006、C007 从下一次部署起生效。用 `./scripts/tests/RunReplicaCoreChecks.ps1` 分别加 `-EnemyCards`、`-Damage`、`-Pursuit`、`-Policy`、`-Overdrive` 检查卡池和扫描、伤害传播、跃迁、首招和冷却、投影攻速。需要查看选牌和双体画面时加 `-Rendered`。

用 `-EnemyBody` 检查同目标追击、玩家和敌人持续顶住、两类投影共存及退场释放。用 `-GeishaBody` 检查双艺伎背刺及突进落点，用 `-Skills` 检查冲撞、抓取与支援。控制台友军的穿行对照使用 `./scripts/tests/RunConsoleAllyChecks.ps1`。

## 调整位置与演出

| 位置 | 配置 |
| --- | --- |
| `scenes/builds/CoreParcel.tscn` 的 `Box` | 五帧贴图在 `assets/builds/parcel/`。使用非循环动画，`ReleaseFrame` 从 0 开始计，默认在第 4 帧出箱。 |
| `Mouth` 和 `Layout/LandingRegion` | 移动出口和矩形落点区域，按场景实际变换计算。区域应放在玩家可以走到的地面。可在关卡中开启可编辑子节点调整实例。 |
| `Spacing` 和 `MinimumSeparation` | 前者决定矩形能分成多少格，默认一排三颗，超出容量才换批。后者控制相邻格的核心中心最小间距，默认 140，最多为该轴格子尺寸。 |
| `Flight → LandingXRange / LandingYRange` | 按落地区域的局部坐标，从格子中心随机偏移，默认水平 ±25、纵向 ±60。超过格子边界或间距限制时自动收窄。限制的是核心落地点，绘制范围和空中轨迹可以越界。两轴都设为零即可恢复固定格心。 |
| `Flight` | `HeightRange`、`DurationRange` 和 `ApexRatioRange` 控制抛物线高度、时长和最高点时机。独立修改某个箱子的共享资源前先设为唯一。 |
| `Stagger` 和 `SwapOriginOffset` | 分别控制连续弹出的间隔和换核时相对玩家的视觉偏移。开箱以盒子根节点为地面起点，换核以玩家脚下为地面起点。`Mouth` 和 `SwapOriginOffset` 只向外观提供起始偏移，随飞行进度归零。 |
| `scenes/builds/CorePickup.tscn` | 开箱和换核时核心沿抛物线飞出，触地后短暂回弹并停稳。根节点的 `BounceHeight`、`BounceSpeed`、`BounceDamping` 分别控制回弹幅度、速度和衰减。仅 `Visual` 随回弹移动，阴影、交互范围和 `BubbleAnchor` 保持在落点。 |
| `CorePickup → FocusOutline` | 核心落地后，只有获得交互焦点的核心显示白边。材质的 `outline_color` 和 `outline_size` 控制颜色和屏幕像素宽度，清空材质可关闭描边。`Visual` 使用 CanvasGroup 整体描边，不包含地面阴影。 |
| `CorePickup → Visual` | 核心沿用快递盒的 Z 层。根节点沿地面直线移动，按实时地面 Y 与玩家、家具排序。起始偏移、抛物线高度和落地回弹仅作用于外观。自定义外观保留相对 Z 为 0。 |

## 验证

运行 `./scripts/tests/RunP2Checks.ps1 -Parcel -Rendered`。装配测试将独立存档、日志与截图放在系统临时目录的 `Kuros/.godot/p2-check/` 下。设置 `KURO_PARCEL_CAPTURE_DIR` 可用绝对路径指定截图目录。不加 `-Rendered` 可进行无窗口逻辑测试。

运行 `./scripts/tests/RunReplicaCoreChecks.ps1 -Rendered` 复测按键、地形、同目标合击、扫描中断与过期、选敌、换房、断电、激光与投掷。测试将独立存档、日志与画面放在系统临时目录的 `Kuros/.godot/replica-check/` 下。另用 `RunGuard3Checks.ps1` 验证合并伤害、出手者退场和击杀归属，用 `RunConsoleAllyChecks.ps1 -Catalog -Overlap` 检查同世界重叠房间内所有型号的自主攻击。

运行 `./scripts/tests/RunReplicaCoreChecks.ps1 -Skills -Rendered` 复测模板阶段、接触与控制、砸击、盾冲、抓取和侍者支援。去掉 `-Rendered` 可跳过截图。逐招复测用 `./scripts/tests/RunConsoleAllyChecks.ps1 -Skills`，另见[部署范围与限制](EFFECT_STANDARD.md#friendly-roster)。

在同一脚本上分别使用 `-Body`、`-Visual`、`-Feedback`，检查贴墙与敌人阻挡、三类全息外观与退场、穿透受击反馈。各模式均可追加 `-Rendered` 输出实机截图。
