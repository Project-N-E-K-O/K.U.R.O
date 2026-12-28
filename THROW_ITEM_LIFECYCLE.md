# 投掷道具生命周期

> 覆盖：一次性投掷家具 / 投掷武器从"槽位 → 世界实体 → 飞行 → 落地"的完整状态流，
> 以及跨周期（拾取→放置→再投掷）需要携带的运行时状态。
> 主要代码：`PlayerItemInteractionComponent.TryHandleDrop`、`RigidBodyWorldItemEntity`、
> `PlayerInventoryComponent`（家具槽）、`ThrowCoreEffect`（件生成）、构筑卡 `ThrowRecallEffect` 等。

---

## 1. 载体与槽位：同一个道具在"栈"与"实体"之间来回换壳

| 阶段 | 承载者 | 说明 |
|---|---|---|
| 在背包里 | `InventoryItemStack` | 家具→**家具槽** `FurnitureSlotStack`（只能 1 件）；投掷武器→快捷栏/背包 |
| 出手 | **新世界实体** | 由 `WorldItemSpawner.SpawnFromStack` 生成。主动投出走 `ApplyThrowImpulse`，受击脱手走 `DropOnHit` |
| 落地销毁/归还 | 实体 `QueueFree` | 一次性道具销毁；武器回到原槽位并销毁实体 |
| 捡回 | 写入**新栈** | 实体销毁前把状态写回家具槽栈 |

**⚠️ 最重要的坑：每次拾取/提取都会新建栈。**
- 刚体拾取时，`RigidBodyWorldItemEntity.CreateFurniturePickup` 先把该件状态写入新栈，再交给 `PlayerInventoryComponent.AddFurnitureItem` 入槽。这样 `FurnitureSlotChanged` 的订阅者能读到完整状态。
- `PlayerInventoryComponent.TryExtractFromFurnitureSlot` 用 `new InventoryItemStack(FurnitureSlotStack!)` 复制整栈后清槽。

放置、投出和受击脱手都由 `SpawnDroppedItem` 生成新实体，`RigidBodyWorldItemEntity.InitializeFromStack` 复制家具栈。

| 标记 | 含义 | 出手搬运点 | 拾取写回点 |
|---|---|---|---|
| `RuntimeSourceTag` | 投掷核心"件"身份 | `SpawnDroppedItem` | `CreateFurniturePickup` |
| `CoreSource` | 生成该件的核心实例来源 | 同上 | 同上 |
| `RuntimeIsThrowCoreCopy` | A_007 复制件身份（恢复乱码滤镜） | 同上 | 同上 |
| `RuntimeThrowCountUsed` | 投掷耐久已用次数（B_006 对象撤回） | 同上 | 同上 |
| `TransformState` | 单件家具的靠近变形判定 | `InitializeFromStack` | `CreateFurniturePickup` |
| `Issue` | 机台本次借出的唯一家具 | `InitializeFromStack` | `CreateFurniturePickup` |

**靠近变形**由 `EnemyDelayedSpawner` 通过 `DestroyTargetPath` 关联本件家具。未判定（`Unchecked`）的家具仅在同房间的玩家进入触发区后按场景概率判定一次。判定不变形（`StayFurniture`）后再次拾取、重建或靠近都不再判定。判定成功（`Transforming`）立即停止接受拾取，按配置延时生成变形场景。各实例共用的 `ItemDefinition` 不保存判定。携带家具切场景时，`InventoryTransitData` 在局内内存快照中保留此结果。

投掷、回弹、受击脱手和搬运期间暂停检测。若拾取前尚未判定，放置或「对象撤回」留场后仍可判定一次。普通一次性家具仍按原有规则销毁。

**单件借用家具**由 [RoomFurnitureSupply](scripts/environments/RoomFurnitureSupply.cs) 监听所引用机台的 `FurnitureDispensed`。出货后，[FurnitureIssue](scripts/items/world/FurnitureIssue.cs) 跟踪该件的当前持有人或世界实体。机台用 `DispenseBlocked` 暂停出货，拾取、投掷、放置、受击脱手均沿用这一次借用。清槽后的延迟脱手允许等一帧，持有中、已有实体或已撤销的旧栈均不能重复生成。借用物不进入跨场景快照，A_007 跳过该高亮目标，B_006 不改写无限留场次数。

