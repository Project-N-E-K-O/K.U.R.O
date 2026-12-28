# MainCharacter 使用指南

## 概述

`MainCharacter` 是一个与 `StateMachine` 协同工作、集成 `WeaponSkillController` 功能的角色控制器，使用 Spine 动画而不是 AnimationPlayer。

## 功能特性

✅ **已集成功能**：
- ✅ 与 StateMachine 协同工作
- ✅ 集成 WeaponSkillController（伤害倍率、技能效果）
- ✅ 集成 InventoryComponent（攻击力加成）
- ✅ 使用 Spine 动画（通过 SpineController.gd）
- ✅ 可以被敌人检测和攻击
- ✅ 可以攻击敌人并造成伤害

## 场景设置

### 1. 基本节点结构

```
MainCharacter (CharacterBody2D)
├── Shadow (Sprite2D)
├── VisualGroup (SpineVisualGroup)
│   └── SpineSprite (SpineController.gd)
│       ├── SpineBoneNode
│       ├── SpineHoldingBoneNode
│       └── SpineShadowFolllowerBoneNode
├── FlightPivot2D
├── AfterimageController
├── CollisionShape2D
├── AttackArea (Area2D)
├── StateMachine (Node)
│   ├── Idle (PlayerIdleState)
│   ├── Walk (PlayerWalkState)
│   ├── Run (PlayerRunState)
│   ├── Attack (PlayerAttackState)
│   │   ├── BasicMeleeAttack (PlayerBasicMeleeAttack)
│   │   ├── BrawlRiotGlove / BrawlRiotBracer / BrawlMechGlove / BrawlDiscoBall
│   │   ├── SlashExpandBaton / SlashBaguette / SlashBunnySword / SlashBarrierGate / SlashViolinBow
│   │   └── StabUmbrella / StabDrill / StabCorkscrew / StabLaserPointer
│   ├── Hit (PlayerHitState)
│   ├── Frozen (PlayerFrozenState)
│   ├── Dying (PlayerDyingState)
│   ├── Dead
│   ├── PickUp (PlayerPickUpState)
│   ├── Throw (PlayerThrowState)
│   ├── IdleHolding / RunHolding
│   └── Dash (PlayerDashState)
├── Inventory (PlayerInventoryComponent)
├── WeaponSkillController (PlayerWeaponSkillController)
├── ItemInteraction (PlayerItemInteractionComponent)
├── ItemAttachment (PlayerItemAttachment)
└── ItemHoldingAttachment (PlayerItemAttachment) - 投掷/持物显示附件
```

### 2. 状态机配置

**选项 A：使用 MainCharacter 专用状态（推荐）**

在 StateMachine 下使用以下状态脚本：
- `Idle` → `MainCharacterIdleState.cs`
- `Walk` → `MainCharacterWalkState.cs`
- `Run` → `MainCharacterRunState.cs`
- `Attack` → `MainCharacterAttackState.cs`
  - `BasicMeleeAttack` → `MainCharacterBasicMeleeAttack.cs`

**选项 B：使用通用 PlayerState（自动适配）**

使用原有的 `PlayerState` 系列状态，它们会自动检测 `MainCharacter` 并使用 Spine 动画：
- `Idle` → `PlayerIdleState.cs`
- `Walk` → `PlayerWalkState.cs`
- `Run` → `PlayerRunState.cs`
- `Attack` → `PlayerAttackState.cs`
  - `BasicMeleeAttack` → `PlayerBasicMeleeAttack.cs` 或 `MainCharacterBasicMeleeAttack.cs`

### 3. Spine 动画与描边

在玩家根节点的 `GameActor.VisualGroup` 属性中指定本实例的 `SpineVisualGroup`。把组内的主骨架拖到该组的 `SpineSprite` 属性，挂载 `scripts/controllers/SpineController.gd` 并配置骨架资源。玩家使用单骨架合成，`OutlineSource` 留空。描边开关、宽度、颜色、透明度和缩放模式由视觉组控制。

播放、跳帧、变速与翻转共用 `GameActor.ResolveSpineSprite()` 返回的主骨架。`IdleAnimationName`、`WalkAnimationName`、`RunAnimationName`、`AttackAnimationName` 默认分别为 `idle`、`walk`、`run`、`attack`。

| 用途 | 场景引用 |
|---|---|
| 背部装备、左手挂点与攻击位移 | `VisualGroup/SpineSprite/SpineBoneNode` |
| 持物与投掷 | `VisualGroup/SpineSprite/SpineHoldingBoneNode` |
| 地面阴影 | `Shadow.TargetBone` 指向 `VisualGroup/SpineSprite/SpineShadowFolllowerBoneNode` |
| 冲刺残影 | `AfterimageController.sprite_path` 直接指向主骨架 |
| 飞行支援 | `FlightVisuals` 只绑定视觉组，`FlightPivot` 和 `FlightShadow` 分别绑定组外的旋转支点和阴影 |

