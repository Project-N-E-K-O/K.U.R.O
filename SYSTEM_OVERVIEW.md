# 项目系统概览

本文件用于快速了解当前核心系统的代码入口、主要职责与典型用法，便于团队成员或 AI 协作者定位资源。

## 1. 效果 / 属性系统

- `scripts/core/GameActor.cs`  
  - 所有玩家/敌人实体的基类，统一持有 `EffectController` 与 `StatProfile`。  
  - `_Ready()` 中自动挂载 `EffectController`，并通过 `ApplyStatProfile()` 将 `CharacterStatProfile` 中的基础属性与常驻效果套用到角色。  
  - 公开 `ApplyEffect(ActorEffect effect)` / `RemoveEffect(string effectId)` 方法供外部添加/移除效果，并在 `TakeDamage(int damage, Vector2? attackOrigin = null, GameActor? attacker = null)` 中提供 `DamageIntercepted` 事件（`DamageEventArgs` 给出攻击方向/来源），供格挡、减伤等效果在受击前干预伤害；可选的 `attacker` 参数会透传到 `DamageEventBus.Publish(attacker, target, damage)`，用于记录伤害来源供效果（如眩晕/反击）引用。

- `scripts/core/effects/EffectController.cs`、`ActorEffect.cs`、`FreezeEffect.cs`、`SimpleSpeedEffect.cs`、`DirectionalBlockEffect.cs`、`StunEnemiesEffect.cs`  
  - `EffectController` 承担角色效果的生命周期管理：`AddEffect()`、`AddEffectFromScene()`、`RemoveEffect()`、`ClearAll()`。  
  - `ActorEffect` 为 Buff/Debuff 抽象基类，内置持续时间、叠加、Tick 等机制；`FreezeEffect`、`SimpleSpeedEffect` 展示如何扩展。`DirectionalBlockEffect` 通过订阅 `DamageIntercepted` 实现扇形格挡；`StunEnemiesEffect` 则在前方一定角度/距离内批量施加 `FreezeEffect`，常被武器主动技能复用。  
  - 在 Godot 中可将 `ActorEffect` 子场景直接拖入 `EffectController` 或通过 `ItemDefinition`/`StatProfile` 动态实例化。

- `scripts/effects/RestoreHealthEffect.cs`、`RestoreFullHealthEffect.cs`、`IncreaseMaxHealthEffect.cs`、`PeriodicItemGrantEffect.cs`、`TeleportStrikeEffect.cs`、`ExecuteTaggedEnemiesEffect.cs`、`YaomengDualSynergyEffect.cs`、`HealAttackTargetsEffect.cs`  
  - `RestoreHealthEffect` 用于食品等一次性回复：被 `ItemDefinition` 以 `OnConsume` 触发时立即调用 `GameActor.RestoreHealth()`，随后自我移除。  
  - `RestoreFullHealthEffect` 是对全量治疗的封装（直接将 `CurrentHealth` 与 `MaxHealth` 置为同一值），供稀有食物/药剂引用。  
  - `IncreaseMaxHealthEffect` 用于永久提升 `MaxHealth` 并附带少量即时治疗，常被“可永久增益”的食品绑定。  
  - `PeriodicItemGrantEffect` 在 `OnEquip` 等触发后常驻，自带计时器循环向拥有者背包发放指定物品，可通过 `PropertyOverrides` 调整间隔、物品路径、数量与是否需要空槽。  
  - `TeleportStrikeEffect` 在触发瞬间移除碰撞层、将玩家传送至前方距离并对经过路径的敌人造成伤害。  
  - `ExecuteTaggedEnemiesEffect` 目前提供秒杀框架导出属性，后续可接入实际的敌人标签系统。  
  - `YaomengDualSynergyEffect` 监听玩家背包，只有当 `weapon_a0_yaomeng1` 与 `weapon_a0_yaomeng2` 同时存在时才设置 `PlayerWeaponSkillController` 的冷却缩放并同步缩短 `GameActor.AttackCooldown`。  
  - `HealAttackTargetsEffect` 订阅 `DamageEventBus`，当效果拥有者命中目标时为目标回复指定生命值，可通过武器被动技能复用实现“反向治疗”类玩法。

- `scripts/core/stats/CharacterStatProfile.cs`、`StatModifier.cs`  
  - 角色属性系统（效果子类的特例），可在 tscn 指定 `StatProfile`。  
  - `StatModifier` 目前支持对 `max_health`、`attack_damage`、`speed` 等基础数值执行加法或乘法，`CharacterStatProfile` 也可附带一组常驻 `ActorEffect` 场景。

- `scripts/items/effects/ItemEffectEntry.cs`、`scripts/items/ItemDefinition.cs`  
  - 物品可配置 `EffectEntries`，指定触发时机（`OnPickup` / `OnEquip` / `OnConsume` / `OnBreak`）与对应 `ActorEffect` 场景。  
  - `PropertyOverrides` 允许在不复制 tscn 的前提下覆盖效果脚本的导出属性（例如为不同武器设置 SpeedMultiplier），`ItemDefinition.ApplyEffects()` 在实例化后会自动写入这些覆盖值。  
  - `ItemDefinition.ApplyEffects(actor, trigger)` 封装了统一的施加逻辑，`WorldItemEntity`、背包、武器技能等模块在需要时调用即可；`OnBreak` 目前用于耐久耗尽时触发一次性奖励（如 `resources/effects/BreakRewardCoins.tscn` + `GrantCoinsEffect` 为玩家补偿金币，或附加临时 Buff）。

## 2. 物品 / 背包 / 武器系统

