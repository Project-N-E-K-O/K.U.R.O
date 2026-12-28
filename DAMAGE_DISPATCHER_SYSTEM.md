# DamageDispatcher 伤害分发系统

## 概述

[DamageDispatcher](scripts/core/DamageDispatcher.cs) 提供单目标派发和区域扫描。**`DealDamage` 返回 `true` 不保证扣血，返回 `false` 也可能已通知穿透目标。** 非穿透弹可以用返回值决定是否消耗本次碰撞。伤害收益、击杀归属和击退各有独立判据。

本文记录当前实现与待迁移差异。新增和迁移攻击统一遵循 [EFFECT_STANDARD.md](EFFECT_STANDARD.md) 第十二至十七节的[攻击上下文](EFFECT_STANDARD.md#attack-context)、[选敌](EFFECT_STANDARD.md#attack-targeting)、[派生传递](EFFECT_STANDARD.md#attack-propagation)、[生命周期](EFFECT_STANDARD.md#attack-lifetime)、[结算](EFFECT_STANDARD.md#attack-resolution)与[验收](EFFECT_STANDARD.md#attack-checks)要求。[20 个可部署型号](EFFECT_STANDARD.md#friendly-roster) 的攻击已接入 [AttackContext](scripts/core/AttackContext.cs)。分发器本身不会自动补齐攻击来源、房间或清理归属。

## 两个核心方法

### DealDamage 单目标派发

```csharp
public static bool DealDamage(Node target, float damage,
	Vector2? origin = null, GameActor? attacker = null,
	DamageSource source = DamageSource.DirectAttack,
	TargetableFactions allowedFactions = TargetableFactions.All,
	bool allowSelfDamage = false,
	Area2D? attackerArea = null,
	Vector2? attackDirection = null,
	bool bypassDirectionCheck = false,
	float passThroughStunSeconds = 0f, PassThroughImpact impact = default)
```

从传入的碰撞节点向上检查父链。遇到 `AcceptsAttackContact == false` 的角色立即返回 `false`，方向预判与接收者解析也会拒绝该角色。其余节点按阵营筛选，跳过不符合的节点，再做方向判定。方向拒绝立即返回 `false`。通过后按表中顺序处理。

| 当前节点 | 当前行为 | 返回值 |
|---|---|---|
| `IAttackInterceptor` | 仅在伤害为正、未绕过方向检查、来源为 `DirectAttack` 或 `MeleeContact` 且允许命中 `Player` 时调用 `Intercept` | 接受拦截才为 `true`，其余为 `false`。到此结束，无角色伤害派发 |
| `IPassThroughHitReceiver` | 符合反馈区条件时调用 `OnAttackPassed`，传入取整伤害、攻击者、目标阵营、眩晕和冲击参数 | 始终为 `false`，不消耗子弹、不截断光束、不广播实际伤害 |
| `GameActor` | `attacker == null` 或禁止自伤且属于攻击者时继续向上查找。传了 `attackerArea` 时还要通过 `actor.IsHitByArea`，失败立即返回 `false` | 进入 `DealToGameActor` 后返回 `true`，不转发 `TakeDamage` 的返回值 |
| 其他带 `TakeDamage` 方法的节点 | 走 `DealViaCall`，仅对正数伤害调用 `TakeDamage(float)` | 进入该分支即为 `true`，未检查物件是否减耐久 |
| 父链耗尽 | 没有找到可处理的节点 | `false` |

角色伤害以 `Mathf.RoundToInt` 取整，结果小于等于零时连 `TakeDamage` 都不会调用。正数也可能被免疫、无敌帧或 `DamageIntercepted` 拒绝。其后由受击者的 `BeforeDamageAccepted` 依次检查免伤效果。B005 换位成功时返回 true，立即终止本段伤害，不发送攻击接受通知。换位失败继续正常结算。区分接触、接受伤害、结算和死亡时注意以下差异。

- [GameActor.TakeDamage](scripts/core/GameActor.cs) 的布尔值表示角色是否接受伤害。合并窗口内后续段可能延后结算，不能用调用前后的瞬时血量差判断。出手者的实例事件 `AttackAccepted` 在格挡和免疫判定通过后、合并扣血之前通知目标和伤害来源。A004 按此刻是否空场回电，避免收回后误领先前的命中奖励。
- 角色按合并窗口扣血和播放反馈，`DamageTakenDetailed` 与 `ContributionResolved` 逐段通知。每段有有效出手者时才由 [DamageEventBus](scripts/core/events/DamageEventBus.cs) 发布原始出手者和来源类别。投影被收回仍会结清已接受的伤害。`ContributionResolved` 的数值 ID 和玩家击杀资格在命中时保存，避免访问已释放的角色。详见[投影合击](EFFECT_STANDARD.md#投影合击)。
- 非角色的 `DealViaCall` 对正数伤害传入原始浮点值，随后调用 `GameActor.BroadcastDamage(null, attacker, intDamage)` 通知 `AnyDamageTaken` 的监听者。物件即使因冷却忽略伤害也会触发这次广播。该通道不会发布角色的 `DamageEventBus` 事件。

### DealDamageFromArea 区域扫描

```csharp
public static void DealDamageFromArea(Area2D area, float damage, GameActor? attacker,
	TargetableFactions allowedFactions = TargetableFactions.All,
	bool allowSelfDamage = false, float passThroughStunSeconds = 0f,
	System.Func<Area2D, PassThroughImpact?>? passThroughImpact = null)
```

两条路径共用本次调用的 `damaged` 集合，按接收者实例 ID 去重。返回类型为 `void`，集合记录的是已处理候选，不能据此统计实际受伤人数。跨帧、跨调用和多段攻击的去重由攻击自身管理。

1. 允许 `Player` 时**先检查玩家**。取 `player` 组首个节点，若是 `GameActor` 且通过 `IsHitByArea`、自伤和去重检查，直接以 `MeleeContact` 调用 `DealToGameActor`。此路没有单目标入口的空攻击者检查、方向筛选和拦截面遍历。`GameActor` 在 `DamageIntercepted` 中提供 `MeleeAttacker`，放行后转为 `DirectAttack` 结算。
2. **形状查询只使用一个形状**。优先取名为 `CollisionShape2D` 的子节点，无有效形状时尝试首个直接子级碰撞形状。按其全局变换查询 Area 和 Body，`IntersectShape` 上限为 32 条碰撞结果。掩码为零时此路径改用 `uint.MaxValue`。缺形状或物理空间会跳过查询，玩家前置判定可能已执行。
3. 查询结果**按接收者去重后逐个派发**。按碰撞节点排除自伤，以 `ResolveDamageReceiver` 找接收者，再用原始碰撞节点调用 `DealDamage`，来源为 `DirectAttack`，传入原攻击区和自伤开关。已去重的玩家不会重复受击。穿透目标可由 `passThroughImpact` 返回 `null` 跳过本次反馈，例如冲刺途中已命中同一目标。

`GameActor.IsHitByArea` 优先检查 `ResolvePreferredHitArea` 找到的受击区，没有有效受击区才检查身体。[SamplePlayer](scripts/actors/heroes/SamplePlayer.cs) 优先使用已导出的 `HitArea`。额外再用信号对同一次接触派发一次会绕过本次扫描的去重。

## 目标识别与自伤

### 阵营与碰撞层

`TargetableFactions` 是允许命中的目标集合。`All = Player | Enemy | WorldItem`。物理掩码决定哪些碰撞体能成为候选，阵营筛选只处理已经找到的节点。

| 节点组 | 标志 | 数值 |
|---|---|---|
| `player` | `Player` | 1 |
| `enemies` | `Enemy` | 2 |
| `world_items` | `WorldItem` | 4 |

- `GetFaction` 按表序取当前节点第一个匹配项。未加这些组的节点为 `None`，跳过该层阵营限制。带 `damage_receivable` 的节点也可越过该层阵营限制。因此传入 `TargetableFactions.None` 不能保证关闭伤害。这两种例外都不会使物理查询自动发现目标。
- `ResolveDamageReceiver(target, allowedFactions, collisionMask)` 只解析候选。它沿父链找拦截面、角色、穿透接收者或带 `TakeDamage` 的节点，不判断自伤、方向、免疫、存活、同房或实际扣血。可选掩码默认 `uint.MaxValue`，只用于已声明反馈区的特殊校验。
- 自动瞄准与首个目标截断要按[选敌规范](EFFECT_STANDARD.md#attack-targeting)排除 `CanBeAffected(null) == false` 的不可伤敌人。短暂无敌、护盾和延迟伤害仍需接收攻击。不要因识别出 `GameActor` 就把它当作可锁定敌人。

### WorldItem 的实际接收路径

| 类型 | 实际行为 |
|---|---|
| [DestructibleObject](scripts/items/world/DestructibleObject.cs) | 加入 `world_items` 和 `damage_receivable`，常从子级静态碰撞体解析到根节点。支持方向限制，`TakeDamage(float)` 检查可破坏性、剩余 HP 和伤害冷却 |
| [DestructibleStageController](scripts/environments/DestructibleStageController.cs) | 属于 `GameActor`，优先走角色分支。`DeclaredFaction` 可声明为 `Enemy`、`WorldItem` 或 `None`。声明为 `WorldItem` 时还加入 `damage_receivable`，已有 `HitArea` 补第 1 层。破壳动画期可拒绝伤害。子类可用 `AcceptsDamageFrom` 限制伤害来源，`OnShellBroken` 只通知受击推进的非终段 |
| [RigidBodyWorldItemEntity](scripts/items/world/RigidBodyWorldItemEntity.cs) | `TakeDamage(float)` 仅在 `Destructible` 开启时扣耐久。不可破坏物可单独开启 `HitFeedbackWhenIndestructible`，落稳后收到正伤害时按原冷却播放闪白、抖动和材质撞击音。机甲盾墙采用此配置，仍按物件接触挡弹 |
| [WorldItemEntity](scripts/items/world/WorldItemEntity.cs) | 基类只加入物件组，没有 `TakeDamage`。仅检测到普通掉落物的拾取区不足以使它成为伤害接收者 |

### BelongsToActor 与 AllowSelfDamage

`BelongsToActor(Node node, GameActor? actor)` 从节点自身沿父链按实例比较，空攻击者返回 `false`。脱离父链的投射物、同阵营单位和共享收益归属的角色不会自动被当作本人。

`allowSelfDamage` 默认关闭。`DealDamage` 只在角色分支检查归属，非角色动态调用、拦截与穿透分支没有同一层保护。`DealDamageFromArea` 在玩家前置判定和形状查询的碰撞节点处也检查归属。投射物若在碰撞回调提前排除自身，该处和最终派发都要使用同一个开关。允许自伤只解除这项限制，其余条件仍有效。

## 攻击模组入口

### 近战路径差异

| 当前入口 | 实际传递 |
|---|---|
| [EnemyAttackTemplate](scripts/actors/enemies/attacks/EnemyAttackTemplate.cs) 的 `DealDamage(area)` 和 `DealDamage(area, damageOverride)` | 检查区域有效性后向 `DealDamageFromArea` 传递 `Enemy`、`TargetableFactions`、`AllowSelfDamage`、`OnHitStunSeconds` 和 `AreaContact`。新增同类区域攻击优先复用这两个方法 |
| 默认 `OnAnimationHit → PerformAttackNow → SampleEnemy.PerformAttack` | [SampleEnemy](scripts/actors/enemies/SampleEnemy.cs) 收到伤害区、阵营及穿透反馈参数，但没有接收模板的自伤开关，分发时沿用 `false`。[EnemyMultiStrikeAttack.ExecuteStrike](scripts/actors/enemies/attacks/EnemyMultiStrikeAttack.cs) 只传区域和阵营，反馈参数也走默认值 |
| [PlayerAttackTemplate](scripts/actors/heroes/attacks/PlayerAttackTemplate.cs) 与 `SamplePlayer` 近战 | 模板临时设置 `CurrentAttackTargetableFactions`。角色先由 `IsValidAttackTarget` 排除本人并解析阵营，再由 `DealDamageToTarget` 直接调用 `TakeDamage`，按投掷武器及冷却情况区分 `ThrowableDirectAttack` 和 `DirectAttack`。非角色物件另经形状查询去重后调用 `DealDamage` |

**默认近战的自伤传递和玩家直接伤害路径待迁移。** 上表敌人路径适用于普通实例。绑定 `CombatProfile` 后，模板的默认直伤走 `PerformAttackNow → DealDamage → DealDeploymentDamage`，在各次命中帧复核房间、权限和实际接收者。自定义招式也可直接调用 `DealDamage`。飞行物、爆炸等派生攻击仍由自己的上下文结算。

`ResolveDeploymentContact` 区分三件事。合法接触通知 `OnDeploymentContact`，供盾冲等招式记录是否碰到目标。伤害是否受理由 `AttackContext.TryDamage` 返回。只有已接受且进入受击状态的目标才处理模板的击退和受击后眩晕。致死延迟可保留击退，免晕或致死不追加眩晕。抓取、持续控制与支援按技能条件分别判定，不能靠扣血量推断成功。

### 攻击者与派生物

声明 `SupportsCombatProfile` 的 [SampleEnemy](scripts/actors/enemies/SampleEnemy.cs) 的新实例可在入树前通过 `ConfigureCombat` 绑定一次 `AttackProfile`。攻击模板在出手时创建 `AttackContext`，区分实际出手者 `Attacker` 与收益归属 `Beneficiary`。普通实例沿用各级场景配置。受限实例还要用 `Allows` 复核实际接收者、同房与部署权限，保护主人、同伴和其他投影。`damage_receivable` 与未分类节点不能越过部署权限。玩家投影击杀沿用玩家的精英进度，攻击事件仍属于投影。

受限部署的近战与区域攻击可用 `AttackContext.TargetsInArea` 或 `TargetsInShape` 按实际受击形状筛选角色，再用 `TryDamage` 对角色结算。后者调用 `DealDamage(..., requireAcceptedDamage: true)`，角色分支返回实际的 `TakeDamage` 接受结果，适用于需要先接受伤害再施加控制的攻击。其他调用默认保持原有的接触返回值。接受伤害后仍可能等待合并结算。

- [EnemyBullet](scripts/fx/EnemyBullet.cs) 使用传入的上下文，缺失时只尝试从显式传入的 `SampleEnemy` 创建。仍缺失或已取消时回收，禁止猜测同级攻击者。受限射击用部署阵营替换原瞄准阵营，补入目标身体与受击区碰撞层。飞行时更新瞄准，失去目标后保持当前速度，接触时另查实际接收者。
- [投掷物](scripts/actors/enemies/attacks/EnemyThrowProjectile.cs) 在发射时锁点。[EmojiBoomEffect](scripts/effects/EmojiBoomEffect.cs) 应用实例覆盖后，经 `AttackContext.TryBind` 在子效果入树前传递上下文和真实来源。[SecondaryEffectSpawner](scripts/effects/SecondaryEffectSpawner.cs) 同样在入树前绑定并继承清理登记。受限链路拒绝仅实现 `IAttackerProvider`、未实现 `IAttackContextReceiver` 的攻击物。

## 方向、穿透反馈与击退

### 方向与拦截

投射物用 `AreaEntered` 和 `BodyEntered` 收集碰撞时，两路共用一次命中状态。用 `ResolveDamageReceiver` 确认实际接收者，向 `DealDamage` 传入原始碰撞节点、攻击区和飞行方向。非穿透弹收到 `false` 时继续飞行，收到 `true` 后再标记已命中并回收。穿透弹按接收者实例和命中间隔另行去重。

`IDirectionalDamageReceiver` 优先使用传入的 `attackDirection`，未提供时用 `origin`。两者都缺失时拒绝。飞行攻击应传实际速度方向，避免弹体深入屏障后仅凭位置误判来向。全向爆炸需要忽略方向时显式传入 `bypassDirectionCheck = true`，这同时使临时拦截面不消费攻击。单填 `AreaEffect` 不会跳过方向判定。

`AcceptsAttackDirection` 供光束等预判方向是否被拒绝。没有找到接收者时也可能返回 `true`，不会调用 `Intercept`。先解析接收者，确认可遮挡，再决定截断位置。穿透反馈目标不能作为遮挡物。

### 穿透反馈

- 第 23 层 `PassThroughFeedback` 用于反馈区。直接监听重叠或自己发起物理查询的攻击，在原掩码确定后调用 `IncludeFeedback`，仅当掩码非零且允许 `Player` 时追加该层。地形遮挡、索敌和拦截查询不追加此层。
- `ResolveDamageReceiver` 从 Area 解析声明了 `FeedbackArea` 的接收者时，只认该实例，且要求仍归该接收者所有、未排队删除。掩码校验使用 `FeedbackArea.CollisionLayer | FeedbackBodyLayers`。后者默认取接收者自身的物理层，非碰撞节点默认取零。独立组件可声明兼容的原攻击层，不必把反馈区放入实体层。派发时保留原始碰撞节点和实际攻击者。`AcceptsAttackDirection` 在合法反馈接收者处结束检查，允许反馈后继续穿透，外层角色仍可拒绝实际攻击接触。
- 位置型爆炸和突进可以用 `NotifyPassThroughHits`。它要求取整后伤害为正、允许 `Player`、攻击者有效且在树内。只查询反馈层，再用调用方提供的精确重叠条件过滤并在本次查询去重。`PassThroughImpact` 携带方向、距离、时长和减速。直接攻击与近战接触还可读取攻击者的 `SlowOnHitEffect`。
- [P2CompanionController](scripts/companions/P2CompanionController.cs) 另行检查来源与状态，敌人来源须在同一世界和房间。投影期间仅对符合条件的敌人正伤害播放干扰反馈。普通受击可处理眩晕、位移和减速。持续区域可参考 [AreaHitFeedback](scripts/effects/AreaHitFeedback.cs) 的间隔控制，避免按 `DealDamage` 返回值反复通知。详见 [P2 技能系统](P2_SKILL_SYSTEM.md)。
- [ReplicaFeedbackArea](scripts/builds/replica/ReplicaFeedbackArea.cs) 仅在核心成功部署时安装。玩家分身按本体受击区复制形状，敌人投影跟随自身型号的受击区和形态切换。反馈区只占第 23 层，兼容本体身体和受击区的原攻击层。同房、允许命中玩家、来源是未绑定友军配置的敌人且取整伤害为正时，调用 `HologramVisualEffect.PlayHit`。投影不扣血、不受控制、不替本体挡住攻击。装备 A005 时同一次有效接触还会通知投影核心按共享间隔扣电。回归入口为 `scripts/tests/RunReplicaCoreChecks.ps1 -Feedback`。
- [型号配置](scenes/builds/replica/ReplicaModels.tres) 中仅错乱 AI 一阶段启用 `UseDisabledHitShapeForFeedback`。该型号常驻免伤，保留其唯一受击形状的禁用状态，只启用反馈副本。其余型号按受击形状实际启用状态同步，保留临时免疫和变形切换。

### 击退时序

伤害派发后，对实际受击角色调用 `ApplyKnockbackDisplacement(direction, distance, duration)`。角色内部检查倒地、死亡阶段、强制位移免疫和 `AllowsKnockback`。[MainCharacter](scripts/actors/heroes/MainCharacter.cs) 在这一步消费本次受击许可。不要自行用 `IsHitInvincible` 判断，也不要提前消费许可。需要同步冰冻位移时，先只读 `HasPendingHitKnockback`，再发出位移请求。穿透目标只走反馈参数。信号回调可对照 [EnemyWaiterA02ProjectileInstance](scripts/actors/enemies/attacks/EnemyWaiterA02ProjectileInstance.cs)，光束去重可对照 [LaserBeamUltimate](scripts/fx/LaserBeamUltimate.cs)。

## 同房、取消与范围爆炸

`DamageDispatcher` 不检查房间、不管理攻击物生命周期，也不取消已排队的回调。攻击方需在选敌、实际结算与继续派生时遵循[生命周期规范](EFFECT_STANDARD.md#attack-lifetime)。以下是目前两种不同的处理路径。

### 敌人世界攻击物

[EnemyAttackLifetime](scripts/fx/EnemyAttackLifetime.cs) 的 `Track` 登记有效 `SampleEnemy` 的实例 ID，`Inherit` 从来源或祖先复制登记。来源退场后仍可按 ID 清理。`Clear` 先对匹配的攻击物标记取消、停用处理并隐藏可视节点，再排队释放。敌人退场与主动清场是两个不同事件，详见[挑战房系统](CHALLENGE_ROOM_SYSTEM.md)。

普通出手者退场后，已独立发射的攻击可继续。普通 `EmojiBoomEffect` 提前退树且父节点仍在树内、未排队删除时可能补爆。显式取消、受限部署与探照灯均不触发退树补爆。受限部署在 `AttackProfile.Cancel` 或出手者退树时清理已登记攻击物，出手者或主人失效、离开出手房间也会使上下文判定为已取消。

[BoomDmgEffect](scripts/effects/BoomDmgEffect.cs) 在延迟执行、逐目标派发和击退前复核退树、节点及祖先排队删除、清理标记和上下文取消状态。已被角色接受的伤害仍按原合并窗口结算。

### 探照灯机关与普通爆炸的区别

[SearchlightAlarm](scripts/environments/SearchlightAlarm.cs) 将本房玩家和范围传给显式绑定的攻击组件。[AlarmThrowAttack](scripts/environments/AlarmThrowAttack.cs) 创建 [RoomBlastSource](scripts/fx/RoomBlastSource.cs)，注入投射物并以 `ConfigureFlight(target)` 指定落点。`Cancel` 先标记来源取消，再停用并回收效果子树。这类 `EmojiBoomEffect` 提前退树不补爆。`BoomDmgEffect.Execute` 对该来源复核 `Active` 和爆点是否仍在范围内。

机关投出的茶壶复用 [SlowHitAreaEffect](scripts/effects/SlowHitAreaEffect.cs)。区域与来源须仍在本房有效，身体接触只对绑定的玩家结算伤害和减速。穿透反馈复核反馈区是否仍在房内。退出茶渍或撤销效果时仅移除此区域的减速。普通敌人和部署区域仍沿用各自的目标规则。

| `BoomDmgEffect` 当前分支 | 普通来源 | `RoomBlastSource` |
|---|---|---|
| 角色 | 取首个玩家和 `enemies` 组候选，按允许阵营和角色位置做椭圆判定，来源为 `DirectAttack` | 玩家取绑定实例，逐目标检查 `Contains`，来源为 `AreaEffect` |
| 穿透反馈 | 使用 `AreaEffect`，按反馈区位置复核椭圆和 `SameRoomOnly` | 使用 `AreaEffect`，按反馈区位置复核椭圆和 `Contains` |
| 物件 | 按 `WorldItemCollisionMask`（默认第 1 层）查询圆或近似椭圆与碰撞形状的接触，以 `AreaEffect` 派发并绕过方向检查 | 派发前还对实际碰撞节点检查 `Contains` |

[原版爆炸资源](resources/effects/BoomDmgEffect.tscn) 仍为全阵营且允许自伤。关闭自伤后，角色和物件均排除出手者及其子节点。普通 `SameRoomOnly` 覆盖爆点、接收者和实际碰撞节点。有效来源的角色伤害走 `DealDamage`，仅普通来源缺失或已释放时保留直接 `TakeDamage` 的兼容路径。普通投手已经释放时，爆炸从 `AttackContext` 取出手时记录的 `OutgoingDamageMultiplier`，按角色的取整规则应用一次，避免漏乘或引用失效对象。

受限爆炸将覆盖后的阵营与部署权限取交集，自伤须双方均允许。角色经 `TargetCollisionMask` 局部查询，再按中心点复核椭圆，和物件共用接收者实例去重。仅允许 `Enemy` 的部署不会因爆炸预制体默认 `All` 而误伤玩家或家具。其余型号及旧攻击路径仍需逐项[验收](EFFECT_STANDARD.md#attack-checks)。
C001 与 C004 的额外伤害在 `GameActor.TakeDamage` 读取当次部署的 `AttackProfile.DamageMultiplier`，和原有出伤倍率合并后统一取整。近战、子弹和派生爆炸按实际命中时刻计算。只对允许命中的敌方角色生效，不改变治疗、自伤、玩家和共享资源。特效不要再次乘算。