F_c1 入口的[机甲盾墙](scenes/items/Furniture_F_shield.tscn)沿用 Lv1 家具的投掷、脱手和回弹参数。每次出货或重新部署都恢复 `KeepAfterLanding = true` 和 `KeepThrowLimit = 0`。投空落地后向前滚，撞墙或命中目标时反向弹开，受击脱手时原地回弹。机台借出的家具在回弹结束后才恢复地面碰撞和平台承载。手持、飞行、脱手下落和回弹期间均不提供掩护。

盾墙落稳后挡人、挡弹。场景开启 `HitFeedbackWhenIndestructible`，正伤害按家具受击冷却播放闪白、抖动和金属撞击音，保留 `Destructible = false`，不扣耐久。`GroundAnchor` 与 `PlatformGroundProbePath` 共用刚体原点标记。落坑时使用[通用坠落动画](ITEM_FALL_VISUAL_USAGE.md)和 `fall_shield` 外观。

本房玩家掉坑时，即使盾墙仍在平台上，也会撤销旧件，回岸后机台才恢复计时。持有者或盾墙离房、盾墙落坑消失时同样撤销并重新计时。卸载机台时只清理本次借出的实体或对应家具槽。编译后用 [RunShieldSupplyChecks.ps1](scripts/tests/RunShieldSupplyChecks.ps1) 在隔离目录中运行 [ShieldSupplyProbe](scenes/tests/ShieldSupplyProbe.tscn)，加 `-Rendered` 可保存出货、受击、持有与落上平台的截图。

**绑定原实例的临时家具**使用 [IBoundFurniture](scripts/items/IBoundFurniture.cs)。[投掷 Yui](scripts/companions/P2ThrownSkillHandler.cs) 将原 P2 与临时家具栈绑定，禁止通用提取和跨场景快照。放下直接恢复 P2。投出时先绑定 `TryBindThrowLanding`，成功离手才清槽并计技能冷却。预览和实体使用相同的投掷修正，禁用穿透、分裂和撤回。撞击后完成回弹或自然落地时，刚体将实际地面位置回报给对应会话并释放。掉坑、提前销毁或卸载也只回报一次中断。

**投掷武器不同**：出手时**不从背包提取**（`extractedFromInventory = false`，原 stack 留在快捷栏），
飞行的是临时副本 `IsDisposableCopy = true`；CD 记在原栈上并**挪到实体**（`ThrowCooldownRemaining`）。