- 商店商品与奖励：`scripts/systems/shop/`、`scripts/systems/rewards/`，当前配置与实施规范见 [SHOP_SYSTEM.md](SHOP_SYSTEM.md)
  - 2026-12-05已接入 [REWARD_SYSTEM.md](REWARD_SYSTEM.md) 的共享 RewardCatalog、四张奖励CSV、宝箱分档概率与来源策略。商店卡牌升级无目标时保留商品并锁定，条件恢复后开放；状态通知合并更新缓存、成交实时复查。替换资格查询不消费随机数。多词条清场结算、挑战子类型分组和配置入口见 [CHALLENGE_ROOM_SYSTEM.md](CHALLENGE_ROOM_SYSTEM.md)。钥匙和具体谜题仍未加入。
  - ShopOfferDefinition 配置 OfferId、Product、BasePrice、Stock、SelectionWeight，以及 IconOverride/NameOverride/DescriptionOverride。覆盖字段留空时读取奖励默认信息；没有任何图标时使用目录 FallbackIcon 或 Godot 占位图。售价属于商品条目，奖励和 ItemDefinition 不保存商店价格；同一奖励可以被不同商店以不同价格出售。
  - RewardDefinition 只负责内容展示、领取条件和实际发放，不维护售价或库存。ItemRewardDefinition 引用既有 ItemDefinition，其 Icon/DisplayName/Description 为默认来源；Quantity 独立于商店 Stock，表示每次购买发放数量。HealthRewardDefinition.Amount 同时用于说明模板 {Amount} 与实际治疗，满血不可购买；ExperienceRewardDefinition.Amount 同时用于说明与现有 SamplePlayer.AddScore 升级进度，不直接追加一次升级。BuildServiceRewardDefinition 将保底、升级、替换、预约、排除和体验服务委托给唯一的 BuildSelectionManager；宝箱专属的免费刷新、额外候选等暂不进入默认商店。
  - RandomItemRewardDefinition 仅在生成商品时从 Candidates 抽取一次，转换成具体 ItemRewardDefinition；ShopOfferInstance 保存本次解析出的奖励副本、图标、名称、说明、基础价及剩余库存。购买和重新展示不再抽取；修改定义资源的数值也不改变已经展示的奖励快照。模板可用参数由奖励类型提供，未知参数使商品解析失败并给出配置提示。
  - ShopCatalog 是商品候选目录，与统一酒店 RoomCatalog 无关。Pools 非空时按 ShopOfferPool.Count 分池抽取，权重只在池内归一化；各池 AllowDuplicates 控制同一商品定义是否放回。旧 Offers/OfferCount 保持兼容；零/负/非有限权重不参与随机。ShopInventoryController 是每个房间的本地库存所有者，只初始化一次，资源候选共享但库存状态不共享。
  - `resources/shop/DefaultShopCatalog.tres` 默认 1 个随机武器位 + 2 个卡牌服务位。普通武器权重 70、价格 10，稀有武器权重 30、价格 15；独立普通 12 件/稀有 8 件武器候选，实例化时确定具体武器。服务池包含奖励表中标注商店的八类服务，宝箱专属金币、经验、刷新和额外候选不加入。原有固定武器/经验资源及治疗奖励类型仍可供其他目录使用。商品定义在 resources/shop/offers/，内容在 resources/rewards/；价格是可编辑的初始配置值，尚未进行经济平衡。服务图标尚未绘制，使用目录占位图，可在奖励 Icon 或商品 IconOverride 更换。所有检查器资源名称及分组使用英文。
  - C_shop_01 的 ShopInventory 引用该目录，原有 Environments/floor 保留，不添加家具、波次或战斗封锁。ShopDisplay 按 Slots 下三个 Marker2D 的实际位置展示商品；地面没有名称/库存文字，仅在图标下方显示金币图标和价格数字。靠近时普通商品蓝色描边、稀有商品紫色描边，不绘制圆形高亮；信息面板显示名称、说明、交互键和必要的购买反馈，不重复价格/余额/库存。售罄后商品整体隐藏并退出聚焦，默认库存 1 时购买后立即消失。金币不足、满血或背包已满时显示服务返回的原因，不扣钱。商品展示不是免费拾取物。
  - Stage_test 的显式房间场景按统一目录路径取回 RoomDefinition，因此 C_shop_01 在小地图显示商店房型。测试场景通过既有 BattleHUD 提供金币/快捷栏，Debug/StartingGold 默认 100；退出仅释放自己创建的 HUD。正式酒店若选中同一商店场景，也复用该本地展示组件，无需复制商店逻辑。
  - ShopPurchaseService.TryPurchase(offer, buyer, priceMultiplier) 统一校验库存、领取资格、金币并发放奖励。普通商品成功发放后减少库存；IInteractiveReward 选择型商品按交互键后先扣款、消耗一份库存，再生成候选并显示选牌，确认只发放奖励、不重复扣款。按钮为“放弃”，主动放弃或返回不退款、不恢复库存；窗口失败、候选失效、发奖失败及库存退出/新局重置等系统中断才回滚金币和本次库存。折扣倍率 0～1，成交价向上取整，不回写基础价；交易锁覆盖同一买家及同一商品，防止 GoldChanged/库存信号回调重入购买。退款使用 SamplePlayer.RefundGold，不通过 AddGold 产生额外收入统计。
  - PlayerInventoryComponent.GetSmartAddCapacity 提供只读容量预检，遵循已解锁武器槽、武器携带上限、投掷预占槽及家具槽规则。物品奖励完整装得下才执行，跨多槽堆叠分批调用原 AddItemSmart；不修改普通拾取的选槽规则，也不把商品直接塞进当前没有 UI 的 Backpack。

