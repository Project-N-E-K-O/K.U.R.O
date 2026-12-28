# 敌人攻击模板指南

本指南说明如何配置和扩展 [EnemyAttackTemplate](scripts/actors/enemies/attacks/EnemyAttackTemplate.cs)。新增和迁移攻击时，遵循 [《效果统一规范》第十二至十七节](EFFECT_STANDARD.md#attack-context) 和 [《伤害分发系统》](DAMAGE_DISPATCHER_SYSTEM.md)。下文注明的现状用于排查旧招式，待迁移要求仍需逐条落实到代码和场景。

---

## 目录

1. [核心概念](#核心概念)
2. [区域语义（Trigger / Attack / Damage）](#区域语义trigger--attack--damage)
3. [攻击流程](#攻击流程)
4. [基础实现](#基础实现)
5. [攻击来源、目标与派生特效](#攻击来源目标与派生特效)
6. [进阶模式](#进阶模式)
7. [检测区域攻击](#检测区域攻击detection-based-attacks)
8. [冷却机制（PostCooldown）](#冷却机制postcooldown)
9. [控制器冷却协调](#控制器冷却协调controller-coordination)
10. [常见问题](#常见问题)
11. [检查清单](#检查清单新增攻击时)
12. [每条特效的生成配置](#每条特效的生成配置)

---

## 核心概念

### 攻击模板继承链

[EnemyAttackController](scripts/actors/enemies/attacks/EnemyAttackController.cs) 和具体招式都继承 `EnemyAttackTemplate`。控制器负责选招和排队，子招式负责执行。简单近战可参考 `EnemySimpleMeleeAttack`，冲刺与抓取可参考 `EnemyDashSlashAttack` 和 `EnemyChargeGrabAttack`。

### 关键属性

| 分类 | 属性 | 说明 |
|------|------|------|
| **Meta** | `AttackName` | 攻击标识，也用于跨敌人检查同名攻击 |
| **Timing** | `WarmupDuration` / `ActiveDuration` / `RecoveryDuration` | 预热、生效、恢复时长，单位为秒 |
| | `CooldownDurationMultiplier` | 与敌人的 `AttackCooldown` 相乘得到本招冷却时长 |
| **Combat** | `DamageMultiplier` | `GetDamage()` 使用 `Mathf.RoundToInt(Enemy.AttackDamage * DamageMultiplier)`，独立特效的伤害另行配置 |
| | `MaxAllowedAngleToPlayer` / `AnimationName` | 默认起手的朝向角限制和攻击动画名 |
| | `TargetableFactions` / `AllowSelfDamage` | 可受伤的目标类别及是否允许伤及出手者，具体调用路径见[攻击来源、目标与派生特效](#攻击来源目标与派生特效) |
| **Area** | `TriggerAreaPath` | 选招和起手共同检查的触发区 |
| | `AttackAreaPath` | 由具体招式使用的起手或接触区 |
| | `DamageAreaPath` | 模板直接伤害使用的区域 |
| **Knockback** | `KnockbackDistance` / `KnockbackDuration` / `KnockbackAxes` | 支持击退的招式使用的距离、时长及方向轴 |
| **Animation Sync** | `RequireAnimationHitTrigger` / `AllowMultipleAnimationHits` | 动画命中触发与多次命中开关 |
| **Super Armor** | `GrantedImmunities` | 攻击期间赋予的免疫标志 |
| **Effect** | `Effects` | `AttackEffectEntry` 数组。时机、锚点、翻转和阻塞组按[每条特效的生成配置](#每条特效的生成配置)分别设置 |

### 特效阻塞组（BlockedByFxGroup / UniqueGroup）

| 检查阶段 | 字段 | 行为 |
|---|---|---|
| 普通加权选招 | 条目的 `BlockedByFxGroup` | 该组存在有效实例时，整招不进入本次候选 |
| 普通加权选招 | 条目的 `UniqueGroup` | 与显式阻塞组同时检查，任意一组处于活动状态即可挡住整招 |
| 生成特效 | 当前条目的 `UniqueGroup` | `SpawnSingleEffect` 再次查重，只跳过该条目。若伤害完全由该特效承担，本次也不会产生这段伤害 |

控制器通过 `IsFxBlockedByOwnEffects` 检查所有条目。普通敌人的组由场景树内多个实例共享。例如喷火条目声明唯一组，另一招可在自己的条目中引用同一组作为阻塞条件。普通敌人还会检查其他敌人正在执行的 `AttackName`。友方部署跳过同名敌人检查，同一次部署内的招式仍遵守特效组限制，其他友军和普通敌人不互相占用。

---

## 区域语义（Trigger / Attack / Damage）

`Initialize` 分别解析三个 `NodePath`，先相对模板自身查找，再相对当前敌人根节点查找。路径只供场景配置使用。留空表示不使用该区域，已配置却无法解析到 `Area2D` 会警告并禁止选招和起手。三个区域互不代用。

| 区域 | 何时检查 | 留空时的行为 |
|---|---|---|
| `TriggerAreaPath` | 普通加权选招经 `IsPlayerInDetectionRange()` 检查，起手经 `CanStart()` 再检查。两者均调用 `IsPlayerInTriggerArea()` | 不追加触发区限制，仍须通过控制器和具体招式的条件 |
| `AttackAreaPath` | `CanStartCore()` 或具体接触逻辑按招式需求检查。`EnemySimpleMeleeAttack` 配置后会检查起手盒 | `RequiresAttackArea` 为真时禁止选招和起手。其他招式按自身规则处理 |
| `DamageAreaPath` | `PerformAttackNow()` 只使用显式配置的 `DamageArea`。普通实例调用 `Enemy.PerformAttack`，部署实例调用 `DealDamage` | 跳过模板直接伤害。投射物、落地效果和自定义结算可独立生效 |

`IsPlayerInDetectionRange()` 和 `CanStart()` 是非虚公共入口。子类用 `IsPlayerInDetectionRangeCore()` 扩展候选条件，用 `CanStartCore()` 扩展起手条件。默认 `CanStartCore()` 还检查根检测范围、目标方向和朝向角度。需要在起手前提交可能失败的准备工作时，覆写 `TryPrepareStart()`。准备失败不会进入预热。

### 身体检测与受击区

- 现有触发区通过 `Enemy.TargetOverlaps` 判定。真实玩家可由身体重叠或受击区重叠满足条件，诱饵生效时检查该诱饵登记的区域。控制器的 `PlayerDetectionAreaPath` 另行检查，常规分支检测玩家身体。
- 友军 只检查当前合法目标的身体或 `CombatHitArea` 与检测区的实际世界形状重叠。控制器不订阅玩家出入信号，原场景仅检测玩家的掩码不会阻止它瞄准敌人。子弹的物理命中仍需单独配置和验证。
- [GameActor.IsHitByArea](scripts/core/GameActor.cs) 在目标有有效受击区时只检查该区重叠，缺失时才检查身体。`EnemySimpleMeleeAttack` 的普通起手分支使用此方法。只检测身体的掩码可能让起手失败。
- 物理掩码决定能检测到哪些碰撞体，`TargetableFactions` 决定哪些类别可受伤。起手时模板可给攻击区和伤害区追加物理掩码，结束时恢复。触发区和独立投射物仍要各自配置。不要把阵营枚举值直接填入物理掩码。
- 迁移招式时按目标实际提供的身体、受击区和权限分别验证。能触发预警、进入起手范围或吸引瞄准，均不足以证明可以结算伤害。

### 诊断速查

| 现象 | 优先检查 |
|---|---|
| 初始化报告路径无法解析 | 检查相对节点、类型和实例有效性。不要借用其他区域补齐 |
| 没进入普通候选 | 检查触发区、冷却、权重、同名攻击及场上阻塞组 |
| 已排队但不起手 | 检查控制器检测区、触发区复检、起手盒、角度和全局间隔 |
| 动画正常但没有伤害 | 确认本段由模板或哪一层特效结算，再查该处的命中时机、受击区、攻击者和阵营 |

---

## 攻击流程

### 攻击阶段与空闲状态

`TryStart()` 依次执行 `CanStart()` 和 `TryPrepareStart()`。通过后调用 `OnAttackStarted()` 启动动画并进入预热。下表描述基类的默认顺序，具体招式覆写钩子后可能不同。

| 阶段 | 进入时 | 计时结束时 |
|---|---|---|
| `Warmup` 预热 | `OnWarmupStarted()` 生成预热条目 | `ShouldHoldWarmupPhase()` 不再保持时进入生效阶段 |
| `Active` 生效 | `OnActivePhase()` 生成生效条目，直接结算或等待动画命中帧 | `ShouldHoldActivePhase()` 不再保持时进入恢复阶段 |
| `Recovery` 恢复 | `OnRecoveryStarted()` 生成恢复条目，关闭动画命中窗口 | `ShouldHoldRecoveryPhase()` 不再保持时返回空闲 |
| `Idle` 空闲 | 从攻击返回时调用 `OnAttackFinished()`，清理绑定特效、恢复碰撞掩码与免疫并设置本招冷却 | 冷却结束后可再次参与选招 |

### 关键变量

- `IsRunning` 表示当前阶段并非 `Idle`。
- 子类可用 `WarmupRemaining` 读取预热剩余的动作秒数，其他阶段返回 0。[Cannon 近战](scripts/actors/enemies/attacks/RogueCannonMeleeAttack.cs)用它预留出手前的停步时间，移动步长与阶段计时使用同一个 `ActionRate`。
- `IsOnCooldown` 表示招式的独立冷却尚未结束，剩余时间可读 `CooldownRemaining`。

---

## 基础实现

### 简单近战

需要明确起手盒的普通近战可复用现有判定。下面的子类保留基类的时机、伤害和清理，只增加起手限制。模板的友军直伤走 `DealDeploymentDamage`，复核同房、阵营及实际受击形状。额外生成的攻击物仍需独立传递上下文。

```csharp
namespace Kuros.Actors.Enemies.Attacks;

public partial class EnemySimpleSlashAttack : EnemyAttackTemplate
{
	protected override bool RequiresAttackArea => true;

	protected override bool CanStartCore()
		=> base.CanStartCore()
			&& AttackArea != null
			&& Enemy.TargetOverlaps(AttackArea);
}
```

### 在编辑器中配置

1. 将攻击模板节点放在对应控制器下。控制器初始化时收集直接子模板，读取节点元数据 `attack_weight` 等配置。单独挂在 `EnemyAttackState` 下的模板由状态直接选择。
2. 设置 `AttackName`、`AnimationName`、三个阶段时长和冷却倍率。需要基于距离筛选时配置 `TriggerAreaPath`，按招式需求配置 `AttackAreaPath`。
3. 上例要产生一次近战直伤，显式配置 `DamageAreaPath`、`DamageMultiplier` 与 `TargetableFactions`。起手与伤害共用区域时，两条路径可明确指向同一区域。
4. 需要预警、弹体或爆炸时，在 `Effects` 中添加条目。若本段完全交由弹体结算，留空模板的 `DamageAreaPath`，不要再为同一段补一次伤害。

---

跟随炮口的蓄力动画可参考 [EnergyOrbCharge](resources/effects/EnergyOrbCharge.tscn)。将特效条目设为 `OnWarmup` 生成并绑定 `OnWarmupEnd`，在 [FollowAndDestroy](scripts/fx/FollowAndDestroy.cs) 的 `WarmupAnimator` 指定自动播放的 AnimationPlayer。若招式自行实现 `OnActivePhase` 并跳过基类，出手时也要调用 `DestroyBoundEffects(EffectLifecycleBinding.OnWarmupEnd)`。

`WarmupClipDuration` 默认 0，保留原播放速度。需要同步时，填入动作原片段中从起手到出手的时长。模板按 `WarmupClipDuration / WarmupDuration` 调整指定特效的速度，炮台动画控制器对预热动作使用同一倍率。特效资源可能包含出手后的尾段，用整段长度计算会让光球提前出现。Cannon 的预热动作长 2 秒，光球在原片段 0.5 秒处亮起，变速后仍在蓄力进度的四分之一处亮起。近战使用不同的动作和炮口骨骼，详见[炮口时序](F_ROGUEAI_ENCOUNTER.md#蓄力与炮口)。

### 通用地面预警

将 [GroundWarning.tscn](resources/effects/GroundWarning.tscn) 拖入场景或由攻击在蓄力时实例化。选中根节点切换 `Kind`，Inspector 会按形状显示参数。原点和方向均为局部坐标，旋转节点可改变朝向。编辑器可直接拖动 `Progress` 预览。

| Kind | 范围 | 原点与进度 |
| --- | --- | --- |
| Sector 扇形 | `Radius` 半径，`AngleDegrees` 为完整开角，1° 至 180° | 原点为尖端，红色扇面沿正 X 向外扩散 |
| Rectangle 矩形 | `Size.X` 为长度，`Size.Y` 为全宽 | 原点为左边中点，向前扩散的弧面裁切在矩形内 |
| Circle 圆形 | `Radius` 半径 | 原点为圆心，亮环由内向外推进 |
| Path 折线 | `Bend` 和 `EndPoint` 都是相对原点的位置 | 红色笔迹从原点经折点推进到终点，按纵深换算行程 |

`DepthRatio` 为局部纵向与横向半径之比，默认 0.70，设为 1 可查看无压缩的形状。扇形和圆形默认连同外框一起投影。若传入的半径和开角已经描述实际地面判定，关闭 `ProjectOutline`，只对内部扩散应用透视。矩形范围与折线锚点始终采用传入的地面坐标。

在 `Ink` 下调整 `Tint`、`FillOpacity`、`StrokeWidth` 和 `Irregularity`。外框、底色和扩散层共用 `Tint`，默认红色。需要变色时可直接修改实例的 `Tint`。描边复用 [SearchlightProjection 的抗锯齿笔触](shaders/materials/projection_ink.gdshaderinc)。外框和底色保持稳定，内部弧面前缘明亮，向后渐隐。每次蓄力只扫过一次，最后 20% 进度淡出，进度为 0 和 1 时仅保留底色与描边。

`FrontIrregularity` 控制内部扩散前沿的起伏和底纹，范围 0～1，默认 0。它独立于描边的 `Irregularity`，不会移动固定范围边界。在编辑器拖动 `Progress` 检查变形，或在运行时设置实例属性。进度不变时笔触保持静止。

调用方负责下列三步。

1. 起手时锁定位置、方向和范围，用与实际结算相同的参数配置指示器。跨父级放置时按目标父级换算坐标。
2. 以攻击阶段的进度驱动 `Progress`，取值 0 到 1。各实例只更新自己的着色器参数，暂停时保持当前进度。指示器不自行计时，也不施加伤害。
3. 释放或中断时由持有者移除。需要让攻击逐步覆盖预告时，复用 [ground_warning.gdshaderinc](shaders/materials/ground_warning.gdshaderinc) 的 `warning_paint`，参考[液浪](shaders/materials/rogue_cannon_flood.gdshader)只在尚未覆盖的区域绘制预警。

使用 [GroundWarningChecks.gd](scripts/tests/GroundWarningChecks.gd) 检查四种形状、地面透视、扩散与淡出、父级变换、实例隔离和静止帧。加入 `-- --capture=输出目录` 可保存四形状对照图。

## 攻击来源、目标与派生特效

### 当前实现

| 需核对的问题 | 现有行为 |
|---|---|
| 谁出手 | 生成世界特效时，模板在入树前将当前 `Enemy` 写入实现了 [IAttackerProvider](scripts/fx/IAttackerProvider.cs) 的根节点。[命中减速](scripts/effects/SlowOnHitEffect.cs) 同时检查实际攻击者和 `DamageSource`，召唤者的命中效果不会自动继承 |
| 瞄准谁 | [SampleEnemy](scripts/actors/enemies/SampleEnemy.cs) 的 `PlayerTarget` 保留真实玩家。`CombatTarget` 和 `AimPosition` 在普通模式下指向玩家或诱饵，在部署模式下只读取 `CombatProfile` 验证后的目标 |
| 如何结算 | 普通实例的 `DealDamage(area)` 及其重载向区域分发器传递模板阵营与 `AllowSelfDamage`。部署实例由 `DealDeploymentDamage` 查询同房合法受击区，再按目标调用 `ResolveDeploymentContact`。独立攻击物仍走各自的上下文 |
| 自伤开关何时生效 | 基类 `PerformAttackNow()` 调用 `SampleEnemy.PerformAttack` 时未转发 `AllowSelfDamage`，分发器的 `allowSelfDamage` 仍取默认值 `false`。只改模板开关无法使这条路径产生自伤。是否能伤害其他同类单位另由目标权限决定 |
| 哪些参数传给子效果 | 生成管线不会把模板的阵营、自伤、目标或伤害倍率自动复制给每层效果。`PropertyOverrides` 能设置本次实例的根及已存在子节点的属性。以后才实例化的爆炸、持续区或分裂弹需由各自生成逻辑传递 |

### Guard3 的两种身份

[Guard3 原型](scenes/actors/characters/Enemy_Normal_guard3.tscn) 默认仍是普通敌人。两招均由特效结算，实际出招还取决于变体覆盖。例如 [C_combat_01](scenes/newlevels/C_combat_01.tscn) 的变体把开枪权重设为零，[C_combat_08](scenes/newlevels/C_combat_08.tscn) 直接使用原型。

[已适配的 20 个型号](EFFECT_STANDARD.md#friendly-roster) 分别声明 `SupportsCombatProfile`。部署方为新实例创建 [AttackProfile](scripts/core/AttackContext.cs)，在入树前调用一次 `ConfigureCombat(profile)`。重复绑定、已入树或未适配的型号会被拒绝。部署不加入敌人组，不参与普通敌人的楼层成长、清场计数、掉落和计分。

部署方通过构造参数或 `SetTarget` 指定目标。`ResolveTarget` 复核实例、状态、权限、物理世界和房间，不自动搜索替代目标。移动、转向、选招和起手共用此目标。目标无效时停手待命，不回退到玩家或诱饵。已出手的攻击物使用各自的追踪规则。显式 `Cancel()` 或部署退树会取消本次部署及其已登记的攻击物。

| 招式 | 普通敌人 | 友方部署，配置为仅攻击敌人且禁止自伤 |
|---|---|---|
| `SimpleMeleeAttack` 开枪 | [子弹场景](shaders/enemy_bullet.tscn) 保留玩家阵营配置。左右方向固定，飞行中按玩家或当前诱饵微调角度 | [EnemyBullet](scripts/fx/EnemyBullet.cs) 改用部署许可的目标类别，补充目标身体与受击区的物理层。追踪失去目标后保持现有速度，命中时复核实际接收者 |
| `ThrowAttack` 投弹 | [投掷物](scripts/actors/enemies/attacks/EnemyThrowProjectile.cs) 在出手时锁定带散布的落点。[爆炸场景](resources/effects/BoomDmgEffect.tscn) 保留玩家、敌人、世界物件三类权限和自伤 | 已预警的落点不随换目标而移动。[EmojiBoomEffect](scripts/effects/EmojiBoomEffect.cs) 向[爆炸](scripts/effects/BoomDmgEffect.cs) 传递同一上下文。爆炸将本实例覆盖后的权限与部署许可取交集，只影响落点附近合法的同房敌人 |

两条路径共享资源，权限只作用于本次实例。派生绑定见[接口指南](INTERFACE_GUIDE.md#iattackcontextreceiver)，回归用例见 [Guard3AttackProbe](scripts/tests/Guard3AttackProbe.cs)。新增型号须逐招核对起手、命中、控制和派生效果，再开放部署。 [EnemyThrowAttack](scripts/actors/enemies/attacks/EnemyThrowAttack.cs) 的 `FaceTargetOnAttack` 控制起手时是否朝向当前目标。通用投掷物 `EnemyThrowProjectile` 在释放时取落点。

### 新增与迁移要求

固定轨道上允许跨房的角色可实现 [IMobileRoomMember](scripts/scenes/RoomScope2D.cs)。开启位置归属时，`TryResolveMember` 以当前世界内唯一包含角色的位置判房，不再让静止轨道的父房间覆盖角色实际位置。普通挂件和部署实例仍按各自房间规则处理。已发射的攻击保留出手时捕获的房间。参见 [F 层 RogueAI 二阶段的切房、回防和过载](F_ROGUEAI_ENCOUNTER.md)。

普通一路与强化三路弹跳由 Cannon 本体的 [CannonFan](scripts/actors/enemies/attacks/RogueCannonFanAttack.cs) 按起手时的强化状态选择。两种弹跳均无地面预警。强化直射在本体的 `SimpleMeleeAttackPro` 开启 `CrossBounce`。[CannonGuardAttackController](scripts/actors/enemies/attacks/CannonGuardAttackController.cs) 仅挂在守翼派生场景。在左翼，破壳液浪优先于越线弹跳，普通招继续由原控制器选择。液浪在发射前随技能中断撤销预警并保留轮次，离膛后由房间接管，弹体落地才开始扩散。独立部署的 Cannon 可选弹跳，液浪仅用于守翼。

1. 按[攻击上下文](EFFECT_STANDARD.md#attack-context)和[目标选择](EFFECT_STANDARD.md#attack-targeting)分别处理实际出手者、收益归属、目标、伤害来源和可伤权限。敌人投影出手时，不能把攻击者改成主角来取得收益，也不能从同级节点或全局组猜测出手者。校验目标实例、房间和当前权限。伤害型自动瞄准与首个遮挡目标需跳过 `CanBeAffected(null) == false` 的角色，不按无敌帧或当前血量筛选。
2. 按[派生传递](EFFECT_STANDARD.md#attack-propagation)逐层传递本次攻击所需信息。区分出手时固定落点与持续追踪。持续追踪失去目标时执行该招声明的失效规则，不隐式切回玩家。原特效只接收 `Attacker` 时，仍需补齐其余数据。
3. 按[生命周期](EFFECT_STANDARD.md#attack-lifetime)分别处理结束、中断和卸载。当前 [EnemyAttackLifetime](scripts/fx/EnemyAttackLifetime.cs) 的 `Track` 与 `Inherit` 用于关联清理，不能替代伤害权限传递。延迟效果被取消后不能在退出场景时补发伤害。
4. 依[命中与结算](EFFECT_STANDARD.md#attack-resolution)及[伤害分发指南](DAMAGE_DISPATCHER_SYSTEM.md)处理命中。`DealDamage` 返回 `false` 时不要按有效命中销毁弹体或追加普通命中效果。返回 `true` 可能表示攻击已被拦截，不保证实际扣血。穿透反馈、方向拦截和受击免疫分别验证。
5. 击退交给 `GameActor.ApplyKnockback` 或 `ApplyKnockbackDisplacement`。玩家的击退授权由角色内部消费，不在攻击端二次消费，也不在受击后用无敌帧反推是否命中。

---

## 进阶模式

### 1. 动画命中与特效时机

基类在进入 `Active` 时先生成 `OnActive` 条目。未启用 `RequireAnimationHitTrigger` 时，随即调用 `PerformAttackNow()`。启用时，确认该敌人的动画控制器会把命中事件送到当前子招式的 `TriggerAnimationHit()`。

- 基类 `OnAnimationHit()` 已生成 `OnAnimationHit` 条目并尝试结算显式伤害区。只需默认行为时无需覆写。保留基类调用后，不要对同一目标重复结算本段伤害。
- 预热期间提前到达的命中事件最多暂存一次，进入 `Active` 且已允许命中时消费。要让多个有效命中帧各触发一次，显式启用 `AllowMultipleAnimationHits`。
- 取消可以直接进入 `Idle`。此时关闭命中窗口并丢弃本次预热缓存。后摇阶段只有显式重新开放命中的技能才可继续结算，例如 B1 成功抓住目标后的连续攻击。
- [EnemyThrowAttack](scripts/actors/enemies/attacks/EnemyThrowAttack.cs) 只生成投掷特效。启用动画命中且存在 `OnAnimationHit` 条目时，该子类在 `Active` 开始处直接等待帧事件，会跳过 `OnActive` 条目。其余情况生成 `OnActive` 条目。配置混合时机前先核对具体覆写。

#### 攻击动作倍率

`EnemyAttackTemplate.ActionRate` 读取本实例的 `AttackSpeedMultiplier`。模板只给运行中阶段的计时乘一次倍率。Spine 经 `EnemyAttackState.CurrentActionRate` 读取当前子招式的倍率，播放时与原片段速度相乘。攻击循环需显式传入 `attackLoop: true`。待机、追击、受控、支援和收招后的独立冷却使用各自原有时钟。C007 的攻击动作速度和冷却缩减分别读取卡片的 `ActionSpeedValues` 与 `TierValues`。

自带快照、蓄力或连续发射计时的招式需同步动作时间。按原始速度和距离计算动作时长，向物理移动提交的攻击速度只乘一次倍率，最后一步按实际剩余距离限幅。抓住目标后保持原控制时长和循环频率。验收时对比无卡与 C007 的出手帧、实际伤害次数、发射物数量、冲刺终点和中断清理。

### 2. 冲刺、抓取与阶段保持

`ShouldHoldWarmupPhase()`、`ShouldHoldActivePhase()` 和 `ShouldHoldRecoveryPhase()` 在阶段计时结束时决定是否继续停留。返回 `true` 后模板稍后复查。连续移动和跟踪应放在实际更新逻辑中，避免把阶段复查当作逐帧更新。

为保持阶段设定结束条件，处理到达、超时、目标失效和攻击被打断。需要在离开检测范围后继续的招式还应核对 `ContinueOutsidePlayerRange` 与外层控制器的退出逻辑。

部署时按技能分别处理接触、伤害和控制。保持 Inspector 中的 `GrantedImmunities` 和打断来源配置，攻击者的阶段霸体与目标的控制免疫分别判断。

| 招式 | 实际判定 |
| --- | --- |
| [Guard5 盾冲](scripts/actors/enemies/attacks/EnemyGuard5ShieldStanceAttack.cs) | `OnDeploymentContact` 记录本轮实际接触，沿途其他敌人挡住也算命中。落空自晕不依赖原锁定目标是否掉血 |
| [B2 砸击](scripts/actors/enemies/attacks/EnemySmashAttack.cs) | 普通实例保留攻击区对玩家的控制。投影经伤害区确认实际受击者，按 `OnHitStunSeconds` 请求受击后眩晕。免晕不免伤，禁止位移单独生效 |
| [B1 抓取](scripts/actors/enemies/attacks/EnemyChargeGrabAttack.cs) | 攻击区确认可抓的战斗目标，后续每个动画命中帧再以伤害区复核同一实例。普通敌人保留玩家挣脱流程。投影的抓取效果关闭 `ManageAttackCooldown`，免控或已有独立计时眩晕时只判一次冲撞，收回不会重置目标已有的攻击冷却 |

### 3. 多段攻击与连续技

分清一次动作的多段命中和下一次独立起手。多个动画命中帧可使用上述多次命中配置，每段单独确认去重范围。后续独立招式应重新经过控制器选招与起手检查，避免在 `OnAttackFinished()` 中强行清空冷却并再次启动。

运行 [RunReplicaCoreChecks.ps1](scripts/tests/RunReplicaCoreChecks.ps1) 加 `-Skills` 检查阶段、取消、接触、体术及治疗中断。使用 [RunConsoleAllyChecks.ps1](scripts/tests/RunConsoleAllyChecks.ps1) 加 `-Skills` 检查逐招对照，详见[特效验收](EFFECT_STANDARD.md#attack-checks)。

---

## 检测区域攻击（Detection-Based Attacks）

### 场景说明

部分冲刺、砸地和抓取招式在区域进入信号与物理轮询中请求攻击。该请求仍需经过控制器。当本招独立冷却已经结束，但控制器的 `MinInterAttackDelay` 尚未走完时，直接切换攻击状态容易导致敌人在移动与攻击之间反复切换。

### 起手检查

[EnemyChargeGrabAttack](scripts/actors/enemies/attacks/EnemyChargeGrabAttack.cs) 的 `TryRequestAttackFromDetection` 在切换状态前先检查敌人当前状态、攻击计时器、抓取占用以及本招冷却。下列片段保留了它针对控制器的两项检查。

```csharp
if (_controller != null && _controller.PeekQueuedAttack() != this) return;
if (_controller != null && !_controller.CanStart()) return;
```

第一项确认本招就是当前排队实例，第二项复检控制器的全局间隔、检测范围与排队子招式的起手条件。仅凭进入信号不能启动另一实例的攻击。新招式若依赖控制器，还需验证控制器已绑定且仍然有效。

### 场景流程示例

1. 普通近战结束，子招式进入独立冷却。控制器按 `MinInterAttackDelay` 设置全局间隔。
2. 此时冲刺斩检测到目标，队列不匹配或 `CanStart()` 返回 `false`，本次不切状态。
3. 间隔到期后，控制器可重新选招。排队招式通过起手检查后才进入攻击状态。

### 常见检测区域攻击位置

| 文件 | 检测类型 | 说明 |
|-----|---------|------|
| `EnemyDashSlashAttack.cs` | 区域信号 + 轮询 | 冲刺斩，检测玩家进入冲刺路径 |
| `EnemySmashAttack.cs` | 区域信号 + 轮询 | 砸地板，检测地面范围 |
| `EnemyKickAttack.cs` | 区域信号 + 轮询 | 踢击，检测前方范围 |
| `EnemyChargeGrabAttack.cs` | 区域信号 + 轮询 | 抓取，检测抓取范围 |
| `EnemyOnePunchAttack.cs` | 区域信号 + 轮询 | 一拳，检测拳击范围 |

---

## 冷却机制（PostCooldown）

### 适用场景

[EnemyChargeGrabAttack](scripts/actors/enemies/attacks/EnemyChargeGrabAttack.cs) 在成功进入冻结后取得本次抓取的控制权。正常挣脱或超时沿用终结技流程。取消、受击打断、死亡和退树时释放本次抓取、还原位移权限并关闭挣脱提示。只有自然完成后摇才在 `OnAttackCompleted()` 启动专用后置冷却，避免取消时覆盖新状态。通用清理由 `OnAttackFinished()` 处理。只需限制重复出招时，优先使用模板独立冷却。

执行攻击模板时，[EnemyAttackState](scripts/actors/enemies/states/EnemyAttackState.cs) 每个物理帧推进一次移动并检查边界。冲刺招式负责设置速度，[EnemyChaseMovement](scripts/actors/enemies/movement/EnemyChaseMovement.cs) 在此状态下暂停追击和移动，防止重复推进。

调节冲刺手感时，先在敌人场景的具体招式上设置 `DashSpeedMultiplier`。直线段的速度为当前 `Enemy.Speed × DashSpeedMultiplier`。用连续物理帧的世界坐标差验证实际速度，分别检查落空距离和命中帧。

- 抓取和 OnePunch 按目标距离计算冲刺时间。抓取的 `DashDistance` 是上限，OnePunch 配置正值时按固定距离出拳。
- 踢击和砸击的最大距离由冲刺速度乘以 `DashDuration` 决定。砸击到达终点会提前收招，遇阻时保留 `ActiveDuration` 指定的攻击窗口。
- WaiterB 普通冲刺斩的曲线时长与 `DashCurveOffset / 冲刺速度` 成正比。强化版按 `OrbitDurationSeconds` 计时。弹球冲刺独立使用速度上限、下限和每秒衰减量。

### 开始、更新与退出

| 时机 | 现有抓取招式的处理 |
|---|---|
| 起手 | `CanStartCore()` 和检测触发路径都检查 `_postAttackCooldown` |
| 开始冷却 | 保留 `Enemy.AttackTimer` 中较长的剩余时间，有配置时进入 `CooldownStateName` |
| 冷却更新 | `_PhysicsProcess` 递减计时。如果其他攻击已经接管，停止旧计时并取消待退出标记 |
| 退出冷却 | `FinishCooldownState()` 只在角色仍处于本招冷却状态时主动切换状态，避免覆盖转身、冻结或其他攻击 |

新招式的时长、状态与中断策略按场景配置。测试正常结束、提前打断、抓取目标消失，以及冷却尚未结束时外部状态接管。

---

## 控制器冷却协调（Controller Coordination）

### 两层冷却

| 范围 | 配置与更新 | 调试入口 |
|---|---|---|
| 本招独立冷却 | `OnAttackFinished()` 写入 `GetCooldown()`，由 `Tick(delta)` 递减。控制器也会推进非活动子招式的冷却 | `CooldownRemaining`、`IsOnCooldown` |
| 该控制器的全局间隔 | `FinishControllerAttack` 正常结束时使用 `MinInterAttackDelay`，强制清除时归零。控制器在物理帧递减 | `InterAttackDelayRemaining` |

两项可以不同。例如近战独立冷却 2 秒，全局间隔 0.5 秒，经过 0.5 秒后其他合格招式就可起手，近战自身还需再等 1.5 秒。两者同时为零也不保证能立即出招，仍须核对队列、目标和起手条件。

### 控制器初始化与更新

1. `Initialize` 初始化子模板，读取权重与保底元数据，绑定检测区信号并尝试首次排队。
2. `_PhysicsProcess` 更新间隔，推进子招式冷却和执行中的攻击。条件变化可能淘汰排队招式。
3. `QueuedAttackTimeout` 大于零时，排队招式长期无法起手可触发超时处理。是否调整权重由控制器子类决定。
4. `ShouldBypassInterAttackDelay()` 可影响选招时机。真正起手还需检查 `CanStart()`，不能仅凭已有排队项推断可以出招。

### 调试方法

- 查看 `QueuedAttackName`、`QueuedElapsed`、`QueuedCanStart` 和 `GetAttackWeights()`，确认是否有合格候选。
- 将 `InterAttackDelayRemaining` 与子招式的 `CooldownRemaining` 分开查看。检测回调只请求起手，避免重复创建计时器。
- 对比信号、轮询和状态机三条入口的队列检查。攻势被打断后确认旧计时、阶段保持和绑定特效都已正确收尾。

---

## 常见问题

### 如何让伤害判定与动画同步？

先确认实际伤害来自模板还是独立特效。模板可启用 `RequireAnimationHitTrigger`，伤害特效还须选择合适的条目时机。参见[动画命中与特效时机](#1-动画命中与特效时机)。

### 如何实现多个攻击的优先级？

[EnemyAttackState](scripts/actors/enemies/states/EnemyAttackState.cs) 按顺序选择可起手的直接子模板。控制器内部的普通选招则先用 `IsAttackEligible` 过滤，再按 `attack_weight` 加权抽取。保底机制使用 `guarantee_interval` 与 `guarantee_priority`，可选资格还可通过 `IsAttackAllowed` 限制。起手检查与选招权重分开配置。

### 如何让导弹或激光追踪目标？

先确定目标在预热、出手还是飞行中更新。固定落点在约定时刻记录世界位置。持续追踪要由实际负责转向的节点读取经过验证的目标，处理目标离场、切换和失效。只给敌人转身不会改变已独立飞行的弹体。旧脚本可能直接查找玩家，逐项按[目标选择要求](EFFECT_STANDARD.md#attack-targeting)迁移。

### 多个相同攻击实例是否会冲突？

各实例有独立控制器。普通敌人之间可因同名攻击互相阻塞，部署与普通敌人之间仍需核对特效组。检查每次出手使用的发射者与锚点。

### 如何实现蓄力？

固定前摇使用 `WarmupDuration`。需要等到额外条件达成时使用 `ShouldHoldWarmupPhase()` 并约定超时或中断规则。若蓄力必须在起手前完成，先在具体招式维护进度，再通过 `CanStartCore()` 判断，不从独立计时器绕过控制器起手。

### 如何处理攻击被打断？

`Cancel()` 让进行中的模板返回空闲阶段并走结束清理。`Cancel(clearCooldown: true)` 还会清零模板冷却与 `Enemy.AttackTimer`，仅在机制明确要求时使用。另行检查控制器间隔、专用后置冷却和已生成世界特效的去留。

`OnAttackFinished()` 在正常完成和取消时都会执行。仅自然结束才触发的自眩晕、切入冷却状态等行为放在 `OnAttackCompleted()`，它在后摇结束、通用清理完成后调用。取消可能由状态退出触发，此时再次切换状态会跳过中途进入状态的退出清理。

伤害结算在进入普通受击前由 `SampleEnemy` 查询当前已登记的攻击模板，按命中阶段和伤害来源判断能否打断。符合条件时由模板取消招式、请求受击后的眩晕并接管受击。后续伤害广播不重复触发该打断。

---

## 文件位置

- [基础模板](scripts/actors/enemies/attacks/EnemyAttackTemplate.cs)
- [简单近战](scripts/actors/enemies/attacks/EnemySimpleMeleeAttack.cs)
- [冲刺斩](scripts/actors/enemies/attacks/EnemyDashSlashAttack.cs)
- [抓取与后置冷却](scripts/actors/enemies/attacks/EnemyChargeGrabAttack.cs)
- [攻击控制器](scripts/actors/enemies/attacks/EnemyAttackController.cs)

---

## 检查清单（新增攻击时）

- [ ] 按[攻击检查清单](EFFECT_STANDARD.md#attack-checks)核对当前招式及每层派生效果，记录尚未完成的迁移。
- [ ] 配置模板、控制器、攻击标识、时长、权重、动画和独立冷却。扩展条件使用 `IsPlayerInDetectionRangeCore()` 或 `CanStartCore()`。
- [ ] 分别验证触发区、起手盒和伤害区。测试留空、路径无效、不同父级变换、目标只进入身体检测区和只进入受击区。
- [ ] 明确每段的唯一结算位置。检查提前命中、重复帧、无命中帧、仅特效攻击和动画打断，确保无重复伤害。
- [ ] 分别验证出手者、目标、`DamageSource`、可伤阵营、自伤和伤害事件归属。检查诱饵生效与结束、目标切换、免疫目标、穿透反馈和拦截。
- [ ] 追踪完整生成链。检查多个同类单位同时出手、发射后目标失效、落地延迟、取消与卸载，不得错认其他实例或补发伤害。
- [ ] 检查独立冷却、全局间隔、排队超时及专用后置冷却，覆盖中途切换攻击和状态接管。

---

## 相关系统

- [效果统一规范](EFFECT_STANDARD.md#attack-context) 第十二至十七节规定新增攻击和旧攻击的迁移要求。
- [伤害分发系统](DAMAGE_DISPATCHER_SYSTEM.md) 说明伤害接收、阵营和自伤处理。
- [状态机](scripts/systems/fsm/StateMachine.cs)、[敌人基类](scripts/actors/enemies/SampleEnemy.cs) 与 [角色受击](scripts/core/GameActor.cs) 分别负责状态、当前敌人行为与角色侧判定。

---

## 每条特效的生成配置

旧计划中的模板级共享时机、锚点和阻塞组已经迁移到各条目。当前 [AttackEffectEntry](scripts/actors/enemies/attacks/AttackEffectEntry.cs) 继承 [EffectSpawnConfig](scripts/core/effects/EffectSpawnConfig.cs)。在 `Effects` 数组中逐条配置。

| 字段 | 当前行为 |
|---|---|
| `Scene` / `PropertyOverrides` | 实例化后、入树前应用导出属性覆盖。可用相对子节点路径指定现有节点的属性 |
| `SpawnTiming` | `OnWarmup`、`OnActive`、`OnAnimationHit` 或 `OnRecovery`。当前 `Inherit` 默认解析为 `OnActive` |
| `EffectOffset` | 未设置时使用零偏移 |
| `SpawnMarkerPaths` / `SpawnMarkerSelect` | 用 `NodePath` 配置锚点，先按模板、再按当前敌人根节点解析。支持顺序轮换或随机。无锚点时从敌人位置生成 |
| `FlipMode` / `OffsetFlip` | 分别控制特效节点翻转及锚点偏移翻转。已随骨骼镜像的锚点要避免二次翻转 |
| `SpawnToWorld` / `FollowTarget` | 分别决定挂载位置与是否跟随发射者或锚点，不能用于推断伤害归属 |
| `LifecycleBinding` | 控制结束阶段与模板绑定清理。独立世界特效还要管理自己的存续与取消 |
| `BlockedByFxGroup` / `UniqueGroup` | 参与选招阻塞，后者同时用于生成时查重 |

`SpawnEffectAtEnemy(timing)` 按指定时机过滤条目。省略参数会尝试生成全部条目，新增阶段钩子需明确时机，避免与基类重复生成。`OnAttackEffectSpawned` 在节点挂入后调用，依赖 `_Ready()` 的数据要在入树前传入。

### 回归验证

- [ ] 同一招的预警、弹体与枪口表现各自按配置时机、朝向和锚点生成。
- [ ] 在重复实例、不同命名和父级变换下检查锚点，验证阻塞组、生存期和卸载清理。
- [ ] 保存并重开场景，确认各条目独立配置和属性覆盖仍然生效。