表中路径以玩家根节点为起点。配置 `NodePath` 时从持有该属性的节点选择目标。两个装备组件的 `AttachmentParentPath` 均指向主骨架，`SpineSlotNodePath` 分别指向背部和持物挂点。

主骨架的 `back_attachment` 绑定直属背部挂点。两个挂点都保持相对 Z 为 0，`SpineController` 在就绪时把背部挂点移到网格前绘制，手持物保持在人物前方。负 Z 会让背部装备脱离视觉组合成。无敌闪烁调节整个视觉组的 `SelfModulate.A`，受击闪白仍由主骨架负责。

玩家描边宽度为 20，随缩放变化，透明度为 0.85。更换骨架后，可用项目的 Spine Godot 在图形模式下以 `--fixed-fps 60 --script res://scripts/tests/PlayerOutlineProbe.gd` 验证装备、攻击、投掷和家具托举偏移。

#### 调整单件家具的托举位置

打开 `resources/items/Furniture_*.tres`，在 Inspector 的 **Presentation → Player Hold Offset**（`PlayerHoldOffset`）调整。默认 `(0, 0)` 保留原位置。以未翻转时的局部像素为单位，X 向右为正，Y 向下为正。家具挡脸时可以先试 `(0, -50)`，再看站立和跑动时双手与家具底部的接触位置。

- 直接显示 `Icon` 时，偏移从图标中心计算。E 层家具沿用手部挂点的 0.33 缩放，按贴图可见底边设置托举偏移。例如 `Furniture_E_ToiletA` 的偏移为 `(0, -230)`。
- 配有 `HoldScenePath` 时，偏移叠加在原有构图上，整组画面随根节点旋转、翻转和缩放。

偏移仅用于玩家托举家具和投掷出手前的显示。无需改动通用挂点 `BoneIconOffset`、投掷起点 `ThrowStartOffset`、同伴偏移 `CompanionHoldOffset`、地面场景或 HUD 图标。

### 4. 攻击配置

**使用 MainCharacterBasicMeleeAttack（推荐）**：
- 自动集成 WeaponSkillController
- 自动应用伤害倍率
- 自动使用武器技能动画

**或使用 PlayerBasicMeleeAttack**：
- 需要手动配置 WeaponSkillController
- 会使用 AnimationPlayer（如果存在）

## 工作原理

### 状态机流程

1. **输入处理**：StateMachine 的 `_UnhandledInput()` 处理输入
2. **状态切换**：根据输入和条件切换到相应状态
3. **动画播放**：
   - `PlayerState.PlayAnimation()` 自动检测是否是 `MainCharacter`
   - 如果是，调用 `MainCharacter.PlaySpineAnimation()`
   - 否则，使用 `AnimationPlayer`

### 攻击流程

1. **输入检测**：状态机检测到攻击输入
2. **状态切换**：切换到 `Attack` 状态
3. **攻击模板**：`MainCharacterAttackState` 启动 `MainCharacterBasicMeleeAttack`
4. **动画播放**：`MainCharacterBasicMeleeAttack.OnAttackStarted()` 播放 Spine 攻击动画
5. **伤害计算**：
   - 基础伤害 = `AttackDamage`
   - + InventoryComponent 攻击力加成
   - × WeaponSkillController 伤害倍率
6. **攻击检测**：`MainCharacter.PerformAttackCheck()` 检测并造成伤害

## 与 SamplePlayer 的区别

| 特性 | SamplePlayer | MainCharacter |
|------|-------------|---------------|
| 动画系统 | AnimationPlayer | Spine (SpineController.gd) |
| 状态机 | 必需 | 必需 |
| WeaponSkillController | 可选 | 已集成 |
| 移动控制 | 状态机 | 状态机 |
| 攻击控制 | 状态机 | 状态机 |

## 注意事项

1. **SpineController.gd**：必须挂载在 SpineSprite 节点上
2. **动画名称**：确保 Spine 资源中的动画名称与 `MainCharacter` 的属性匹配
3. **状态脚本**：推荐使用 `MainCharacter*State` 系列状态，或确保使用 `MainCharacterBasicMeleeAttack`
4. **组件依赖**：
   - `WeaponSkillController` 需要 `InventoryComponent`
   - `ItemAttachment` / `ItemHoldingAttachment` 需要 `InventoryComponent`
   - `ItemInteraction` 需要 `InventoryComponent`
   - 背包容器结构（快捷栏/家具槽/特殊装备槽）与拾取/放下/投掷流程见 `SYSTEM_OVERVIEW.md` §2

## 故障排除

### 问题：动画不播放
- 检查 SpineSprite 是否挂载了 `SpineController.gd`
- 检查动画名称是否正确
- 检查玩家的 `VisualGroup` 和组内的 `SpineSprite` 引用是否都属于当前实例

### 问题：攻击没有伤害
- 检查 `AttackArea` 是否设置
- 检查 `WeaponSkillController` 是否正确初始化
- 查看控制台日志确认伤害计算

### 问题：状态机不工作
- 检查 StateMachine 节点是否存在
- 检查 InitialState 是否设置
- 检查状态脚本是否正确附加