- 可破坏物的导航占地：`scripts/core/CollisionNavigationObstacle2D.cs`、`NavigationRebakeCoordinator.cs`
  - Gate、两种魔爪罐和 DestructibleWall 的独立 NavigationObstacle2D 子节点挂载 CollisionNavigationObstacle2D，并直接加入 navigation_polygon_source_geometry_group；CharacterBody2D 根节点不作为静态碰撞烘焙源。现有家具继续使用原 StaticBody2D 导航源，同一占地不重复添加两种来源。
  - CollisionShapePath 默认指向 ../CollisionShape2D，只接受实体 PhysicsBody2D 的碰撞形状。支持矩形、圆、胶囊和凸多边形，轮廓包含形状偏移、旋转与缩放；不使用 HitArea 或美术包围盒。工具模式自动更新编辑器轮廓，运行时自动同步形状替换、尺寸、禁用、实体碰撞层、移动与移除。
  - 导航阻挡仅在 BlockNavigation 开启、实体形状有效且未 disabled、所属物理体 CollisionLayer 非 0 时启用 AffectNavigationMesh。CarveNavigationMesh 默认 false，保留导航角色半径的安全间距；AvoidanceEnabled 默认 false，局部回避与网格烘焙分开配置。组件不修改物理碰撞层、掩码、受击或破坏阶段。
  - DestructibleWall.ConfigureFootprint 在调整碰撞后立即同步轮廓；OpenPassage 清除实体碰撞层时立即撤下导航障碍，再由现有 0.5 秒防抖协调器重烘焙。动画直接切换实体碰撞的 disabled 状态也会自动同步；仍有实体碰撞的残骸继续阻挡导航。
  - Gate 移动时复用合并重烘焙机制，停稳后更新占地；退出树时撤下障碍并请求重烘焙。协调器同时识别节点自身与子节点的导航源组，跳过 navigation_rebake_excluded 或无 NavigationPolygon 的区域，忙碌的烘焙会重新排队。
  - rogueAI_bumper 当前仅有 HitArea、没有本体碰撞形状，保留不阻挡导航的行为；HitArea 不自动转成导航占地。

- 自动拾取金币：`resources/effects/Coin.tscn`、`scripts/items/pickups/Coin.cs`（类名 `Coin`）
  - 独立的世界拾取物，使用 `assets/effect/coin/金币_000.png`～`金币_004.png` 五张独立序列帧。`Visual/AnimatedSprite2D` 的 default 动画循环播放，当前场景设置为 15 FPS；速度在 SpriteFrames 的 default 动画中设置。静态 UI 金币图标独立配置。
  - 漂浮由拾取脚本控制，翻转由帧动画控制，不再用横向缩放模拟转动；领取时停止帧动画，播放消失反馈。放入房间或 World 后即可运行，不占背包槽，不要求按键，也不作为可投掷/可受伤的 WorldItem。
  - Inspector 中 `CoinAmount` 为金额（默认 1），`AttractionRadius` 为吸附范围（默认 240），`AttractionSpeed` 为速度（默认 900），`CollectionDistance` 为领取距离（默认 40），`PickupDelay` 为出生后等待时间（默认 0.15 秒）。实例化时在入树前设置参数；每个实例单独配置检测 Shape。
  - `CheckObstacles` 默认开启，按 `ObstacleMask`（默认环境层 1）阻止隔墙吸附和领取。射线从金币位置发出，允许金币从包住起点的碰撞体内移出。金币落在宝箱背后或与拾取者之间另有墙体时仍受阻。只向存活、可处理、可见且不在坠落中的 player 组 SamplePlayer 发放。
  - 领取前锁定一次性状态，统一调用 `player.AddGold(CoinAmount)`；现有 GoldChanged 更新 HUD，并由玩家接口记录本局累计收入。反馈播放后自行释放；Collected 信号供外部奖励反馈使用。
  - 金币拾取不显示金额飘字，场景不自带 Label，也不生成 FloatingDamageText；后续若需要飘字，统一复用 FloatingDamageText 场景。
  - 加入现有 `stage_world_items` 清理组；不新增另一份余额，不修改 WorldItem 基础判定。金币场景不是 ActorEffect 或 ItemDefinition，不能直接当作 ItemEffectEntry 或通过 WorldItemSpawner.SpawnFromStack 使用；敌人掉落通过 CoinLootContent 直接生成独立 Coin 实例。
  - 生成示例：加载 PackedScene 后 Instantiate<Coin>()，设置 CoinAmount，将实例加入 World，再设置 GlobalPosition。导出参数及内部状态的用途、单位和特殊取值见 Coin.cs 的变量注释。余额跨真实场景切换的快照仍是独立待接入功能，本场景不更改存档规则。

- `scripts/items/ItemDefinition.cs` + 相关子目录  
  - 描述物品的基础信息、堆叠规则、标签、属性条目 (`ItemAttributeEntry`)、效果条目 (`ItemEffectEntry`)、默认世界场景路径。  
  - `GetAttributeValues()` / `TryResolveAttribute()` 用于查询属性贡献；`ResolveWorldScenePath()` 约定 tscn 资源位置。

- `scripts/systems/inventory/InventoryContainer.cs`、`InventoryItemStack.cs`、`InventoryContainer` 相关文件  
  - 提供通用背包容器，支持栈叠、信号通知、属性聚合 (通过 `ItemAttributeAccumulator`)。  
  - `InventoryItemStack` 封装单个栈的数量、属性查询、标签判定。

- 快捷栏 UI（当前使用的背包界面）见 `QUICKBAR_INVENTORY_GUIDE.md`；`InventoryWindow`（16 格物品栏窗口）已暂停使用。
- `scripts/actors/heroes/PlayerInventoryComponent.cs` + `PlayerItemInteractionComponent.cs`  
  - `PlayerInventoryComponent` 是玩家背包的中央组件：持有 `Backpack` 容器（`BackpackSlots` 默认 5 格）与 `QuickBar` 容器（由 BattleHUD 创建后经 `SetQuickBar()` 注入）。**槽位体系**：`SelectedQuickBarSlot`（数字键切换）是放下/投掷/消耗的目标槽位；`SelectedBackpackSlot`（`item_select_left/right` 切换，`ActiveBackpackSlotChanged` 广播）用于消耗与属性查询兜底；`FurnitureSlotStack`（家具槽，持有可投掷家具）；`SpecialSlots` 特殊装备槽（主武器 `WeaponSlot`，经 `TryEquipWeaponFromBackpack`/`TryUnequipWeaponToBackpack` 装备/卸下）；`ReservedQuickBarSlots`（投掷武器飞行期间预占的快捷栏槽位，防止其他物品占用）。事件 `ItemPicked`/`ItemRemoved`/`QuickBarSlotChanged`/`FurnitureSlotChanged` 驱动骨骼附件与 UI。  
  - `AddItemSmart()` 是统一物品放入入口：选中快捷栏 → 同类合并 → 最左空槽 → 溢出背包（武器受 `MaxCarriedWeaponCount` 限制）。  
  - `PlayerItemInteractionComponent` 监听 `take_up`/`put_down`/`throw`：放下/投掷以 `GetSelectedQuickBarStack()`/`TryExtractFromSelectedQuickBarSlot()` 为源（快捷栏语义），`item_select_left/right` 仅改变背包指针不搬运物品；如缺少 `Throw` 状态则跳过动画直接投掷。`item_use` 调用 `TryConsumeSelectedItem()` —— 仅 `tag_food` 物品被消耗，触发 `OnConsume` 效果、扣减耐久/数量并在必要时触发 `OnBreak`。