[Yui 投掷支援](P2_SKILL_SYSTEM.md#投掷支援实施细节) 通过 [ThrowWeaponLauncher.LaunchForSupport](scripts/items/ThrowWeaponLauncher.cs) 传入实际槽位、武器栈、出手点与目标点。仅在成功发射后给原栈计冷却。飞行副本以 Yui 脚下为判定行，`LastDroppedBy` 仍是玩家。即时效果可实现 [IThrowSourceStack](scripts/fx/IThrowSourceStack.cs) 接收原栈。回旋镖回收时按引用查找，换槽后仍能认出原栈，原栈离栏则不清除其他物品的冷却。

---

## 2. 世界实体状态机（`RigidBodyWorldItemEntity`）

```
spawn → ApplyThrowImpulse(方向 × ThrowImpulse)
  │   置位：_isThrown、_inFlight、_impactArmed；ZIndex = ItemDefinition.ThrowZIndex（默认 3）
  │        判定盒/影子投影到地面行；root 位置**停在投掷起点不跟随**
  ▼
飞行（脚本抛物线，非物理；水平速度 = 距离 / 时长，时长取档位 ThrowDuration）
  ├─ 命中敌人（StopOnHit 且未携带 B_008 穿透）→ 结算伤害段 → 停止
  ├─ 撞永久空气墙（CheckWallHit，共用 throw_blocking_wall 标记并兼容旧 AirWall）→ 停止
  └─ 飞尽（phase ≥ 1）→ 落点 AoE 伤害（一次性道具）→ 停止
  ▼
停止收尾（三个等价入口：落地 / 命中停止 / 回弹自然停止）
  ├─ BounceAfterStop → _bouncing（脚本回弹：重力积分 + 地面行反弹衰减）
  │    · 地面行 = _bounceGroundY = _throwJudgmentY + LandingOffsetYDelta（本件自己的落点行，
  │      A_008 分裂件各行不同；写死基准行会把偏移件拽回去）
  │    · 水平方向分两种：撞击停止 → **反方向**弹开（撞墙/撞人的原语义）；
  │      完整抛物线干净落点 → **顺势向前**滚（StartBounce(forwardHorizontal: true)）
  │    · B_006 保留件在"完整抛物线干净落点"也走这一段（否则干净落点是直接定格，没有物理感）
  └─ 直接进入计时段
  ▼
_landingHideTimer = LandingHideDelay
  ├─ 一次性道具 → DestroyItemAtLanding → 销毁动画 → Destroy()
  │      （OnThrowDestroy 特效链 + Destroyed 广播 → A_004 冲击投放爆炸）
  └─ 投掷武器  → HideItemAtLanding → _inventoryReturnTimer = ThrowWeaponCooldown
                 → ReturnToInventory（回投掷前预占槽位）
```

家具投出时立即关闭静态阻挡。命中敌人时，`AreaEntered` 仍处于物理查询期间，恢复静态碰撞形状和冻结刚体都应延后到查询结束。可在[轨道靶场](scenes/newlevels/D_challenge_rail.tscn)用办公椅命中移动敌人验证。

**判定层 vs 视觉**：视觉由内部 `RigidBody2D` 承载（位置/抛物线真实位置），
判定盒与影子被投影到"投掷者地面行"`_throwJudgmentY`（A_008 分裂件的判定行随 phase 漂移到各自终点行）。
→ 所以**飞行期间 root 节点位置是过期的**（还是在投掷起点）。

**图层**：出手时 `ZIndex` 被覆写为 `ThrowZIndex`（默认 3，"飞行途中在最上层"）；
家具场景根节点是 2。**落地后仍活着的实体必须还原**（见 §5）。

**永久空气墙**：`ThrowWallCollision` 供实体飞行、回弹及轨迹预览共用。GridFloorGenerator 给实际 `Walls` 碰撞体添加 `throw_blocking_wall` 组，旧场景 `AirWall` 无需修改。保留原有视觉位置上的水平射线、前视距离和碰撞层；遇到非墙物理体时按 RID 排除后继续查墙，普通家具本身不因此成为永久阻挡。`StopOnHit=false` 仅放行伤害目标，永久墙仍阻挡。撞墙后的停止、回弹、销毁和武器归还继续使用原有流程；本改动不新增碰撞层，也不改变房间临时战斗封锁的语义。

验证入口：`scripts/tests/RunThrowWallChecks.ps1`。隔离存档，覆盖正式/测试容器绑定、CounterA/CounterB/公文包左右飞行、墙体重命名、旧 AirWall、非墙遮挡、开放通道、预览与 StopOnHit=false 的实际撞墙收尾。销毁美术仅在测试副本中禁用，本专项不替代完整楼层战斗验收。

### 受击脱手

主角场景将 `PlayerHitState.ItemInteraction` 指向物品交互组件，组件的 `HoldingAttachment` 指向举物挂点。`Hit.Enter` 在受击动画改变姿势前调用 `DropFurnitureOnHit`。

1. **触发条件**为实际进入受击硬直且家具仍在槽内。站立、跑动、投掷前摇、蓄力都适用，包含所有等级、乱码块和复制件。只取家具槽，跳过绑定的 Yui。尚未入手、已经离手的家具以及快捷栏投掷武器均不受影响。
2. **受击当帧**记录玩家脚下位置和举物高度，立即清槽、解除负重、取消未完成的投掷。物理通知期间在同帧安全时点生成实体。玩家原有受击硬直、无敌和闪避窗口不变。
3. **下落表现**从举物高度沿原处竖直下落，取不到挂点时沿用道具出手高度。下落时绘制在角色后方，避免重物遮挡玩家。脱手、下落和回弹与正常飞行共用 `UpdateFlightProjection`。判定区和影子始终投影到脱手时的地面位置，影子随高度缩放，玩家被击退不会带走投影。「对象撤回」使家具静止留场时才恢复场景中的判定区和影子偏移。
4. **首次触地**时，`TryResolveThrowLanding` 先检查坑洞，确认有地面后播放落地声并按正常投掷范围结算一次伤害和水平击退。只命中此刻在原房间落点范围内的敌人。与落点 X 重合时按脱手时的朝向推出。下落期间、回弹及再次触地均不出伤。关闭回弹仍有首次触地伤害，落坑或落地前卸载则没有。
5. **构筑**沿用投掷修正，取消本次「投掷预载」蓄力，跳过「进程分叉」。「对象撤回」在脱手时计一次使用，次数未耗尽时可重新拾取。实际销毁时「冲击投放」「连锁响应」「故障析出」仍按各自条件触发。家具本身不会砸伤玩家，连锁 Emoji 炸弹仍可自伤。
6. **免硬直**保留家具。无敌、完全格挡、小伤免硬直和霸体都不触发脱手。「进程锁定」在家具槽变化时同步更新霸体和 15% / 30% 减伤。
7. **可变形家具**在受击脱手期间暂停检测。「对象撤回」使打印机留场后，只有未判定过的实例才恢复检测。

运行 [RunHeldFurnitureHitChecks.ps1](scripts/tests/RunHeldFurnitureHitChecks.ps1) 验证。日志逐帧记录本体高度、地面行、判定区和影子坐标。加 `-Rendered -ShowCollisions` 可在 `.godot/held-hit-check` 的本次运行目录中查看带碰撞形状的截图。通过 `HitboxAreaPath` 确认伤害判定区，`GrabAreaPath` 指向的拾取区不负责出伤。

### 家具飞行拖尾与碰撞反馈

普通家具和分裂件出手时读取项目设置 `kuro/effects/furniture_throw`。武器和绑定同伴的临时投掷不挂载该效果。单件家具可关闭 `ThrowFeedbackEnabled`，或用 `ThrowFeedbackOverride` 替换预设。默认取受击精灵或描边精灵的世界范围。留白较多、带偏移或使用特殊材质时，可在 `ThrowVisualAnchor` 指定主体精灵或标记点。

- [FurnitureThrowFx.tscn](resources/effects/FurnitureThrowFx.tscn) 的 `TrailMode` 默认使用 `Afterimage`。飞行时按实际位移采样主体 Sprite2D 或 AnimatedSprite2D 当前帧，保留图集分帧、裁剪、偏移、翻转与世界变换。残影复用纹理和少量静态精灵，不带地面阴影、交互描边、子特效或碰撞。穿透期间继续采样，飞行结束后已有残影原地淡出。
- 拖尾的 `SmallProfile`、`MediumProfile`、`LargeProfile` 取出手时的有效等级，无档使用小档。三级的残影上限 `MaxCount` 为 2 / 3 / 4，最小采样间距 `Spacing` 为 72 / 56 / 38 px，寿命 `Lifetime` 为 0.10 / 0.14 / 0.18 秒，初始不透明度 `StartAlpha` 为 0.30 / 0.40 / 0.50，最大尾长 `MaxLength` 为 200 / 260 / 340 px。将对应档位的数量上限设为零可仅关闭该档残影。
- 多层美术通过 `ThrowVisualAnchor` 指向单独可见的主体，如无人机的机身动画或餐车的原图。标记点、无法直接复用的 Shader 材质、缺失的主体贴图或缺失的档位配置会回退到 `Ribbons`。也可在预设里直接选 `Ribbons`，沿用各条 Line2D 的宽度曲线、渐变和独立的寿命与长度限制。任一模式关闭拖尾都不影响碰撞特效。
- `WallEffect` 复用飞行和回弹的查墙交点与法线。`TargetEffect` 在直接命中的伤害被接受后，取空中主体迎击侧的视觉点。穿透时沿用原有目标去重，贯穿补算和落地范围伤害不生成碰撞。两个场景引用均可单独留空。
- 家具每次出手时，`FurnitureThrowFx.Attach` 用 `ItemDefinition.EffectiveTier(Modifiers, 0)` 记录当次有效等级。轻量化和重量化计入整体档位，攻击、血量、距离和击退的专属偏移不参与。穿透、分裂件和回弹再撞墙沿用出手档位，飞行中更换构筑从下次投掷生效。销毁烟雾仍使用家具原始档位。
- `ThrowContactFx` 的 `SmallProfile`、`MediumProfile`、`LargeProfile` 分别调节三档表现。`SizeScale` 作用于光芯、放射笔触和碎屑，默认倍率为 1、1.2、1.5。数量和时长分别配置。倍率仅作用于新建的特效实例，无档或对应资源留空时使用场景基础值。自定义碰撞场景可实现 `IThrowContactTierEffect` 在入树前接收有效档位。
- 半椭圆亮边的长轴沿碰撞面，短轴沿法线。`RimMinorRadius` 控制弯曲深度，各档共用。`RimMajorRadiusScale` 和 `RimWidthScale` 分别调节基础长半径和线宽，独立于 `SizeScale`。`RimScaleRange` 控制亮边从出现到开始淡出的扩张幅度。
- [ThrowContactFx.tscn](resources/effects/ThrowContactFx.tscn) 提供光芯、弧线、放射笔触和碎屑的形状、颜色、时长及运动参数。替换场景用 Node2D 根节点，局部 +X 指向反弹侧，相对 Z 值叠加在家具层级上。碰撞特效与家具同父，独立播放并自行释放，不追随回弹。命中和击退验证见 `scripts/tests/RunThrowKnockbackChecks.ps1`。

---

## 3. 组语义（入组时机决定卡的联动）

| 组 | 何时入组 | 谁在消费 |
|---|---|---|
| `throwcore_piece_identity`（件身份） | 直接生成 / 放置 / 投掷 **都入** | A_004 摧毁爆炸的过滤条件；B_006 保留判定 |
| `throwcore_generated_furniture`（脉冲组） | **仅放置时**入组 | 长按核心键清场、A_002 脉冲扩散、A_003 节点串联（都按此组枚举） |
| `throwcore_copy_furniture` | A_007 复制件 | 拾取→放置恢复乱码滤镜 |

投掷件**不恢复脉冲**是原设计（投掷件落地即销毁，不需要在场身份）；
B_006 让投掷件落地保留后，收尾时才补入脉冲组（见 §5）。

---

## 4. 拾取条件

1. `IPlayerPickup.PickupArea` 声明物品的拾取区。主角的 `InteractionAreaPath` 指向 `GrabArea`，普通拾取只接受与它重叠的拾取区。攻击区、空区域和失效的区域引用都不能触发拾取。仅未配置区域的角色使用 `PickupRange` 距离检测。
2. 高亮和短按 `take_up` 共用 `FindPickupTarget()`。按房间、遮挡和 `CanPickupByActor` 筛选后再选最近目标。刚体的 `IsPickupAvailable` 排除投掷全周期、同伴搬运、已拾取和销毁中的物品，另检查掉落飞行状态及可用容量。
3. 普通拾取锁定目标后进入 `PickUp`，动画结束时复核同一对象。中断或卸载会清除请求。闪避期间符合条件的目标直接入手。最终由 `TryPickupByActor` 复核并执行 `TryTransferToActor`，家具经 `AddItemSmart` 放入家具槽并写回 §1 的运行时标记。

---

## 5. B_006「对象撤回」的接入点（投出不再销毁）

| 环节 | 位置 | 行为 |
|---|---|---|
| 出手 | `ThrowRecallEffect.OnPieceThrown` | 仅对**本次投掷原件**置 `KeepAfterLanding = true`、`KeepThrowLimit = TierValues[当前层]`（层1/层2 = 2/3 次；分裂件不经 `PieceThrown`，故不标记） |
| 落地判定 | `RigidBodyWorldItemEntity.ShouldKeepAfterLanding` | `KeepAfterLanding && !IsThrowWeapon && ThrowCountUsed < KeepThrowLimit` |
| 收尾 | `FinalizeKeptAfterLanding()` | 还原飞行投影/碰撞/阴影 → **`SyncRootToBody()`** → **`ZIndex = _initialZIndex`** → 清投掷标记 → 补入脉冲组 → 变成普通可拾取世界物 |
| 耐久 | `ThrowCountUsed`（实体）/ `RuntimeThrowCountUsed`（栈） | 出手 +1、拾取写回；第 N 次投掷照常结算，落地走正常销毁 |

**为什么收尾要做这三件事**（都是踩过的坑）：
- `SyncRootToBody()`：root 位置飞行期不跟随，而高亮/拾取距离/遮挡判定都用 root 位置 → 不同步会"站在道具旁没高亮、站在投掷起点却提示可拾取"。
- 还原 `ZIndex`：不还原则保留件永远盖在所有家具之上（图层与放置件不一致）。
- 补入脉冲组：保留件从此是"在场核心件"，长按清场/A_002/A_003 都该认它（仅补有件身份的件，天然家具扔出后不补）。

---

## 6. 快速自检清单（改投掷相关逻辑时逐条过）

- [ ] 新增的跨周期状态，是否在 `TryExtractFromFurnitureSlot` **和** `TryPickupByActor` 两处都搬运了？
- [ ] 新增的物体是否会被 `IsPickupAvailable` 误判（飞行中被选成"最近可拾取"）？
- [ ] 落地后仍存活的实体：root 位置、`ZIndex`、碰撞、影子/判定盒投影 是否都还原了？
- [ ] 组：该实例此刻应该在"件身份"组，还是"脉冲"组（在场件）？
- [ ] 销毁路径（`DestroyItemAtLanding` / `RequestDestroy` / 攻击破坏）是否与 A_004、B_007 的过滤条件一致？

## 7. 命中击退方向（2026-12-08）

- 飞行中直接撞击和贯穿扫描命中，沿本次命中前的水平速度击退；速度接近零时回退到该实体记录的`_throwHorizontalVelocity`。仅取X轴，不把视觉抛物线的Y分量作为击退，也不读取玩家出手后可能改变的朝向。两种速度都为零时不强制向右推。
- 根节点可能仍停在`ComputeDropPosition`按家具半宽偏移后的生成位置，实际飞行的是内部RigidBody2D。不得使用“敌人X－实体根节点X”决定飞行击退；这会使近距离CounterA/CounterB等大体积物品反向击退。
- 落地范围伤害单独传入`knockbackOrigin`，取实际AttackArea/Hitbox的地面投影位置，从该落点向两侧水平推；目标与落点X重合时沿该次投掷方向。贯穿扫描的形状中心不是离心中心，不能混用。
- `DealDamageOnLanding`提供落点中心，`DealDamageInScanShape`/`DealImpactToActor`传递这一命中上下文，统一由`ApplyKnockback`解析方向。伤害仍走DamageDispatcher，击退仍走GameActor.ApplyKnockbackDisplacement，由既有ForcedMovement等门控处理；距离、时长、伤害值、扫描范围与拾取/归还生命周期保持原有规则。
- 验证入口：`scripts/tests/RunThrowKnockbackChecks.ps1`，使用隔离APPDATA/LOCALAPPDATA。CounterA、CounterB及公文包的真实实体场景完成146项检查，覆盖左右近距离与远侧目标、速度归零回退、速度优先于旧方向、玩家反向朝向、贯穿命中、落点左右/中心目标、距离与时长及位移免疫。构建0错误，测试进程退出码0。测试副本清空销毁美术EffectEntries以隔离与本项无关的开箱预热，未写回正式资源，也不将此专项描述为销毁特效或完整战斗关卡验收。
