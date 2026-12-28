# 效果统一规范

## 核心原则

**新增或迁移攻击时，调用方提供真实来源和战斗目标，攻击物保留本次出手的权限，实际接收者按自己的状态决定能否受伤或受控。** 通用效果不得按角色名、场景层级或组内顺序猜测实例。按型号、招式或房间变化的参数由 Inspector 或资源配置。

| 开发任务 | 先读 |
| --- | --- |
| 制作单个效果 | 第一至八节及第九节检查清单 |
| 复用敌人、武器或投影 | [十二 · 攻击上下文](#attack-context) · [十三 · 目标选择](#attack-targeting) |
| 生成子弹、落点物或持续区域 | [十四 · 派生传递](#attack-propagation) · [十五 · 生命周期](#attack-lifetime) |
| 接入控制、击杀奖励和构筑 | [十六 · 命中与结算](#attack-resolution) · [十七 · 验收](#attack-checks) |

**实施状态**　[战斗测试控制台](scripts/environments/EnemySpawnConsole.cs)可将 15 种常规非 Boss 和 5 种 RogueAI 作为友军部署，见[型号与招式差异](#friendly-roster)。普通实例沿用场景配置。[ReplicaCore](CORE_DELIVERY.md#replicacore) 已接入双投影、扫描及共享电池。已开放[通用投影卡 A001–A006、玩家投影卡 B001–B007 和敌人投影卡 C001–C007](CORE_DELIVERY.md#通用投影卡)。

[伤害分发指南](DAMAGE_DISPATCHER_SYSTEM.md)说明调用接口，[敌人攻击模板指南](ENEMY_ATTACK_TEMPLATE_GUIDE.md)说明选招与攻击阶段，[接口指南](INTERFACE_GUIDE.md)说明来源注入。共享战斗规则在本文维护。

---

## 一、目标状态与免疫检查

### 1. CanBeAffected(effect) — 角色级条件免疫

[GameActor](scripts/core/GameActor.cs) 默认返回 `!IsDowned`。[主角](scripts/actors/heroes/MainCharacter.cs) 坠落时还会拒绝受影响。目标可以覆写此方法，按效果类别或当前状态放行。

- 普通伤害与自动伤害选敌检查 `CanBeAffected(null)`。
- 附加状态通过 `ApplyEffect(effect)` 检查具体效果。有些目标拒绝普通伤害，却可以接受特定眩晕，不能用一次伤害筛选代替所有效果的权限判断。

### 2. ActiveImmunities — 分类型与阶段的免疫

```csharp
public ImmunityFlags ActiveImmunities { get; set; }
```

| Flag | 阻塞内容 |
|------|---------|
| `Stun` | 拒绝冻结状态，当前由 `FreezeEffect` 在应用时检查 |
| `ForcedMovement` | 强制位移，包括击退和引力牵引 |
| `SpeedSlow` | 减速效果 |
| `WarmupSuperArmor` | 预热阶段霸体：Warmup 期间受伤害不进入受击硬直 |
| `ActiveSuperArmor` | 生效阶段霸体：Active 期间受伤害不进入受击硬直 |
| `RecoverySuperArmor` | 恢复阶段霸体：Recovery 期间受伤害不进入受击硬直 |
| `ThrowableDamage` | 免疫投掷武器伤害（ThrowableDirectAttack + ThrowImpact） |
| `NonThrowableDamage` | 免疫所有非投掷伤害（仅 Throwable 来源可穿透） |

完整分类见 [ImmunityFlags](scripts/core/ImmunityFlags.cs)，其中坠落免疫独立于眩晕与强制位移。伤害、击退、眩晕、减速分别检查相应许可。抗击退的目标仍可受伤。

### 3. 死亡、倒地与延迟执行

**现状**　`TakeDamage` 内部拒绝倒地、死亡中及已死亡的目标。`ApplyEffect` 只调用 `CanBeAffected(effect)` 再交给 [EffectController](scripts/core/effects/EffectController.cs)，没有同等的通用死亡检查。部分类型仍在效果内部检查免疫，见 [FreezeEffect](scripts/core/effects/FreezeEffect.cs)。

**迁移要求**　对活体发起的攻击和状态效果，在候选入选、延迟回调和最终应用时检查实例仍有效、未排队释放、所属房间与当前状态仍允许。已接受的致死击退按第四节处理。原有死亡演出与结算沿用原流程。

---

## 二、两种效果模式

### 模式 A：命中触发型（DamageEventBus）

使用 [DamageEventBus](scripts/core/events/DamageEventBus.cs) 的 `SubscribeWithSource` 订阅伤害结算，移除时用 `UnsubscribeWithSource` 退订。仅需宿主直接攻击的效果应同时核对 `attacker == Actor`、允许的 `DamageSource` 和实际目标，避免由追加伤害递归触发。

命中后给实际接收者施加效果可参考 `SlowOnHitEffect`。需要在本体挥空时仍生效的投影攻击，从出招有效帧取得攻击数据，不能靠结算事件重建一次出手。

### 模式 B：区域扫描型（IntersectShape / Area2D 信号）

新范围效果用 `IntersectShape` 或 `Area2D` 信号发现候选。禁止遍历整个敌人组或玩家组代替局部命中检测。按来源清理已登记的攻击物与寻找受击对象是不同操作。

```csharp
// hitShape 是配置的 CollisionShape2D，查询与画面使用同一实例的完整世界变换。
if (hitShape.Shape == null || hitShape.Disabled) return;
var query = new PhysicsShapeQueryParameters2D
{
	Shape = hitShape.Shape,
	Transform = hitShape.GlobalTransform,
	CollisionMask = TargetCollisionMask,
	CollideWithAreas = true,
	CollideWithBodies = true
};
var candidates = spaceState.IntersectShape(query);
```

`TargetCollisionMask` 通过 `[Export(PropertyHint.Layers2DPhysics)]` 或场景碰撞配置提供。按需要选择身体、受击区或两者。查询结果可能同时包含同一角色的身体和多个子区域，先解析实际接收者，再按第十六节去重。

| 类别 | 当前常用身体层掩码 | `TargetableFactions` 位 |
| --- | --- | --- |
| 玩家 | 4（层 3） | 1 |
| 敌人 | 2（层 2） | 2 |
| 世界物件 | 取决于物件的实体与区域配置 | 4 |

**物理层负责发现候选，伤害阵营负责筛选权限。** 受击区与身体层可以不同。玩家的两个数字就不同，禁止直接把阵营枚举转成碰撞掩码。使用信号时同样需要检查权限。

### 区域效果的目标判定

| 路径 | 需要保留的行为 |
| --- | --- |
| [BoomDmgEffect](scripts/effects/BoomDmgEffect.cs) | 普通与受限攻击均局部查询，按角色中心点判断椭圆，保留出手时的房间。物件按形状相交，保留穿透反馈与方向性屏障的爆炸例外 |
| [DiscoFlashStunEffect](scripts/effects/DiscoFlashStunEffect.cs) | 局部候选再查眩晕许可，不要求先造成伤害 |
| [SoundWaveEffect](scripts/effects/SoundWaveEffect.cs) | 复核扇形范围，角色与物件各按实际接收者去重 |
| [TeleportStrikeEffect](scripts/effects/TeleportStrikeEffect.cs) | 同房胶囊查询，再复核目标到整条线段的距离 |

### WorldItem 的物理检测

物件可通过交互区、刚体或静态碰撞子节点进入查询。沿实际碰撞对象的归属解析接收者，使用 `DamageDispatcher.ResolveDamageReceiver` 及物件自身声明的能力。交互区被扫到不代表能造成伤害。不得因为根节点未进入查询就改为遍历全场物件。

### WorldItem 阵营的伤害接收

`TargetableFactions.WorldItem` 使用既有阵营过滤与目标的伤害接收入口：
- `DestructibleObject`：有 `TakeDamage(float)` 接口（HP/摧毁），StaticBody2D 在层 1 → 可被伤害
- `DestructibleStageController` 声明 WorldItem 后仍走 GameActor 伤害入口，保留阶段、生死门及伤害免疫。延迟爆炸在分发前以攻击上下文保留的出手者检查 `AcceptsDamageFrom`，避免出手者退树后丢失来源限制。例如[左罐](scripts/environments/CannonJar.cs)拒绝本房 Cannon 的爆炸，玩家造成的同类爆炸仍可推进外壳。
- `RigidBodyWorldItemEntity`：有 `TakeDamage(float)`，由自身 `Destructible` 和耐久规则决定是否扣血；普通不可破坏掉落物不受伤害。
- `WorldItemEntity`：无 `TakeDamage` → `ResolveDamageReceiver` 解析不出伤害接收者，保持免疫。

因此物理检测到 WorldItem 不等于可被打碎；伤害、拾取和引力吸引分别由各自能力守门。

---

### 场景根节点类型规范

| 效果类型 | 根节点 | 继承 | 应用路径 |
|---------|--------|------|---------|
| 逻辑效果（眩晕/DOT/Buff/击退） | `Node` | `ActorEffect` | `ApplyEffect` → EffectController |
| 世界生成效果（爆炸/投射物/区域） | `Node2D` | `Node2D` 或子类 | `SpawnSingleEffect` → world |
| **全局反馈（震屏/全屏闪烁/时间缩放）** | `Node2D` | `Node2D` | `SpawnSingleEffect` → world（不需要定位，落点无所谓） |

- `Node` 根的效果不需要世界坐标，挂载在 GameActor 下由 `EffectController` 管理生命周期
- `Node2D` 根的效果需要 `GlobalPosition` 定位，走 `SpawnSingleEffect` 的世界生成路径
- 全局反馈虽然不需要坐标，但**必须与"世界效果"同族（`Node2D` 自管理）**：它天然是"一次性指令"，
  挂在 `ActorEffect` 下会吃到 `EffectController` 的 **EffectId 去重**（同一时间窗内多次震屏只生效一次）
  与 **Actor 生命周期绑定**（施放者的生死不该取消已安排的反馈）。参考实现：`CameraShakeEffect`
- **禁止混用**：`ActorEffect` 子类用 `Node2D` 根会导致坐标失效，`Node2D` 脚本用 `Node` 根会导致 Godot 类型错误

### 世界效果与逻辑效果

依据效果的定位和生命周期选择承载节点。需要世界位置的攻击物在世界节点下运行。只改变宿主状态的效果由宿主管理。

| 基类 | 根节点 | 生命周期 | 用途 |
|---|---|---|---|
| `ActorEffect` | `Node` | `EffectController`（EffectId 去重、Tick、Actor 绑定） | 纯逻辑 Buff/Debuff：眩晕/减速/DOT/属性修改 |
| `Node2D` + `IAttackerProvider` | `Node2D` | 自管理（`_Ready`/`_Process` Duration 到期销毁 + `_ExitTree` 兜底清理） | 世界效果：区域伤害/爆炸/落点效果 |

**已改造效果**（从 `ActorEffect + IWorldSpawnable` → `Node2D`）：

| 效果 | 说明 |
|---|---|
| BriefcaseOpenEffect | 公文包落点生成护盾/攻击模块 |
| EmojiBoomEffect | 表情炸弹落点爆炸 |
| StunEnemiesEffect | 区域眩晕（烟雾弹） |
| BlackHoleEffect | 重力手雷黑洞 |
| SlowHitAreaEffect | 地面减速/伤害区域（茶壶/尖刺） |

多个投掷物分别生成世界效果，避免由同一宿主的 `EffectId` 去重。世界效果自行管理正常结束，主动取消、来源离场和房间卸载的规则见[第十五节](#attack-lifetime)。

`SpawnThrowDestroyEffects` 与 `EnemyThrowProjectile` 的世界效果分支通过 `IAttackerProvider.Attacker` 注入实际来源。派生时还要传递权限和取消归属，见[第十四节](#attack-propagation)。

---

### 引力牵引能力

`BlackHoleEffect` 已通过 `IntersectShape` 发现目标，沿碰撞体父链解析受损物、家具和普通 Actor，并按对象去重。

- `IGravityPullable` 由 `DestructibleStageController` 和 `RigidBodyWorldItemEntity` 实现；`AllowGravityPull` 与伤害阵营、普通击退独立。
- 受损物默认关闭，仅 Gate 场景开启；家具默认开启，持有、投掷、回弹、销毁及散落未停稳期间拒绝牵引。
- Actor 牵引走 `GameActor.ApplyGravityPull`，检查生死门和 `ForcedMovement` 免疫；家具通过自身入口同步根节点与冻结刚体，并扫掠环境碰撞。
- 黑洞伤害继续通过 `DamageDispatcher`，关闭吸引不阻止伤害；不改变 WorldItem 的基础判定规则。

### 可破坏物的分档反馈

- `shaders/destroy_somke.tscn` 使用 `DestroySmokeEffect`，保留原场景路径、UID、`SelectedLitterParts` 和 `ShowLargeSmoke`。碎片从候选池逐块随机抽取，可重复同一种，总数由档位唯一决定；旧嵌入场景的 `DisplayCount` 仅保留读取兼容，不再参与计数。玻璃变体继续沿用原脚本。
- 该场景只提供视觉反馈：烟雾、随机主体碎块、短促的通用 `Sparks`、可选的 `ImpactFlash`。不包含伤害、碰撞、掉落、震屏或暂停逻辑；震屏继续单独通过既有效果条目配置。
- 破坏闪形使用独立的 `destruction_flash.png`。`SmashEffect.png` 是震地攻击后的地板破裂素材，禁止用于通用物体破坏闪形。
- `IDestructionVisualEffect.ConfigureDestruction(Rect2)` 接收来源的世界美术范围；`DestructionVisuals` 优先使用指定主体 Sprite（家具的 HitFlashSprite、墙体的 Visuals/Wall），兜底合并普通美术，排除影子、描边自身和粒子。必须读取当前全局变换，包含偏移、父级缩放、翻转及投掷刚体位置；不改变物体摆放。
- 家具的投掷销毁与受损销毁、DestructibleObject、DestructibleWall、服务员投掷物均在入树前注入范围并设置最终位置。未实现该接口的效果不读取物体范围；TopLevel 效果直接使用世界坐标。
- 家具通过 `IDestructionTierEffect` 传入原始 `ItemDefinition.Tier`（编辑器中的 ThrowTier），不读取构筑修饰后的有效投掷档位。`TierOverride` 优先于来源档位；没有档位的对象使用 `FallbackTier`，默认 Medium。可破坏隔断通过效果条目显式指定 Large。
- 根节点的 `SmallProfile/MediumProfile/LargeProfile` 分别配置三档：碎片 **3/5/7** 块，烟雾 **3/4/5** 团；烟雾寿命 **0.35/0.6/0.9** 秒，生成持续时间 **0.02/0.05/0.1** 秒。低档分布更集中、烟团更小、消散更快；数量和范围不从贴图面积推算。
- 烟雾的 `SmokeSpread` 默认120×90 / 240×150 / 390×240像素；`SmokeSpeedRange` 默认80–150 / 110–200 / 140–260像素/秒，以径向速度持续向外扩散，避免随机运动反而挤回中心。扩散范围、速度与单团烟雾尺寸分开设置。
- 碎片保留原节点 Scale=(10,10)、原材质 ScaleMin=0/ScaleMax=0.5、尺寸曲线及随机旋转，不按贴图宽度或家具等级缩小。碎片集中从 `DebrisLaunchArea`（默认12×8像素）发射，方向朝世界上方，在 `DebrisSpreadAngle` 内随机偏向左右，并按 `DebrisSpeedRange` 随机初速度；`DebrisGravity` 向下、不施加阻尼，形成先上抛再散开下落的抛物线。初速度抵消发射器缩放，避免原 Scale=10 使速度放大十倍；`DebrisLifetime` 留出上升与下落时间，三档默认1/1.2/1.35秒。
- `AutoFitSource` 只从来源范围读取中心与横纵方向；横纵方向只影响发射区域形状，不旋转世界向上的抛出方向。`SizeOverride`（两个轴均大于0）覆盖发射区域，`CenterOffset` 修正中心，不改变计数或碎片尺寸。无来源时使用根节点位置和所选档位的范围。Sprite.GetRect 包含贴图透明留白，有大量留白时可手动修正中心。
- `SmokeSizeMultiplier/SmokeDelay`、`ShowDebris/BurstStrength`、`ShowSparks/SparkCount/SparkSizeRange/SparkSizeMultiplier/SparkLifetime/SparkColor`、`ShowImpactFlash/FlashDuration/FlashSizeMultiplier` 可在根节点或 `ItemEffectEntry.PropertyOverrides` 配置；档位资源单独控制烟雾尺寸、分布与寿命。
- Sparks 三档分别3/5/7条、寿命0.35/0.4/0.45秒，发射范围70×50 / 120×80 / 180×120像素，径向速度160–240 / 200–300 / 240–360像素/秒；避免初速度随节点Scale放大。保留场景的节点缩放，三档统一使用材质尺寸区间0.8–2.0，乘以 `SparkSizeMultiplier`；前段保留尺寸与不透明度，再缩小淡出。根节点 `SparkCount/SparkLifetime` 为0时使用档位配置，大于0时显式覆盖；关闭通过 `ShowSparks`。使用普通透明混合，不默认表现为发光金属火星。
- 每个实例修改前复制粒子材质；关闭的层同时关闭发射。等待实际参与播放的粒子完成及闪形结束后释放根节点，按最长粒子寿命保留超时兜底；`AutoFree=false` 可保留实例并用 `ReRandomizeDisplay()` 重播。
- 独立对照预览：`scenes/tests/DestroySmokePreview.tscn`，空格重播，用户命令行参数 `--sparks-only` 仅显示Sparks；回归检查：`scenes/tests/DestroySmokeProbe.tscn`。测试入口不挂载到正式关卡。

## 三、伤害统一通过 DamageDispatcher 分发

新增外部攻击效果从 [DamageDispatcher](scripts/core/DamageDispatcher.cs) 分发伤害。一次结算选择一种入口，避免同时按区域和单目标重复扣血。

```csharp
// 已有合规攻击区域时，交给区域入口发现并去重。
DamageDispatcher.DealDamageFromArea(area, damage, attacker, factions, allowSelfDamage);
```

```csharp
// 已有具体碰撞目标时，保留本次攻击的来源、方向和权限。
bool handled = DamageDispatcher.DealDamage(target, damage, origin, attacker, source,
	factions, allowSelfDamage, attackDirection: direction);
```

`handled` 只说明这次接触的分发结果。拦截可能返回 `true`，穿透反馈可能返回 `false`。结算、奖励和是否截停攻击分别判断，详见[第十六节](#attack-resolution)和[分发系统](DAMAGE_DISPATCHER_SYSTEM.md)。

**区域入口的适用边界**　现有 `DealDamageFromArea` 在允许打玩家时会优先查询组内首个玩家，且没有逐目标的房间、主人或部署权限参数。需要这些限制的攻击，先做局部查询并校验每个实际接收者，再走单目标派发。未补齐这些检查前，不能只换阵营参数就把旧区域调用用于投影。

**待迁移**　部分爆炸、玩家普攻、持续伤害和暴击追加仍直接调用 `TakeDamage`。先辨明是发现新目标，还是对已授权的目标结算后续伤害。迁移时保留来源分类、已附着目标、合并窗口和递归保护，禁止为补齐参数而把攻击者改成受击者。地形坠落和脚本清场沿用各自的专用入口。

---

## 四、击退：只走 GameActor.ApplyKnockback / ApplyKnockbackDisplacement

### 两个入口（都在 `GameActor` 上，都带 `ForcedMovement` 免疫门）

| API | 语义 | 典型场合 |
|-----|------|---------|
| `ApplyKnockback(dir, speed)` | **速度制**：直接给一次速度，由受击状态自行衰减 | 光束/接触这类"一下弹开"的小位移 |
| `ApplyKnockbackDisplacement(dir, distance, duration)` | **位移制**：指定"推多远、多久推完"，受击状态在时长内匀减速滑完 | 特效 / 爆炸 / 子弹等需要**可预期距离**的场合（当前主流写法，20+ 处） |

不得直接向受击者的 `Velocity` 写入击退。方向取本次实际出手点、弹道或落点，投掷物遵循[投掷道具生命周期](THROW_ITEM_LIFECYCLE.md)第七节。

### 玩家击退许可由 API 内部消费

[MainCharacter](scripts/actors/heroes/MainCharacter.cs) 在接受伤害后记录本次命中的击退许可。无敌帧、完全格挡、倒地或忽略受击硬直时可能没有许可。对同一有效命中按招式请求一次击退，[GameActor](scripts/core/GameActor.cs) 通过 `AllowsKnockback()` 检查许可。玩家实现会消费 `ConsumePendingHitKnockback()`。

```csharp
// 已确定该次命中应请求击退，位移由接收者裁决。
target.ApplyKnockbackDisplacement(direction, distance, duration);
```

- 攻击方不得自行消费许可，也不得用受击前后读取的 `IsHitInvincible` 推断这次是否允许击退。命中本身就可能开启无敌帧。
- 如需联动冰冻期间的外部位移，只能在调用前读取 `HasPendingHitKnockback`。这个标记只代表本次许可，仍须遵守目标的强制位移免疫。
- 击退请求示例见 [KnockbackOnAttackEffect](scripts/effects/KnockbackOnAttackEffect.cs)。同一段重复控制如何合并见[第十六节](#attack-resolution)。

> 致死一击仍可在 `IsDyingDeferred` 窗口内完成自身的击退。进入 Dying 后窗口关闭。不能因为死亡标志已置位而跳过已获准的致死击退，也不能据此允许新的命中。

---

## 五、效果应用：只走 GameActor.ApplyEffect

```csharp
// GameActor.cs
public void ApplyEffect(ActorEffect effect)
{
	if (!CanBeAffected(effect)) return;
	EffectController?.AddEffect(effect);
}
```

外部状态通过接收者的 `ApplyEffect` 申请，禁止绕过目标直接向 `EffectController` 添加、直接切换对方状态机或写入玩家专属的冻结状态。通用调用方负责实例、房间、存活条件和行为权限，接收者及具体效果负责条件免疫和类型免疫，详见第一节。

---

## 六、命名规范

| 禁止 | 正确 |
|------|------|
| `enemy`、`_enemy` | `target`、`actor` |
| `capturedEnemy` | `capturedTarget` |
| `EnemiesLayerMask` | `TargetCollisionMask` |
| 注释中的"敌人" | "目标" |

---

## 七、角色接收入口速查

| 现有方法或属性 | 使用者与语义 |
| --- | --- |
| `GameActor.TakeDamage` | 伤害接收端。检查目标状态、免疫、伤害拦截及合并。外部攻击从第三节进入 |
| `GameActor.ApplyEffect` | 申请附加状态，调用 `CanBeAffected(effect)` 后交给效果控制器 |
| `GameActor.ApplyKnockback` / `ApplyKnockbackDisplacement` | 请求速度制或位移制击退，检查存活、强制位移免疫和击退许可 |
| `MainCharacter.HasPendingHitKnockback` | 特殊联动可只读查询。`ConsumePendingHitKnockback()` 由角色内部使用 |
| `GameActor.CanBeAffected` | 角色声明是否接受某类效果，自动伤害选敌时传 null |

---

## 八、阵营过滤与可攻击性

[DamageDispatcher](scripts/core/DamageDispatcher.cs) 用 `TargetableFactions` 标志组合声明一次攻击可命中的对象类别。

```csharp
[System.Flags]
public enum TargetableFactions
{
	None = 0,
	Player = 1 << 0,
	Enemy = 1 << 1,
	WorldItem = 1 << 2,
	All = Player | Enemy | WorldItem
}
```

每个造成伤害的效果都要明确有效目标阵营与自伤开关。下面示例为只打敌人的初始配置。

```csharp
[Export(PropertyHint.Flags, "Player,Enemy,WorldItem")]
public TargetableFactions TargetableFactions = TargetableFactions.Enemy;
[Export] public bool AllowSelfDamage { get; set; } = false;   // 自伤保护（投掷物不打投掷者）
```

**统一过滤**　伤害经第三节入口分发，通用效果不能自行查找玩家或枚举某组来代替阵营判断。`AllowSelfDamage` 只决定是否允许伤害实际出手者自身，不能代替主人、同伴和同阵营的保护。接收者还可能有独立的方向、免疫或交互许可。

- 现状中 `GetFaction` 根据 `player`、`enemies` 和 `world_items` 组解析分类。未分类的 `GameActor` 仍可能被解析为接收者，`damage_receivable` 物件可以越过通常的分类过滤。单纯移出组不能保证免伤。
- 友方投影复用敌人场景时，出手者身份、允许命中的类别和对象自身可否被打要分别声明。投影限制须在公共判定中显式保护本体、同伴、其他投影和禁止影响的物件。不能只设置 `TargetableFactions.Enemy` 就假定完成隔离。
- 继续使用现有标志。物理掩码、目标策略、房间和收益归属各有独立职责，见[第十二节](#attack-context)。

### 自动瞄准和首个目标截断

在通过目标实例、存活、房间和行为许可检查后，对伤害型自动瞄准及首个可伤目标的截断，跳过 `CanBeAffected(null) == false` 的角色。弹体实际重叠时仍需检查当前权限与方向。非伤害诱饵、穿透反馈和屏障拦截按各自接口处理。

```csharp
// 自动选敌循环中
if (!target.CanBeAffected(null)) continue;

// 仅处理伤害型光束候选，常态免伤者不截断光束
if (receiver is GameActor actor && !actor.CanBeAffected(null)) return;
```

- 不用 `CurrentHealth`、`IsHitInvincible` 或伤害拦截状态推断能否被瞄准。临时无敌、护盾和延迟损伤应由各自的接收逻辑裁决，不能在选敌时跳过这些处理。
- 不得关闭受击区来模拟条件免疫。[网管](scripts/actors/enemies/EnemyD1NetAdmin.cs)在常态免伤时仍需接收 `drone_stun_` 前缀的指定眩晕。主角坠落时也可能拒绝攻击。
- [激光截断](scripts/fx/LaserBeamPlayerWeapon.cs)同时校验方向与可受影响性。[浮游炮](scripts/effects/BunnySwardFloatingCannon.cs)和[旋转方块](scripts/fx/RotatingCube.cs)的免疫筛选可参考，它们仍有全局选敌路径待迁移。

### 光束与家具的前后遮挡

需要和角色、家具一起排序的光束使用绝对 `ZIndex = 2`，根节点开启 Y 排序。将发光、光芯和光点放到 `Ordering/Visual` 下，[BeamOrderingAnchor](scripts/fx/BeamOrderingAnchor.cs) 按发射者脚点 Y 加 `SortYOffset`（默认 1 像素）排列整束视觉。射线和命中区留在光束根下，遮挡只改变绘制顺序。

- [独立光束](shaders/laser_beam_player_weapon.tscn)在角色所在的 Y 排序容器生成，由 `IAttackerProvider.Attacker` 提供发射者。
- [激光笔](resources/effects/LaserPointerBeam.tscn)跟随角色移动，在 `OnApply` 时把当前持有者传给 `Ordering.AttachedActor`。本体和投影分别绑定。收招时余光沿用排序点，纹理中心保留在枪口。

---

## 九、新效果开发检查清单

- [ ] 目标由调用方或资源指定，通用效果使用 `target`、`actor` 等角色无关的命名。没有按节点名、父级顺序、首个玩家或首个敌人猜测实例。
- [ ] 目标声明允许的动作。出手、命中与延迟回调均校验实际实例、所属房间和状态。锁点或追踪行为已明确。
- [ ] 物理候选来自配置的形状或区域信号。区分物理掩码、伤害阵营、自伤与方向许可，按实际接收者去重。
- [ ] 自动伤害选敌及首个可伤目标截断遵守第八节。临时无敌、护盾、反馈和实际扣血分别处理。
- [ ] 世界攻击物使用 `Node2D` 与 `IAttackerProvider`，在入树前传真实来源。所有后续伤害、落地物及持续区继承有效权限和取消归属。
- [ ] 伤害走 `DamageDispatcher`，位移走角色击退 API，状态走 `ApplyEffect`。攻击方不自行消费击退许可。
- [ ] 收益有明确的来源、触发时点和次数。视觉命中不授予伤害收益，多段合并后不丢失贡献归属。
- [ ] 区分正常结束与取消。退场、换房、卸载和异步回调不会补发伤害或清除其他实例的攻击。
- [ ] 身上视觉用 `GetVisualAnchorWorld()` 和 `VisualAnchorAttach`，数值效果按第十一节保证重挂幂等。
- [ ] 按[第十七节](#attack-checks)选择适用场景，记录验证结果和仍未覆盖的边界。

---

## 十、目标视觉锚点（VisualEffectMarker2D）

生成在目标**身上**的视觉（dot 特效、buff 视觉等）不能直接使用目标原点（`GameActor.GlobalPosition` = 脚底/几何中心）——高个子敌人（如 b1_fat）的视觉中心在身体中上部，原点定位会让特效出现在脚底。

### 规则

- **视觉定位一律走 `GameActor.GetVisualAnchorWorld()`**，优先级：
  1. `VisualEffectPosition/VisualEffectMarker2D`（显式视觉挂点，**按名字+类型查找**，与场景内其它 Marker2D 不混淆；可拖拽 Marker 调位置）
  2. 目标身上的 `VisualEffectArea`（Area2D，挂 `Sprite2D/VisualEffectArea`，其 `CollisionShape2D.GlobalPosition` 即视觉中心；存量回退）
  3. 回退 `HitArea` 中心
  4. 回退目标原点
- **挂载一律用工具 `Kuros.Fx.VisualAnchorAttach.Attach(fx, actor)`**，它封装了两条纪律：
  - **排序**：挂 `VisualEffectPosition` 容器、根坐标保持原点 —— y_sort 容器中节点 Y 即排序键，根摆在锚点坐标会被排到角色后（遮挡）；
  - **偏移**：锚点偏移由内部子节点 Position 承载 —— 不要用 `AddChild` 重挂承载偏移（重挂默认保留全局变换，会反向补偿抵消偏移）。
- **敌人场景**：体型使视觉中心偏离原点的敌人，需配置 `Sprite2D2/VisualEffectPosition` + 子 `VisualEffectMarker2D`（视觉中心 offset 配在 Marker 的 position）。
  **2026-09 已完成迁移**：14 个敌人场景从 `VisualEffectArea`(Area2D+CollisionShape2D) 全部换为 Marker 结构（形状资源同步清理），与 `main_character` 挂点体例一致；Area 方案保留为解析回退，仅存量/特殊场景使用。
  动机：Area2D 是为物理查询设计的（默认参与每帧宽相位），纯锚点用途属浪费且拖动 gizmo 易被误认成判定区；Marker2D 运行时零物理/零绘制。
- **不适用**：
  - 死亡特效——留在目标原点（倒地位置，见 `EnemyDyingState`）
  - 瞄准类打击点（光束/投掷瞄准 `HitArea` 中心）——与伤害判定一致，不随视觉锚点

### 已迁移

- `DotBurnEffect`（灼烧火焰跟随视觉锚点）
- `DotBleedEffect`（流血视觉挂视觉锚点）
- `P2CompanionController.SpawnActionEffect`（P2 护盾/治疗特效——经 `VisualAnchorAttach` 挂载，根留原点避免 y-sort 遮挡）
- `ThrowShieldTransformEffect`（A_009 护盾——推动 Marker 挂点优先级与 `VisualAnchorAttach` 工具收敛；上述调用点随之全体升级）
- 14 个敌人场景挂点体例迁移：`VisualEffectArea` → `VisualEffectPosition/VisualEffectMarker2D`（`DotBurnEffect`/`DotBleedEffect`/`P2CompanionController.SpawnActionEffect` 在敌人目标上自动受益）

---

## 十一、构筑效果数值叠加规范（基础值基数）

### 问题案例（2026-08 修复）

`NormalMaxHealthBoostEffect`（血量上限提升）跨场景**无限叠加**：

```
场景切换 → 玩家重建 → 过渡快照把 MaxHealth 恢复为"含加成值"（145）
→ RestoreBuildState 恢复效果 → 新效果 OnApply → _originalMaxHealth = Actor.MaxHealth（145，已被快照污染）
→ +25 = 170 → 下次场景 195 → 220 …… 无限
```

### 规则

1. **数值加成效果的叠加基数 = 基础值，禁止用当前属性值**
   - `GameActor.BaseMaxHealth`（`_Ready` 记录初始值，不含效果加成）——MaxHealth 类效果用它做基数
   - 禁止 `Actor.MaxHealth` / 当前属性值做基数——过渡快照恢复的"含加成值"会导致重复叠加
2. **`OnApply` 必须幂等**——玩家重建/场景切换时效果重新挂载（走 **OnApply**，不走 `OnStackRefreshed`）——OnApply 计算结果只依赖基础值/固定数组值（tier 数组），不依赖"当前属性值"
3. **`OnStackRefreshed` 的 tier+1 升级语义正确**（玩家选卡叠层触发）——但它**不是场景切换的路径**（场景切换玩家重建 → OnApply）——不要用它承载幂等责任
4. **Modifier 系统幂等**（`SetStatModifier` 按 EffectId 覆盖）✓——可安全用于数值修改（Machine 系效果均走此路径，无叠加问题）
5. **场景切换流程**：`RestoreInventoryTransit`（血量快照恢复含加成值）→ `RestoreBuildState`（效果重挂 OnApply）——效果基数必须能在"快照污染后"仍正确 → 只用基础值

### 已修复

- `NormalMaxHealthBoostEffect`：基数改用 `Actor.BaseMaxHealth` ✓（`GameActor.BaseMaxHealth` 于 `_Ready` 记录）

---

<a id="attack-context"></a>

## 十二、统一攻击上下文

**适用范围**　新增和迁移的近战、弹体、延迟爆炸、持续区与投影遵守以下约定。现有 `IAttackerProvider` 仅传递出手者。已迁移的世界攻击物用 `IAttackContextReceiver` 传递同一次攻击的上下文。合击按实际招式命中帧区分段次，收益按各段保存的来源判定。

| 信息 | 谁决定 | 如何使用 |
| --- | --- | --- |
| 实际出手者 `Attacker` | 生成本次攻击的角色或机关 | 确定真实来源、自伤和反制对象。方向按实际出手点、接触方向或爆点计算 |
| 收益归属 | 技能或部署方显式指定 | 决定谁有资格获得击杀、资源与构筑收益。各项收益单独授权，不把出手者改成主角 |
| 战斗目标与瞄准方式 | 出手者的选敌策略和招式配置 | 决定接近对象、朝向、追踪对象或锁定位置。实际命中仍以接触或区域判定为准 |
| 有效攻击权限 | 本次出手使用的招式配置及角色身份 | 明确可伤类别、自伤、友方、世界物件与控制许可。物理掩码只筛选候选 |
| 房间与清理归属 | 出手时绑定的房间实例、施放或部署实例 | 用于复核边界、传播取消、区分同型号并存或同一角色的连续部署 |
| 出手、段次与数值 | 招式有效帧或独立脉冲 | 区分同一段的多个碰撞体和独立出手。保留来源类型、基础伤害、已应用倍率及允许触发的被动 |

**例子**　主角部署 Guard3 时，投影是实际出手者，主角是可能的收益归属者，投影瞄准的敌人是战斗目标。另一名敌人进入弹道时也可能被击中。只有实际命中并符合规则的对象参与伤害和控制。投影能否触发某张卡，由卡的触发条件决定。

**取值时点**　出手时记录来源身份、权限上限、伤害参数、房间和本次部署。之后切换武器、替换样本或改变瞄准对象，都不重算已发射攻击的身份与威力。追踪弹可更新瞄准点。每次实际接触仍要复核接收者当时的身份、房间和状态。收益归属独立传递，不从 Godot 的 `Node.Owner` 或当前父节点推导。

[投掷支援](THROW_ITEM_LIFECYCLE.md)已有分开处理出手位置、玩家归属和原武器栈的例子。现有 `LastDroppedBy` 语义继续保留。影子、枪口火光等纯表现只需接收表现和清理所需信息，不能凭视觉对象补发攻击。

### 复用敌人场景时的前置条件

投影可以复用原场景的美术、动画、动作和招式配置。滤镜只负责外观。生成方须在入树前声明实例身份，并核对以下三项。

| 现有路径 | 复用要求 |
| --- | --- |
| [SampleEnemy](scripts/actors/enemies/SampleEnemy.cs) 在 `_Ready` 调用 `ApplyStageScaling` 并加入 `enemies` 组 | 友方实例不参加敌方计数、敌方选招互斥或清场结算。是否承伤、可否吸引敌人分别由投影能力声明，不能靠改组或加滤镜推断 |
| [GameActor.TakeDamage](scripts/core/GameActor.cs) 按实际出手者读取 `SampleEnemy.OutgoingDamageMultiplier` | 普通敌人保留楼层成长。敌人投影只按型号和投影卡成长，受击侧不得再乘普通敌人楼层倍率 |
| [EnemyAttackController](scripts/actors/enemies/attacks/EnemyAttackController.cs) 会查其他敌人的同名攻击，特效组也可能在场景树内共享 | 检查投影和原版同时选招、生成唯一特效时是否互相阻塞。需隔离的限制以明确的房间和阵营范围判断，不改变原版敌人之间的规则 |

<a id="attack-targeting"></a>

## 十三、目标选择与追踪

1. **取得目标。** 出手方在所属房间内，按招式需求筛选可达且明确允许该动作的实例。先核对同一 `World2D`，再检查 [RoomScope2D.TryResolve](scripts/scenes/RoomScope2D.cs) 的返回值和解析出的房间实例。任一方解析失败时拒绝限房操作。未配置分房的独立场景按[楼层规范](HOTEL_FLOOR_SYSTEM.md)处理，此时解析成功且房间为空。多个范围重叠时，坐标查询只返回首个匹配范围，须结合实例已有的归属复核。归属有歧义时禁止跨实例猜测。
2. **接近与起手。** 移动、转向、选招和起手共用当前战斗目标。`TriggerArea` 决定触发资格，`AttackArea` 按招式决定起手，`DamageArea` 决定模板直伤范围。各区域独立配置，显式路径无效时禁止起手。没有伤害区时仍可生成攻击物，不额外造成模板直伤。
3. **发射与追踪。** 招式声明取样时点、瞄准点和失效处理。固定射向保留初始方向，锁点保留预警位置，实时追踪才继续取目标位置。目标失效时，可按招式明确的策略停止、继续原轨迹或重新选敌。禁止用其他实例顶替已锁定的目标、发射者或主人。
4. **实际接触。** 对实际接收者重新检查房间、状态、阵营、方向与动作许可。不得根据瞄准对象直接扣血。伤害型自动选敌遵守第八节。允许 [Yui 诱饵](P2_SKILL_SYSTEM.md)吸引注意时，保留原有目标转移、已锁定攻击和穿透反馈的区别。

**选敌实现**　[SampleEnemy](scripts/actors/enemies/SampleEnemy.cs) 的 `PlayerTarget` 保留真实主角引用。普通敌人的 `CombatTarget` 与 `AimPosition` 继续支持诱饵。友军的[控制器](scripts/actors/enemies/attacks/EnemyAttackController.cs)、[投掷起手](scripts/actors/enemies/attacks/EnemyThrowAttack.cs)和[子弹](scripts/fx/EnemyBullet.cs)读取指定的合法目标。控制器自主选招，目标由部署方指定。目标失效后不能切回玩家。已发射子弹保持当前速度，已投出的炸弹保持落点。测试控制台在失去目标后自动选择同房测试区内最近的合法敌人。正式召唤按[型号表](scenes/builds/replica/ReplicaModels.tres)选择护身、追击或切后排。

<a id="attack-propagation"></a>

## 十四、派生特效与权限传递

**每次生成都要处理，直至最后一级产生伤害的节点。**

1. 根据真实来源选择原版或友方配置。已有普通敌人继续使用该招式和各级效果的原始配置。投影使用明确声明的友方权限。不能直接把原弹的 `Player` 与投影的 `Enemy` 求交集，否则结果为空。
2. 实例化后应用本次参数，再于 `AddChild` 前传实际攻击者、瞄准数据、有效权限和清理归属。依赖 `_Ready` 读取的参数必须在此时可用。仅改变当前实例，禁止修改共享场景、资源或其他同型号敌人。
3. 由子弹生成落地物、由落地物生成爆炸、由爆炸生成持续区时，重复上述过程。明确了上限的友方权限只能进一步收窄，不能因下一级预制体默认 `All` 而放宽。独立控制效果也要验证对象与许可。没有可安全使用的招式时，该型号不开放投影。
4. 来源缺失时禁止从同级节点、全局组或场景名称猜测。尚未发射且必要信息不完整时取消本次出手。已经发射的效果按第十五节处理。仅缺少可选表现时跳过该表现，保留已有玩法。

[EffectSpawnConfig](scripts/core/effects/EffectSpawnConfig.cs) 的 `PropertyOverrides` 能覆盖当前实例和已存在的子节点。未来生成的落地爆炸需要再传一次。[AttackEffectEntry](scripts/actors/enemies/attacks/AttackEffectEntry.cs) 的 `FollowTarget` 仅控制表现跟随。[SecondaryEffectSpawner](scripts/effects/SecondaryEffectSpawner.cs) 和 [EmojiBoomEffect](scripts/effects/EmojiBoomEffect.cs) 在应用本次实例覆盖后、入树前调用 `AttackContext.TryBind`。有部署限制时，仅实现 `IAttackerProvider` 的旧攻击物不会生成。

**挂载和坐标**　[EnemyAttackTemplate.SpawnSingleEffect](scripts/actors/enemies/attacks/EnemyAttackTemplate.cs) 对已接入上下文的攻击物在入树前换算局部位置。普通 `SpawnToWorld` 优先沿用已绑定玩家所在的世界容器。部署实例由当前模板与出手者提供挂载容器。两条路径均不再查找组内首个玩家来决定挂载位置。

### Guard3 的权限对照

| [Guard3](scenes/actors/characters/Enemy_Normal_guard3.tscn) 的攻击路径 | 原版现状 | 友方投影验收要求 |
| --- | --- | --- |
| 普通射击 → [子弹](shaders/enemy_bullet.tscn) | 基础伤害 15，阵营配置为 `Player`，仍有第八节的接收例外。水平朝向固定，上下偏转配置为 ±7.5°，诱饵生效时改用当前战斗目标 | 保留弹道限制，跟踪合法敌人。穿过主人和友方，不给他们施加击退 |
| 投掷 → [飞行物](resources/effects/EnemyGuard3ThrowEffect.tscn) → [定时炸弹](scenes/actors/etc/EmojiBoom.tscn) → [伤害](resources/effects/BoomDmgEffect.tscn) | 生成时锁点并散布，飞行约 1 秒，落地约 1.3 秒后爆炸。基础伤害 60，当前允许玩家、敌人、世界物件及自伤 | 保留已预警的落点。最终爆炸只影响合法同房敌人，不破坏家具。不得把投影权限写回共享爆炸资源 |

原版两招的模板直接伤害倍率均为 0，真正伤害来自攻击物。表中数值仅说明当前资源，测试应读所用实例及其覆盖项。房间变体可以改变攻击权重和冷却。子弹要单独核对攻击区能否检测到敌人的受击区。投弹要检查 [EmojiBoomEffect](scripts/effects/EmojiBoomEffect.cs) 的 `BoomDmgOverrides`，确认爆炸在应用覆盖项后仍受本次部署的权限限制。

**炸弹的配置规则**　[BoomDmgEffect](scripts/effects/BoomDmgEffect.cs) 先读爆炸资源和本次 `BoomDmgOverrides`。无部署限制时保留这些值，原版 Guard3 的 `Player` 射击配置不会传给爆炸。受限时，最终可伤类别为爆炸配置与部署上限的交集，自伤须两者都允许。角色、物件、穿透反馈和击退分别复核许可。普通角色伤害沿用 `DirectAttack`，物件和[探照灯警报](scripts/environments/SearchlightAlarm.cs)的伤害沿用 `AreaEffect`。机关继续使用 [RoomBlastSource](scripts/fx/RoomBlastSource.cs) 绑定发射时的房间与玩家。

### 以 Guard3 复用现有场景

```csharp
// guard 是刚从原版场景实例化、尚未加入场景树的 SampleEnemy。
// owner 和 target 是调用方已确定的实际角色。roomParent 为本次部署的房内容器。
var profile = new AttackProfile(owner, target, TargetableFactions.Enemy, allowSelfDamage: false);
guard.ConfigureCombat(profile);
roomParent.AddChild(guard);
```

之后用 `profile.SetTarget(nextTarget)` 切换目标，传 `null` 进入待命。手动收回时先 `profile.Cancel()`，再 `guard.QueueFree()`。取消只停止战斗和清理本次攻击物，角色节点仍由创建方释放。每次部署必须使用新的实例和配置。普通 Guard3 保持现有生成流程，不调用 `ConfigureCombat`。

**敌人投影和控制台友军的身体碰撞**　核心部署时指定 `AttackProfile.SolidReplica`，由 `ConfigureCombat` 在落点检查前将实体脚底放入第 25 层 `EnemyReplicaBody`。保留原地形和角色掩码，额外检测第 24、25 层。实体投影不登记召唤者碰撞例外。普通攻击的 `IgnoreEnemyCollisionDuringAttack` 不能移除投影对敌对目标的身体阻挡。允许穿越的瞬移技能要检查最终脚位。

控制台友军沿用 `CollisionLayer = 0`，只对召唤者登记碰撞例外，保留与玩家同层的 [SimpleNPC](scenes/actors/npc/SimpleNPC.tscn) 碰撞。[后撤避障](scripts/actors/enemies/states/EnemyKeepDistanceState.cs) 的射线也只对可穿行的友军排除召唤者。敌人状态和追踪组件用 `MoveEnemy()` 提交速度，实体投影与玩家分身共用 `MoveReplicaBody()`，待机时避免引擎自动分离产生推移。

**敌人投影**　[型号表](scenes/builds/replica/ReplicaModels.tres) 的 `Scannable` 控制死亡后是否可扫描，独立于控制台友军资格。`SignatureAttackPath` 相对于该敌人场景根节点，指向已注册的攻击模板。C005 在首个合法攻击机会优先尝试该招。C007 在入场时设置本实例的动作速度，独立配置收招后的间隔与招式冷却。新增型号时用 `-Policy` 和 `-Overdrive` 核验路径、攻击条件、冷却、命中事件和原速对照。

**随招式变速的特效**　预警、连续发射器等需要与动作同步的根节点实现 `IAttackActionRateReceiver`。攻击模板在入树前注入当前 `ActionRate`，由接收方应用一次。攻击上下文和生命周期继续按原规则传递。子弹离膛、投掷物离手后的飞行、落点预警、引爆和场地持续时间使用世界时间，避免把攻击倍率沿生成链递归传下去。

**本体分身的身体碰撞**　[PlayerReplica](scripts/builds/replica/PlayerReplica.cs) 使用第 24 层 `ReplicaBody`。原本检测玩家身体的玩家与敌人也检测分身。临时忽略玩家身体的位移技能须同时检查是否应忽略分身，结束时恢复原掩码。分身独立移动，受阻时不向另一方施加位移。仅本体和分身使用额外的行走间距。Yui 诱饵不占这一层。双体和残留分身各自读取 `MovementRequested` 的原始输入，只有本体的速度引用累计每具分身的接近限制。B004 附身不占身体层，不安装穿透受击区。

**本体分身的出招**　`SamplePlayer.AttackFrameResolved` 在每段攻击完成判定时提供攻击区、强化后的伤害、共享控制目标、本体实际命中敌人集合及本体正面命中被拒绝的敌人集合。分身只能写入共享控制目标。本体实际命中集合在本段保持只读，供 B001 夹击、B004 同步攻击与 B006 延迟追击使用。B002 按当前攻击形状镜像，正面格挡时不能反向补打。每段只上报接受伤害的命中。第二层附身沿用原目标，不再施加控制。

**巨大投影**　B007 由 `ReplicaGiantEffect` 提供部署倍率，`PlayerReplica.Bind` 记录到每个玩家投影实例。巨大附身保留本体命中，并补查放大后的攻击区，排除本体被拒绝的目标。额外命中不计夹击。外放预检落点和入树后的物理体使用同一变换。骨架、图标和攻击区以本体脚底为局部原点进行缩放与镜像，包含形状偏移。不能缩放玩家节点或改写共享 Shape2D。穿透受击区继承分身根节点倍率。激光枪口继承角色变换，`LaserPointerBeam.VisualScale` 只控制光束实例，碰墙后的光束长度按射线局部距离计算，避免长度重复放大。

**换位免伤**　B005 在 `GameActor.BeforeDamageAccepted` 处理。已有的免疫、格挡和伤害修正先判定。仅在两个合法落点完成交换后才消耗冷却，拒绝本次伤害。独立的控制判定仍按各自的权限和触发条件处理。

**投影表现**　Yui 和 ReplicaCore 共用 [HologramVisualEffect](scripts/fx/HologramVisualEffect.cs) 与 [HologramProfile](resources/effects/HologramProfile.tres)。视觉组件只处理显示，各实例独立计时。两种核心投影通过 [ReplicaFeedbackArea](scripts/builds/replica/ReplicaFeedbackArea.cs) 在第 23 层 `PassThroughFeedback` 接收穿透反馈。新攻击要分开处理穿透反馈和实际伤害，禁止把第 24、25 层当作受击区或把第 23 层当作弹道阻挡。Yui 独立维护诱敌行为。详见[投影与电量](CORE_DELIVERY.md#投影与电量)。

<a id="friendly-roster"></a>

### 友军部署范围

控制台读取实际场景实例的 `SupportsCombatProfile`。当前目录共 23 个型号，以下 20 个允许部署。B1 thin、C1 waiterB、D1 netAdmin 为常规 Boss，保持关闭。RogueAI 的 Part2 虽标有 `IsBoss`，仍按特殊型号开放。新型号默认关闭，须逐招核对目标、控制、派生物和取消。

| 型号 | 友军行为 |
| --- | --- |
| Guard1 至 Guard5 | 沿用拳击、突进、射击、投弹、劈砍和盾冲。友军不承伤，Guard4 跳过受击反击。Guard5 盾冲只在全程未接触合法目标时自晕，半路被另一敌人拦住也算接触 |
| B1 fat | 只抓取实际接触的当前敌人。抓住后逐次复核动画命中和受击区，不触发玩家挣脱。免控或已有独立计时眩晕的目标只受冲撞判定。收回、目标丢失或技能结束时释放本次抓取，保留目标原有眩晕与攻击冷却 |
| B2 fat02 | 砸击保留伤害、击退和眩晕。投影按伤害区实际命中，在目标受击结束后按权限眩晕。普通实例保留独立攻击区对玩家的控制判定 |
| C1 waiterA、C2 waiterA02 | 定点投掷、飞碟与减速区复核同房和阵营。支援只治疗同房、低血量的召唤者，必须有合法战斗目标。参数与共享冷却见[核心说明](CORE_DELIVERY.md#投影与电量)。A02 保留八向轮盘，第一发瞄准当前目标。调整飞碟射程时同步核对 `EnemyWheelAttack.DeploymentStartRange` |
| D1 corpDoneA、corpDoneB、drone、printerMachine | 弹球、方块、散射、纸弹、导弹及派生攻击沿用部署归属。无人机三发中首发瞄准，余弹随机散布。友军墙片允许召唤者和出手者通过 |
| E1 geishaA、geishaB | 按当前目标突进或瞬移，校验落点，激光与弹体按受限身份命中 |
| F1 RogueAI Magnet、MachineGun、Cannon | 磁铁自行追敌砸击。两座炮台保留近攻与射击。独立部署不投放关卡敌人或罐子 |
| F1 RogueAI Part1、Part2 | 各自独立战斗，跳过房间进度、阶段联动与全屏干扰。默认每三次常规攻击触发一次局部过载，可用控制器的 `DeploymentAttacksPerOverload` 调整，设为 0 可关闭 |

**通用处理**　[投掷攻击](scripts/actors/enemies/attacks/EnemyThrowAttack.cs) 用 `FaceTargetOnAttack` 控制起手朝向，[EnemyThrowProjectile](scripts/actors/enemies/attacks/EnemyThrowProjectile.cs) 在释放时锁定落点。近战和持续区用 `TargetsInArea` 或 `TargetsInShape` 查询启用的世界形状，按角色去重并排除警戒区。受限攻击用 `TryDamage` 核对角色是否接受伤害，击退和眩晕仍要分别检查免疫。移动保留导航寻路，友军不参加普通敌人的双向动态避让。特效互斥组按本次部署隔离。

<a id="attack-lifetime"></a>

## 十五、攻击生命周期

**区分释放完成、来源退场和显式取消。** 先确定攻击是否已独立进入世界，再决定能否继续。目标、伤害归属和清理归属分别记录。攻击物挂在世界节点下，也要能按本次部署或房间实例取消。

| 事件 | 处理要求 |
| --- | --- |
| 起手被打断 | 停止尚未释放的段次，撤销对应预警、锚点跟随和未生效的碰撞 |
| 普通敌人死亡或收招 | 保留已独立发射的攻击原有寿命。已锁定的落点不因来源消失而转向玩家。仅依赖有效来源才能继续的步骤到此终止 |
| 投影收回或断电 | 默认立即退场，取消本次攻击及在途派生物。A006 仅在主动收回时延后退场，旧实例继续战斗且独立计时。断电、离房和卸载立即取消所有实例 |
| 扫描新型号 | 更新下次部署的样本。当前投影沿用出场时的型号、行为和耗电配置，正在执行的攻击不变 |
| 挑战完成、离房或卸载 | 按房间及玩法规定的范围取消，不误清同场其他来源、同型号的另一实例或后续部署 |
| 探照灯警报自然结束 | 只停止发射，保留已投出的炸弹。成功开箱、离房或卸载才取消本房警报攻击，详见[挑战房系统](CHALLENGE_ROOM_SYSTEM.md) |

取消顺序如下。

1. 先将整次施放或部署及其派生物标记为已取消，停用判定与处理，撤销预警并解除信号订阅，再释放节点。
2. 在计时器到期、动画事件、`await` 恢复、`CallDeferred`、退树回调及真正扣血前复核取消状态、实例有效性和房间。旧回调不得对新部署生效，也不得补发落地物、爆炸、控制或收益。
3. 取消只阻止尚未生效的攻击。已经被接收者接受、正在等待合并结算的伤害按原流程结清。投影退场不执行敌人死亡、掉落、计分或波次完成。扫描机会单独计时，不延长原敌人的死亡流程。

**现状与迁移**　[EnemyAttackLifetime](scripts/fx/EnemyAttackLifetime.cs) 的 `Track` 登记有效 `SampleEnemy` 的实例 ID，`Inherit` 继承清理归属，`Clear` 先标记再释放。每次友军部署独占一个出手者实例。`AttackProfile.Cancel` 和出手者退树都会清理该实例的在途攻击。部署的 [EmojiBoomEffect](scripts/effects/EmojiBoomEffect.cs) 退树不补爆，`BoomDmgEffect.Execute` 在延迟结算前重新核对权限和取消状态。普通敌人死亡仍允许独立攻击物按原寿命结束。

<a id="attack-resolution"></a>

## 十六、命中与伤害结算

### 同房与多段判定

- 普通攻击双方仍在场时用 [AttackContext.SameRoom](scripts/core/AttackContext.cs) 核对有效性、物理世界和房间实例。独立场景无房间边界时仍允许同世界交互。敌方在途光束和子弹通过 `InSourceRoom` 核对发射时的房间，受限部署还要检查部署权限与取消状态。浮游炮的子弹继承父级的清理登记。
- 挂在公共世界节点的烟雾和电核用 `WorldAttackRoom` 保留来源房间。以投掷者所属实例消除重叠房间的歧义，核对效果位置和接收者。电核按自身存活时间和目标 ID 计算每次可命中的时刻，其他攻击不会压掉该段。
- 普通与友方光束在角色实际接受伤害后才请求命中击退。[Guard4](scripts/actors/enemies/EnemyNormalGuard4.cs) 通过 `IAttackBlockReporter.BlockSequence` 记录本次招架。友军 B 弹可以穿过单纯免伤的目标，成功招架会在前缘截停。激光、烟雾和子弹的规则不改变全阵营炸弹的自伤配置。
- [音波](scripts/effects/SoundWaveEffect.cs) 只在有效锥形内持续登记减速，离开、获得减速免疫、失去锚点或结束时撤销本来源。周期伤害单独计时。[烟雾](scripts/effects/StunEnemiesEffect.cs) 每片单独持有冻结效果，持续复核圈内目标，最后一片有效冻结解除时才恢复状态。无人机由 [DroneStunTarget](scripts/effects/DroneStunTarget.cs) 声明接收者，优先处理距离落点最近的合法目标。
- 投掷件排队释放后不再发新波。已发出的脉冲可在原房间完成。连线按两端及目标的数值 ID 去重，断线清除进度。运行 [RunThrowAreaChecks.ps1](scripts/tests/RunThrowAreaChecks.ps1) 验证多碰撞体、免疫、分房、重连和目标释放。

### 每一步用各自的结果

| 阶段 | 判断依据 | 允许的处理 |
| --- | --- | --- |
| 接触与拦截 | 碰撞体解析到的实际接收者、方向、拦截或穿透结果 | 消耗子弹、截断光束或只播放穿透反馈。拦截成功也可能没有伤害 |
| 接受伤害 | 目标通过房间、权限和状态检查，伤害被目标接受 | 记录本段贡献。伤害可进入合并窗口，击退与其他控制仍须单独获准 |
| 实际结算 | 目标完成扣血或物件完成耐久结算 | 按实际出手者、收益归属、来源类别和触发条件结算相关收益 |
| 击败 | 目标的死亡流程确认本次击败及其归属 | 每个目标只结算一次死亡、击杀与掉落。扫描资格另由核心规则决定 |

[DamageDispatcher](DAMAGE_DISPATCHER_SYSTEM.md) 的 `DealDamage` 可能在拦截或角色拒绝扣血时返回 `true`，穿透反馈发生后也可能返回 `false`。`GameActor.TakeDamage` 返回 `true` 时仍可能尚未扣血。不得据此直接发放击杀、吸血或回电。角色结算可参考 [DamageEventBus](scripts/core/events/DamageEventBus.cs) 的 `SubscribeWithSource`。物件需采用自身的结算依据。

### 去重与来源

- 同一出手、同一段或脉冲、同一实际接收者只处理一次。`AreaEntered`、`BodyEntered` 与主动查询共用去重记录。独立子弹、多段攻击和持续区按招式规定的新段次或间隔重新开放命中。穿透反馈也要独立限次。
- 来源类别按本段实际行为确定。`MeleeContact` 仅为近战拦截传递接触信息，放行后按 `DirectAttack` 结算。投掷直击、投掷碰撞、范围伤害和附加伤害保留各自语义。派生攻击不得重算已经应用的倍率，附加伤害不得递归触发自身。
- [GameActor](scripts/core/GameActor.cs) 的 `DamageMergeWindow` 默认 0.15 秒。首段即时结算，后续合并血量、飘字和受击表现。`DamageTakenDetailed` 与 `ContributionResolved` 逐段通知。后者的 `DamagePart` 保留被接受时的数值、类型、实际出手者 ID 和玩家击杀资格。已释放的出手者引用为空，不再以其身份发布武器事件。
- 让血量降至零的最后一段决定击杀归属。玩家、本体投影、由玩家受益的敌人投影击杀均能触发一次正常精英进度。伤害总线只传实际出手者，投影命中不额外触发本体武器被动。扫描不要求玩家补刀。

### 敌人投影的接触与控制

- [攻击模板](scripts/actors/enemies/attacks/EnemyAttackTemplate.cs)保留触发区、攻击区、伤害区及各阶段的独立配置。模板动画命中只在有效阶段消费。取消后清空待消费的事件，持续冲撞按本轮去重，多段攻击按动画事件重新判定。
- `OnDeploymentContact` 用于记录真实接触，格挡也可能发生接触。模板受击后控制还要求本次伤害被接受、目标进入受击状态，并单独复核眩晕、位移和死亡条件。禁止把未消费的眩晕或击退留到下一次受击。
- [侍者支援](scripts/actors/enemies/states/EnemyAssistState.cs)单独检查受益者，不把友军加入伤害白名单。普通侍者治疗同房普通敌人，默认恢复最大生命的 30%。施法期间锁定本次目标，读条结束再次核对。目标丢失不计使用次数，受伤眩晕打断沿用原有计次规则。

### 投影合击

第十一节约束的是持久属性加成的重挂。这里取强化后的攻击值只用于计算这一次出手，不写回角色属性。两条伤害记录使用各自的出手者和同一个合击段次，分别去重。控制合并仅限同一合击段次和同一目标，不能把整个伤害合并窗口当作一次合击。

| 场景 | 结算规则 |
| --- | --- |
| 本体投影同步攻击 | 取本体此招强化后、目标减免前的攻击值，乘投影比例，再应用投影卡。例如本体强化到 20、投影比例取 50% 时，投影卡生效前为 10。示例比例不固定为默认值 |
| 同一段命中同一目标 | 本体和所有同步投影各结算自身完整伤害，共用合击段次来比较控制。每种控制只采用获准的较强一份，不能叠加两次击退。命中不同目标时各自处理 |
| 非投掷武器与特殊动作 | 同步本体成功打出的招式，包括弹反成功后的追击。投影不独立触发被动，不重复消费武器或资源。投掷类和一次性道具只播持有、投掷动作，不显示或生成道具 |
| 敌人投影 | 由型号和敌人投影卡决定伤害、选敌职责及耗电。独立行动，不自动继承本体武器强化或普通敌人的楼层成长 |

<a id="attack-checks"></a>

## 十七、统一攻击机制验收

以下是迁移验收用例。[Guard3 探针](scripts/tests/Guard3AttackProbe.cs) 已覆盖原版及受限部署的主要攻击链。每项同时记录实际出手者、目标、房间、部署、段次、接收者、结算与取消结果。只观察动画或血条不足以验证归属。

| 复现步骤 | 应当观察到的结果 |
| --- | --- |
| 在同房放置原版 Guard3、友方 Guard3 投影、玩家、同伴、敌人和可破坏家具。两者依次射击，再让预警区重叠 | 原版仍按原配置结算。友方子弹和最终爆炸只影响合法敌人，玩家、同伴和家具不受友方伤害或控制。按实际出手者分别核对记录，交换生成顺序后结果不变 |
| 保持型号和卡牌不变，在两种楼层伤害倍率下重复射击。随后消灭最后一名敌人，保留场上投影 | 原版按楼层缩放，投影伤害不随楼层增加。投影不阻碍清场，退场不产生额外敌人死亡、经验或掉落 |
| 发射前后分别切换诱饵、移动敌人、移除目标，再让另一敌人穿过弹道 | 固定射向、追踪和已预警落点按各自取样规则运行。投影不转而瞄准主人，实际接收者与瞄准目标可不同 |
| 同一目标用身体与受击区同时接触。另测方向盾、穿透反馈、免疫、关闭自伤与独立多段 | 单段不重复扣血。拦截、穿透、免伤和命中各自符合规则。控制单独获准，物件与角色都遵守本次权限 |
| 起手、飞行、待爆、延迟执行已排队和持续区生效时分别收回或断电，随后立刻重新部署 | 旧实例在实际退场后不再产生伤害、控制、补爆或新派生物。装备 A006 时，主动收回的投影可与新投影共存至各自到期。新实例和普通敌人攻击不受影响。在场时换样本也不替换正在作战的投影 |
| 让本体与投影在合并窗口内先后击中同一目标，交换出手顺序，再分线攻击 | 伤害按两份独立贡献计算。同段同目标只取较强控制，分线各自生效。击杀和资源不重复结算 |
| 本体挥空而投影命中，随后换成弹反武器、投掷物和一次性道具 | 投影可从自身位置独立命中。只有本体成功触发的追击才会同步。投掷和一次性道具不生成第二份物件、伤害或资源消耗 |
| 两个同布局房间在世界坐标上重叠。更名节点、改变父级变换，移除可选表现或必要引用，随后切房、卸载 | 只命中本房实际实例。缺少可选表现不影响攻击，缺少必要来源时安全停止。无串房、替代实例或退树补爆 |
| 对照普通敌人死亡、挑战完成、警报结束和成功开箱 | 普通已发射攻击按配置结束。挑战仅清理规定来源。探照灯停止发射与取消在途炸弹的时点符合第十五节 |

**在战斗测试控制台手动验证**

1. 选一只普通 Guard1，勾选「暂停AI」，保持「友军」关闭，确认生成。这样可以观察静止目标上的命中。
2. 再次打开窗口，选一只 Guard3，取消「暂停AI」，勾选绿色「友军」，确认生成。浅绿色的友军会自主开火或投弹。可站在弹道上验证玩家不会受到友军伤害。击败最后一名敌人后，友军应待命，新增敌人时继续攻击。
3. 用「清除」检查本机友军和在途攻击一起退场。出场动画期间清除也不应补生成。切回普通模式生成 Guard3，确认原有瞄准与炸弹自伤规则保持不变。

「友军」只作用于本次选中的整批单位。每次开窗默认关闭。混入未声明 `SupportsCombatProfile` 的型号时，窗口指出具体型号并保留输入，整批暂不生成。可运行 [RunConsoleAllyChecks.ps1](scripts/tests/RunConsoleAllyChecks.ps1) 复测窗口、选敌和清理，加 `-Rendered` 保存截图。

使用 `-Catalog` 从实际控制台逐一验证所有型号，含无目标待机、索敌、命中来源、收回、同一场景重新生成普通敌人及三种常规 Boss 的拒绝行为。加 `-Distant` 将初始水平距离从 230 改为 1250，加 `-Overlap` 把玩家、合法敌人和另一房间的敌人放在同一位置，并等待两阶段 RogueAI 分别释放过载。可用 `-Model F1_` 或 `-Model guard5` 筛选，用 `-Seed` 更换随机种子。单次自主选招只验证实际触发的攻击。

使用 `./scripts/tests/RunConsoleAllyChecks.ps1 -Skills` 对照 20 种可部署型号的 57 个攻击节点，按原生和投影分别实例化。可加 `-Model part2` 单独复测。每次用例只开放对应招式，检查实际出手者、攻击物和召唤者安全。完整目录预期为 103 个伤害用例、4 个封锁墙生成用例、2 个原生罐子支援用例、3 个投影禁用用例（Guard4 反击及两种炮台的罐子支援）和 2 个非关卡环境禁用横移的用例。新增招式需同步更新覆盖数量与判据。

Part2 在控制台和投影中保留 SlamA 火墙。原生战斗房间用 [RogueAIPart2Probe.gd](scripts/tests/RogueAIPart2Probe.gd) 另测翻板坑、连击间隔和装甲横移。横移弹复用 [LaserBeamUltimate](scripts/fx/LaserBeamUltimate.cs)，`TrackingSeconds` 大于零时只在初段修正方向，`ExpireOutsideRoom` 开启时越过出手房间边界或失去同房目标即消散。其他弹体默认保留原生命周期。

此测试会配置强化条件。原生无人机散射和干扰区让受测玩家主动接触第一颗弹或第一处预警，验证接触后的伤害归属，随机命中率另测。原生二阶段过载还要验证无扫射房间时不能起手，补齐房间和轨道后能够锁定、攻击、解锁。投影过载直接启动技能验证扫射，实际自主触发由 `-Catalog -Overlap` 检查。控制台没有核心电池限制。正式核心的耗电、回充和收回需用 [ReplicaCore 专项检查](CORE_DELIVERY.md#replicacore) 另验。

从项目根目录运行 [`.\scripts\tests\RunGuard3Checks.ps1`](scripts/tests/RunGuard3Checks.ps1)，验证真实模板、自动选招、子弹、定时炸弹、自伤开关、重叠房间和取消。关联回归包括 [P2 技能与受击](scripts/tests/RunP2Checks.ps1)、[挑战房](scripts/tests/RunChallengeChecks.ps1) 的 `-RoomCompletionOnly` 和[探照灯](scripts/tests/RunSearchlightChecks.ps1)。本体投影合击与构筑归属仍需独立验收。