- `scripts/items/world/WorldItemEntity.cs`、`WorldItemSpawner.cs`  
  - `WorldItemEntity` 继承 `CharacterBody2D`，负责地面物品的触发检测、拾取、属性/效果传播、投掷阻尼。  
  - `WorldItemSpawner.SpawnFromStack()` 将 `InventoryItemStack` 实例化为场景节点；拾取成功会调用 `ApplyItemEffects()` 把配置效果赋给拾取者。
  - 工厂默认将物品加入可排序的 World 容器或当前场景。调用方可传入 `parent` 指定归属节点。[出货机](PLATFORM_CARRY_USAGE.md#出货机和可选拉杆) 在分房场景下将家具加入所属房间，随房间卸载，同时保留 `stage_world_items` 换关清理。
- `scripts/systems/loot/` + `resources/loot/*.tres`
  - 职责链：`GameActor.LootTable → LootDropSystem → LootDropTable.Pools → LootDropPool.Entries → LootDropEntry.Content`。角色仅在死亡结算时调用入口，系统统一抽取、计算位置及实例数量，内容资源负责生成，拾取场景负责领取；新增奖励内容不向死亡入口增加类型分支。
  - `LootDropPool`：每组有独立的 TriggerChance、SelectionMode、MaxDrops、Presentation 和 SpawnOffset。PickOne 按 Weight 互斥选择一个条目，Sequential 按 Chance 逐条独立判定；两种模式的参数分开。MaxDrops 为成功生成的掉落实例上限，0 为不限，五枚金币计五个实例；出生特效不占掉落数量。
  - `LootDropEntry.MinCount/MaxCount` 是世界实例数量。`ItemLootContent` 从 Items 候选等概率选一个 ItemDefinition，MinQuantity/MaxQuantity 是每个实例的物品堆叠数量，沿用 WorldItemSpawner；`CoinLootContent` 通过导出的 Scene 生成 Coin，CoinAmount 为每枚金额；`SceneLootContent` 可生成其他独立 Node2D 场景。掉落场景入树前设置位置及参数、加入现有换关清理组，并由 LootSpawnContext.PrepareInstance 挂载本次运动组件；WorldItemSpawner 的可选入树前回调仅供掉落使用，普通摆放/投掷生成维持原流程。
  - 统一弹出表现：`resources/loot/DefaultDropPresentation.tres` 提供默认 LootDropPresentation。解析优先级为条目 Presentation → 所在池 Presentation → 默认资源；旧 Entries 表可在表根 Presentation 配置，Enemy_SpecialDrops 文件与必掉武器内容保持不变。普通/精英池显式引用默认资源。旧 ScatterRadius、DefaultImpulse、ImpulseStrength、ImpulseSpreadDegrees 仅保留序列化兼容，新的 LootDropSystem 不再执行这些物理抛洒参数。
  - 出生点为来源相对 SpawnPointPath 指向的 Marker2D 世界坐标，留空或失效回退来源根节点，再加池 SpawnOffset 和条目 PositionOffset。每个实例从同一点生成，一次抽样 HeightRange、DurationRange、ApexRatioRange、StartDelayRange 和 LandingXRange/LandingYRange，不在飞行中重新随机。默认高度 100～160px、时长 0.45～0.7s、最高点比例 0.4～0.5、延迟 0～0.06s、落点 X ±60px/Y ±15px。
  - LootDropMotion 只负责地面根节点插值、视觉向屏幕上方的二段二次曲线与阴影缩放。默认 VisualRootPath=Visual；没有该容器时寻找独立绘图节点。默认 ShadowPath=Shadow，刚体包装物额外读取自身 ShadowPath，因此阴影不会被当作腾空素材。根节点的地面 Y 用于排序；素材原偏移、旋转、缩放保留。独立掉落场景建议使用 Node2D 根节点和 Visual/Shadow 子节点。
  - 飞行期间临时暂停掉落物原 ProcessMode，由独立 Pausable 组件推进，因此吸附、原地漂浮、过期计时及原有运动不会与弹出轨迹竞争；金币序列帧等视觉动画继续播放。武器刚体临时冻结，落地恢复原处理模式/冻结状态与素材变换，Coin 不重复等待飞行已覆盖的 PickupDelay。两种 WorldItem 的拾取和高亮入口只增加飞行状态守门，不修改伤害、投掷或拾取结算逻辑。组件移除可恢复物品，物品删除/换关时组件随之释放，游戏暂停会同时暂停轨迹。
  - 落点使用 LandingCollisionMask（默认环境层 1）检查直线路径及 LandingClearance 圆形范围，最多重试 8 次；候选均不通时回到出生点，掩码 0 关闭检查。这是环境碰撞检测，不以导航网格或美术边缘判断可站立地面。
  - 出生特效配置在 Presentation.SpawnEffects，每项 LootSpawnEffect 配置 Scene、PositionOffset、Scale、Lifetime。某条目首个实例成功生成后，在出生点整批播放一次；无掉落和全失败不播放。特效独立放到 World，入树前设置最终位置及缩放，默认 2 秒兜底释放，Lifetime=0 由特效自身结束，并加入 stage_world_items 参与换关清理。默认资源已配置 shaders/smoke_drop.tscn：6 枚小型分散烟团（0.55 秒）配 8 枚短促 Sparks（0.32 秒，沿用 LaserBeamBTipSplash/Sparks 的细长渐变形状和速度对齐方式），场景 0.9 秒自销毁，资源另设 1.2 秒兜底；不会继承烟雾弹的坠落/伤害逻辑。
  - `NoDropLootContent` 是参与权重的合法空结果，选中后结束该次抽取；空结果或生成失败都不重抽，失败不占成功实例上限。要扩展奖励种类，继承 LootDropContent，或继承 SceneLootContent 并在 ConfigureInstance 中设置入树前参数。
  - 普通表为一个互斥池：普通武器 20%、1 枚金币 30%、无掉落 50%；精英表为稀有武器 50%、5 枚金币 50%、无掉落 0%。每枚 CoinAmount=1，两表 GlobalDropChance/池 TriggerChance 均为 1，不重复乘概率。保留原来的 12/8 个武器候选及表 UID，金币与武器不会在该次抽取中同时生成。
  - 战斗测试控制台的「友军」开关按批次生效，默认关闭。仅支持声明了 `SupportsCombatProfile` 的型号，目前有 [15 种常规敌人和 5 种 RogueAI](EFFECT_STANDARD.md#friendly-roster)。友军在同房测试区内主动索敌，勾选「暂停AI」则待命。「清除」会取消待生成批次、收回本机友军及其在途攻击，并消灭同房测试区内的普通敌人。详见[手动验证步骤](EFFECT_STANDARD.md#attack-checks)。
  - `EnemySpawnConsole.SpawnedEnemiesDropLoot` 默认关闭，`Test_begin` 对普通敌人开启。直接生成和窗口生成都在入树前按开关处理实例的 `LootTable`，不修改共享掉落资源。友军始终禁用掉落和计分。
  - `Enemy_SpecialDrops.tres` 保留原文件、原候选和必掉一件武器规则。旧表的 Entries/Item/DropChance 等序列化字段仍可读取，由兼容入口适配为一个池并执行同一套生成逻辑；Pools 非空时只使用新配置，不同时执行旧条目。
  - 概率是长期期望，没有固定每 N 次必出的保底。金额入账、HUD、拾取资格与拾取飘字约定继续由 Coin 和玩家现有接口负责。

- `scripts/items/tags/ItemTagIds.cs`、`ItemAttribute*`  
  - 定义常用标签/属性集合，背包和逻辑可通过标签快速筛选（如食物、武器）。  
  - `ItemAttributeIds.AttackPower` + `ItemAttributeEntry` 可用于配置攻击力加成，`PlayerBasicMeleeAttack` 会通过 `PlayerInventoryComponent.GetSelectedAttributeValue()` 将当前指针槽位的攻击力属性叠加到基础伤害上。
- `scripts/items/durability/*`  
  - 通过 `ItemDurabilityConfig`、`DurabilityBreakBehavior`、`ItemDurabilityState` 描述和跟踪物品/武器的耐久度。`ItemDefinition.DurabilityConfig` 允许在 Inspector 中为任意物品配置最大耐久、破损行为与修复特性，`InventoryItemStack` 自动实例化状态对象并提供 `HasDurability`、`ApplyDurabilityDamage()`（返回是否新近损坏）、`RepairDurability()` 等入口。  
  - 当 `ApplyDurabilityDamage()` 令耐久降至 0 时，可在调用处传入拥有该物品的 `GameActor`，`InventoryItemStack` 会自动调用 `ItemDefinition.ApplyEffects(actor, ItemEffectTrigger.OnBreak)` 触发损坏属性，实现一次性奖励/惩罚效果。

- `resources/items/Supplies_watermelon.tres` + `resources/items/skills/SuppliesWatermelonPassiveSkill.tres`  
  - 多用途物品示例：既打上 `tag_food` 又打上 `tag_weapon`，`ItemAttributeEntry` 将 `attack_power` 设为 -1，配合被动技能 `supplies_watermelon_passive` 调用 `HealAttackTargetsEffect`，使攻击目标回血。  
  - `EffectEntries` 配置 `OnConsume` + `RestoreHealthEffect` 恢复 3 点生命，`ItemDurabilityConfig` 设为 1 点耐久并配置 `DamagePerUse`/`DamagePerHit`，耗尽即消失（`BreakBehavior = Disappear`），展示食品/武器共存的典型写法。
- `scripts/systems/inventory/InventoryItemStack.cs`  
  - 支持通过 `AddRuntimeAttributeValue` / `SetRuntimeAttributeValue` 为单个物品堆叠写入运行时属性（目前用于武器逐渐成长的攻击力加成）；`TryGetAttribute`、`GetAllAttributes` 会把这些临时属性与原始配置一起返回，确保 `PlayerInventoryComponent.GetSelectedAttributeValue()` 等调用能读取最新数值。
- `resources/items/Supplies_cake.tres`  
  - 另一种食品/武器双属性示例：攻击力 3，使用 `RestoreFullHealthEffect` 做到食用即满血，耐久 1 且配置 `DamagePerUse`/`DamagePerHit = 1`，体现与 `item_use` 输入绑定的高阶回复物品。
- `resources/items/Supplies_pudding.tres`  
  - 攻击力 2 的布丁武器/食品：`OnConsume` 触发 `IncreaseMaxHealthEffect` 永久 +1 最大生命并即时回复 1 点血量，同样采用耐久 1 配置，展示可永久增益的食品实现方式。
- `resources/items/Weapon_A0_lengyue.tres` + `resources/items/skills/WeaponLengyuePassiveSkill.tres`  
  - 攻击力 7 的冷月武器，附带被动技能 `weapon_lengyue_passive`。技能引用 `PeriodicItemGrantEffect`，每 15 秒检查背包是否满载，若存在可用槽位则自动放入一个 `Supplies_watermelon`，帮助玩家维持补给。
- `resources/items/Weapon_A0_yaomeng1.tres` + `WeaponYaomeng1ActiveSkill.tres`  
  - 攻击力 11，主动技能使用 `TeleportStrikeEffect` 实现瞬移伤害，冷却 3 秒；同时挂载 `WeaponYaomengSynergyPassiveSkill.tres` 以加入双武器被动联动。
- `resources/items/Weapon_A0_yaomeng2.tres` + `WeaponYaomeng2ActiveSkill.tres`  
  - 攻击力 4，主动技能引用 `ExecuteTaggedEnemiesEffect` 作为秒杀框架，冷却 4 秒；同样附带 `WeaponYaomengSynergyPassiveSkill.tres`，当与壹式同时存在时通过 `YaomengDualSynergyEffect` 将攻击/技能冷却减半。
- `resources/items/Weapon_A0_plate.tres` + `scenes/items/Weapon_A0_plate_WorldItem.tscn` + `scripts/items/world/ThrowableDamageItemEntity.cs`  
  - 轻型瓷盘武器：攻击力 1、耐久 1。该世界实体脚本继承 `WorldItemEntity`，在 `PlayerItemInteractionComponent` 以“投掷”方式抛出后，会在碰撞 `GameActor` 时根据 `ItemAttributeIds.AttackPower` 造成等额伤害并立即销毁，实现“投掷命中造成伤害”的被动。
- `resources/items/Weapon_A0_neiku.tres` + `resources/items/skills/WeaponNeikuPassiveSkill.tres` + `resources/effects/IncrementAttackPowerEffect.tscn`  
  - “内库”武器：初始攻击力 0，耐久无限。被动技能应用 `IncrementAttackPowerEffect`，该效果订阅 `DamageEventBus` 并在玩家使用此武器命中敌人后调用 `InventoryItemStack.AddRuntimeAttributeValue()`，让该武器的 `attack_power` 永久 +1（数据保存在堆叠的运行时属性中，即使暂时卸下也会保留强化）。
- `resources/items/Weapon_A0_manto.tres` + `resources/effects/HealSelfOnHitEffect.tscn`  
  - “披风”武器：基础攻击 1、无限耐久。被动效果在装备时附加 `HealSelfOnHitEffect`，当玩家使用该武器命中敌人后立即回复 1 点生命值，可通过 `HealAmount` 调整回复值。
- `resources/items/Weapon_A0_computer_A.tres` + `resources/items/skills/WeaponComputerAActiveSkill.tres` + `resources/effects/ComputerAAnnihilationEffect.tscn`  
  - 终端·A：基础攻击 5，只有在命中敌人时才消耗这唯一的耐久。主动技能绑定输入 `weapon_skill_computer_a`，瞬间清除全屏“enemies”组目标；累计释放 3 次后通过 `ComputerAAnnihilationEffect` 弹出报错对话框，玩家确认即调用 `SceneTree.Quit()`，模拟“闪退”演出。
- `scripts/effects/HealSelfOnHitEffect.cs`  
  - 通用被动：监听 `DamageEventBus`，若拥有者为攻击方则按次回复自身生命值，适合需要“命中回血”类武器/护符。
- `scripts/effects/ComputerAAnnihilationEffect.cs`  
  - 主动技能效果：枚举 `enemies` 组逐一 `TakeDamage(int.MaxValue)`，同时在拥有者的 `Meta` 上累计使用次数，超过阈值后生成 `AcceptDialog` 警告并在玩家确认/关闭时强制退出游戏。

- 交互/拾取/放下/投掷流程：  
  - 地图物品由 `TryTransferToActor()` 经 `AddItemSmart()` 放入选中快捷栏、同类堆叠或最左空槽。家具使用家具槽，武器受 `MaxCarriedWeaponCount` 限制，装不下的部分留在地面。入手后按 `ItemDefinition.EffectEntries` 应用拾取效果。
  - 快捷键：`PlayerItemInteractionComponent` 监听 `put_down` / `throw`，以 `GetSelectedQuickBarStack()` 为源槽，通过 `WorldItemSpawner` 生成实体；投掷武器（`IsThrowWeapon`）飞行期间预留原快捷栏槽位（`ReservedQuickBarSlots`），冷却结束后自动归还。  
  - 骨骼绑定：`PlayerItemAttachment` 订阅 `ItemPicked`/`ItemRemoved` 与 `ActiveBackpackSlotChanged`/`QuickBarSlotChanged`，始终展示当前选中物品，放下/投掷时自动清除。  
- 拾取/投掷动画链路：  
  - `PlayerItemInteractionComponent` 统一处理短按 `take_up`。高亮与拾取使用同一个目标筛选方法。主角的 `GrabArea` 必须与物品声明的拾取区重叠，且目标属于当前房间、可以拾取、能放入对应槽位。隔空抓取和可投掷同伴保留各自的范围规则。
  - 待机、走路、跑步、持物待机和持物移动时，有目标才进入 `PickUp`。前闪、后闪及其后摇允许直接拾取，保留 `Dash`。其余状态拒绝拾取请求。
  - 在主角的 `PlayerPickUpState` 配置 `SpinePickAnimation`、原始时长（秒）`PickUpAnimationTotalTime` 和倍速 `PickUpAnimationSpeed`。动画名留空时在下一物理帧提交。提交时只复核进入状态时锁定的对象，受击中断、对象卸载或复核失败会丢弃请求。
  - 投掷流程同理：按下 `throw` 时先切换到 `PlayerThrowState` 播放投掷动画，动画完成后 `TryTriggerThrowAfterAnimation()` 生成并抛出物品。

## 3. 战斗系统

- `scripts/actors/heroes/SamplePlayer.cs`、`scripts/actors/enemies/*.cs`  
  - 玩家/敌人均继承 `GameActor`，围绕 `StateMachine` 与 `AttackArea` 实现攻击、受击、死亡等流程。  
  - 敌人可通过 `EffectController` 应用特殊效果（如 `FreezeEffect`）。
- `scripts/actors/enemies/EnemyC1WaiterA.cs` + `scenes/actors/enemies/Enemy_C1_waiterA.tscn`  
  - C1 侍者敌人：4 点生命值，0.5 秒转身与受击硬直，距离阈值外投掷 `Weapon_A0_plate`（依赖 `WorldItemSpawner` 和 `ThrowableDamageItemEntity`），距离内则触发 1 点伤害的范围击退攻击；冷却、距离、投掷力度等均通过导出属性可调，示范了敌人脚本直接驱动远程/近战双攻逻辑的实现方式。
- `scripts/actors/enemies/EnemyC1WaiterB.cs` + `scenes/actors/enemies/Enemy_C1_waiterB.tscn`  
  - C1 侍者 B：30 点生命值，转身 / 受击各 0.5 秒僵直，依赖 `StateMachine + EnemyAttackController` 调度三段攻击（激光 20%、远程齐射 50%、突刺 30%），并通过 `metadata/guarantee_interval` / `metadata/guarantee_priority` 配置“激光每 4 次、齐射每 3 次必出（冲突时激光优先）”的保底机制。
- `scripts/actors/enemies/attacks/EnemyLaserSweepAttack.cs` + `scenes/actors/enemies/attacks/Laser1Attack.tscn`  
  - “Laser1” 攻击模板：在多组锚点间随机腾空，依序落下 3 段横向激光。每段包含 1.5 秒警示（`Polygon2D` 提示）、1 秒激光判定与可选间隔，期间敌人通过 `DamageIntercepted` 事件获得无敌。锚点、激光尺寸/伤害、段数、前/后摇和位移均可在资源中配置，可直接挂到 `EnemyAttackController` 作为子攻击。
- `scripts/actors/enemies/attacks/EnemyVolleyRangedAttack.cs` + `scenes/actors/enemies/attacks/RangedVolleyAttack.tscn`  
  - 远程齐射模板：可配置齐射次数、每轮射数、射击/齐射间隔以及三种瞄准模式（整段/每轮/每发重新锁定）。支持简单的直接伤害，也可指定 `ItemDefinition` 让敌人投射现有物品（如 `Weapon_A0_plate`），复用 `WorldItemSpawner` 提供的投掷逻辑，适用于构建多段远程攻击。
- `scripts/actors/enemies/attacks/EnemyThrustStrikeAttack.cs` + `scenes/actors/enemies/attacks/ThrustStrikeAttack.tscn`  
  - 简化突刺模板：记录玩家位置后高速突进，抵达后根据 `StrikeDelaySeconds` 延迟判定，最终以常规 `PerformAttack` 输出伤害。可调最小/最大突进距离、冲刺速度与伤害，适合需要“冲到面前→短停→挥击”节奏的敌人。

- `scripts/actors/enemies/attacks/*`、`EnemyAttackController.cs`  
  - 包含敌人的攻击定义与攻势调度逻辑；效果系统可与之协作（如冻结后重置攻击队列）。`EnemyAttackController` 读取子节点的 `metadata/attack_weight`、`metadata/guarantee_interval` 与 `metadata/guarantee_priority`，可在 Inspector 中直接配置概率与“几次攻击后必出”的保底顺序。

- 投掷动画链路  
  - `PlayerItemInteractionComponent` 的 `ThrowStateName` 默认为 `PlayerThrowState`。按下投掷键会先切换状态，播放 `animations/throw`，动画结束后由 `TryTriggerThrowAfterAnimation()` 实际生成/投掷物品。  
  - `PlayerThrowState` 驻留在玩家状态机中，负责播放动画、等待结束并通知交互组件执行投掷，再回到 Idle。

## 4. 动画与骨骼系统

- Spine 相关资源位于 `addons/spine` 与 `animations/spine`，收拢骨骼动画。  
  - 玩家和敌人通过 `GameActor.VisualGroup` 绑定 `SpineVisualGroup`，由 `ResolveSpineSprite()` 获取主骨架，`FlipFacing()` 统一处理左右翻转。独立轮廓骨架按需配置在 `OutlineSource` 中。
  - 自定义插槽脚本 `addons/spine/插槽.gd` 辅助控制骨骼附件。

## 5. 状态机系统

- `scripts/systems/fsm/StateMachine.cs` 及 `scripts/actors/heroes/states/*`、`scripts/actors/enemies/states/*`  
  - `StateMachine` 负责切换、驱动角色状态；`GameActor` 在 `_Ready()` 中自动查找并初始化它。  
  - 每个状态作为独立节点存在，处理输入/物理/动画逻辑，示例：`PlayerIdleState`, `PlayerAttackState`, `PlayerHitState` 等。

## 6. 其他关键系统

- 音频由 [AudioManager 常驻场景](scenes/managers/AudioManager.tscn)统一管理，详见[阶段 A 接入方法](KURO_IMPLEMENTATION_ROADMAP.md#阶段-a-接入方法)。
  - 在 Inspector 中配置 [AudioCue](scripts/audio/AudioCue.cs)，加入[正式声音库](resources/audio/GameAudio.tres)。可调整总线、音量、音高、听距、并发与优先级。
  - 用 `AudioManager.Instance?.PlayAt(cue, source)` 播放房间音，保存返回句柄以便中断。全局提示走 `PlayGlobal`，音乐走 `PlayBgm` 和 `StopBgm`。
  - [GameSettingsManager](scripts/managers/GameSettingsManager.cs) 负责保存和恢复 Master、Music、SFX 三条[总线](default_bus_layout.tres)的音量。

- UI：`scripts/ui/*` 与 `scenes/ui/*` 管理 HUD、菜单、窗口。  
  - `UIManager`、`BattleHUD` 等类负责显示角色状态、战斗指令。

- 管理器与控制器：`scripts/controllers/*`、`scripts/managers/*`  
  - 如 `EnemySpawnController` 负责敌人生成；`CameraFollow`、`UIManager` 管理场景级别逻辑。

- 地图互动体系：`scripts/core/interactions/*`、`scripts/actors/npc/*.cs`  
  - `IInteractable` 定义统一交互接口；`InteractableArea` 可挂在场景中检测玩家进入、可选按键触发并支持高亮。  
  - `BaseInteractable` 封装交互开关、次数限制与对话触发，可在 Inspector 绑定 `DialogueSequence` 与实现了 `IDialoguePlayer` 的节点。  
  - `scripts/core/interactions/dialogue/*` 提供对白资源结构（`DialogueLine` / `DialogueSequence`）与 `IDialoguePlayer` 接口，方便接入 UI。  
  - 示例 `NpcDialogueInteractable`（`scripts/actors/npc/NpcDialogueInteractable.cs`）展示如何构建可对话 NPC；`scenes/ExampleBattle.tscn` 已实例化 `FriendlyNPC` 供测试。

- 武器技能系统：`scripts/items/weapons/*`、`scripts/actors/heroes/PlayerWeaponSkillController.cs`  
  - `WeaponSkillDefinition` 描述主动/被动技能的动画、伤害倍率、附带效果（复用 `ItemEffectEntry`），通过 `ItemDefinition.WeaponSkillResources` 在 Inspector 中配置引用，再由 `GetWeaponSkillDefinitions()` 进行强类型访问；`ActivationAction` 可与 Project Settings 的输入（如 `weapon_skill_block`、`weapon_skill_stun`）绑定，实现手动触发。  
  - `PlayerInventoryComponent` 在装备/卸下武器时触发 `WeaponEquipped`/`WeaponUnequipped`；`PlayerWeaponSkillController` 监听该事件，加载技能、施加被动效果并为攻击系统提供动画/伤害覆盖、冷却管理与输入触发接口（`TriggerDefaultSkill()` / `TryTriggerActionSkill()`）。  
  - `PlayerBasicMeleeAttack` 调用控制器以使用武器技能的动画与数值，并在攻击过程中触发默认技能。示例技能包括 `resources/items/skills/ExampleSlashSkill.tres`（示例攻击）、`resources/items/skills/WeaponBlockSkill.tres`（配合 `DirectionalBlockEffect.cs` 实现格挡）与 `resources/items/skills/WeaponStunSkill.tres`（配合 `StunEnemiesEffect.cs`，释放前方眩晕冲击），可按需挂载到各武器。

- 工具与日志：`scripts/utils/GameLogger.cs` 等提供调试输出、通用辅助函数。

## 7. 测试场景与运行入口

`scenes/tests/` 当前保留12个场景（清理后11个，新增独立气泡预览1个）。未被正式场景引用不等于无用：手动预览使用F6，自动Probe由隔离运行脚本启动，辅助场景由Probe实例化。

| 场景 | 用途 | 入口 |
|---|---|---|
| `KeyHintPreview.tscn` | 交互按键样式、镂空及背景对比预览 | F6 |
| `InteractionBubblePreview.tscn` | 独立气泡背景、尾巴、说明和真实按钮预览；不启动挑战或Dialogic | F6，点击开始计数，交互键重新打开 |
| `DestroySmokePreview.tscn` | 破坏特效各尺寸等级预览 | F6，可用 `--sparks-only` 单看小粒子 |
| `Stage_challenge_test.tscn` | 真实网格中的挑战房手动游玩 | F6，继承Stage_test并只覆盖内容池与隐藏房数量 |
| `PlayerFallTest.tscn` | 玩家坠落与救援流程手动验证 | F6 |
| `KeyHintProbe.tscn` | 按键组件及相机缩放回归 | `scripts/tests/RunKeyHintChecks.ps1`；加 `-Editor` 检查编辑器 |
| `ChallengeRoomProbe.tscn` | 挑战、宝箱、共享奖励、商店事务及网格规划回归 | `scripts/tests/RunChallengeChecks.ps1`；`-RealPlayerChestOnly -Rendered`使用正式玩家与战斗UI检查宝箱及模态阻断；其余参数选择对应专项 |
| `HiddenPortalProbe.tscn` | 隐藏房传送罐、清障与过场回归 | `scripts/tests/RunHiddenPortalChecks.ps1` |
| `ThrowKnockbackProbe.tscn` | 近距离投掷击退方向回归 | `scripts/tests/RunThrowKnockbackChecks.ps1` |
| `ThrowWallProbe.tscn` | 投掷物与楼层空气墙碰撞回归 | `scripts/tests/RunThrowWallChecks.ps1` |
| `DestroySmokeProbe.tscn` | 破坏特效数量、尺寸档与碎片轨迹自动断言 | Godot命令行运行该场景，输出 `COMPLETE` / `FAIL` |
| `ChallengeProbeEnemy.tscn` | 隔离敌人AI的挑战测试辅助场景 | 由ChallengeRoomProbe加载，不单独游玩 |

自动回归优先使用现有 `Run*Checks.ps1` 隔离存档；`RewardSystemProbe`、`RewardChestVisualProbe`、`ChallengeChestInteractionProbe` 由挑战入口调用，不需要额外包装场景。奖励编辑器资源另用 `RunRewardEditorChecks.ps1`。

目录外的 `scenes/Stage_test.tscn`、`scenes/levels/Test_begin.tscn` 和 `shaders/shader_test.tscn` 仍用于楼层生成、综合玩法与Shader预览，保留作者的实际摆放。`StageTestMinimap` 也被正式楼层使用，不按名称清理。插件自带的测试不属于项目临时场景。

2026-12-09移除旧完整网格探针 `ChallengeGridProbe`、一次性 `TempGeishaDodgeLauncher` / `TempGeishaDodgeProbe` 和无场景或代码引用的 `LoadingTestManager`，同时删除对应脚本UID。旧完整场景关闭问题仍见 `CHALLENGE_ROOM_SYSTEM.md`，不作为当前专项已通过的覆盖范围。

---

### 使用建议

1. **定位代码**：根据功能模块到对应目录查找（如效果系统集中在 `scripts/core/effects`）。使用 `ItemDefinition`/`CharacterStatProfile` 时，可直接在 Godot Inspector 中拖拽资源。
2. **扩展属性/效果**：新增属性时扩展 `StatModifier`/`ApplyStatModifier`；新增效果时继承 `ActorEffect` 并在物品或角色配置中引用对应 scene。
3. **拾取流程**：地面物品挂 `WorldItemEntity`；玩家通过 `PlayerItemInteractionComponent` 操作背包指针拾取/放下；拾取成功会把栈写入当前选中槽位并触发 `PlayerInventoryComponent` 事件，放下/投掷则从该槽位取出后生成实体。
4. **状态机与动画**：新状态继承已有状态基类，并在相应 `StateMachine` 节点下注册；动画通过 Spine 或 Godot AnimationPlayer 统一驱动，与 `GameActor.FlipFacing()` 保持兼容。

如需更新本概览，请同步维护系统路径与简介，确保团队成员快速了解代码架构。*** End Patch
