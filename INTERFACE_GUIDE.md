# 接口文档

## 概述

项目使用接口解耦跨模块的行为调用，避免硬编码类型检查。

| 接口 | 命名空间 | 文件 | 用途 |
|---|---|---|---|
| `IFacingDirectional` | `Kuros.Fx` | [scripts/fx/IFacingDirectional.cs](../scripts/fx/IFacingDirectional.cs) | 传递朝向信息 |
| `IDamageable` | `Kuros.Core` | [scripts/core/IDamageable.cs](../scripts/core/IDamageable.cs) | 接收伤害 |
| `IAttackerProvider` | `Kuros.Fx` | [scripts/fx/IAttackerProvider.cs](../scripts/fx/IAttackerProvider.cs) | 传递攻击者 |

---

## 一、IFacingDirectional

### 定义

```csharp
namespace Kuros.Fx
{
	public interface IFacingDirectional
	{
		bool FacingRight { get; set; }
	}
}
```

### 用途

当敌人攻击生成特效（激光、飞弹等）时，特效需要知道朝左还是朝右。通过接口传递朝向，新增特效类型时攻击模板无需修改。

### 调用方：EnemyAttackTemplate.SpawnEffectAtEnemy()

```csharp
// scripts/actors/enemies/attacks/EnemyAttackTemplate.cs 第546-548行
if (node2D is Kuros.Fx.IFacingDirectional facing)
{
	facing.FacingRight = Enemy.FacingRight;
}
```

### 实现方

| 类 | 文件 |
|---|---|
| `EnemyBullet` | [scripts/fx/EnemyBullet.cs](../scripts/fx/EnemyBullet.cs) |
| `EnemyPaperBullet` | [scripts/fx/EnemyPaperBullet.cs](../scripts/fx/EnemyPaperBullet.cs) |
| `LaserBeam` | [scripts/fx/LaserBeam.cs](../scripts/fx/LaserBeam.cs) |

### 新增实现步骤

1. 类声明加 `, IFacingDirectional`
2. 将 `FacingRight` 从字段改为属性（`{ get; set; }`）

```csharp
public partial class MyNewFx : Node2D, IFacingDirectional
{
	[Export] public bool FacingRight { get; set; } = true;
}
```

> **注意**：C# 字段不能实现接口属性。必须用 `{ get; set; }` 自动属性，否则编译报错 CS0535。

---

## 二、IDamageable

### 定义

```csharp
namespace Kuros.Core
{
	public interface IDamageable
	{
		void TakeDamage(float damage);
	}
}
```

### 用途

玩家攻击命中非 GameActor 目标（家具、可破坏物等）时，通过接口调用伤害，避免玩家代码直接依赖具体类。

### 调用方：SamplePlayer.TryDamageDestructibleItem()

```csharp
// scripts/actors/heroes/SamplePlayer.cs 第1608-1620行
private static void TryDamageDestructibleItem(Area2D hitArea, float damageAmount)
{
	Node? current = hitArea;
	while (current != null)
	{
		if (current is IDamageable damageable)
		{
			damageable.TakeDamage(damageAmount);
			return;
		}
		current = current.GetParentOrNull<Node>();
	}
}
```

### 调用链路

```
玩家攻击
  → SamplePlayer.PerformAttackCheck()
	→ ApplyDamageWithArea()
	  → DealDamageFromHitAreas()          // 先查 GameActor
		→ TryResolveActorFromHitArea()    // 失败（非敌人）
		  → TryDamageDestructibleItem()   // 沿父链查 IDamageable
			→ damageable.TakeDamage(damage)
```

### 实现方

| 类 | 文件 |
|---|---|
| `DestructibleWorldItem` | [scripts/items/world/DestructibleWorldItem.cs](../scripts/items/world/DestructibleWorldItem.cs) |

### 新增实现步骤

1. 类声明加 `, IDamageable`
2. 实现 `TakeDamage(float damage)` 方法

```csharp
public partial class MyBreakableObject : Node, IDamageable
{
	[Export] public float MaxHP = 100f;

	public void TakeDamage(float damage)
	{
		// 扣血、死亡逻辑
	}
}
```

3. 确保该节点是碰撞目标 Area2D 的祖先节点（`TryDamageDestructibleItem` 从碰撞点沿父链查找）

---

## 三、IAttackerProvider

### 定义

```csharp
namespace Kuros.Fx
{
	public interface IAttackerProvider
	{
		GameActor? Attacker { get; set; }
	}
}
```

### 用途

攻击特效/投射物造成伤害时需要知道攻击者（`AllowSelfDamage` 自伤保护、阵营过滤、击退来源）。通过接口显式传递，避免从父节点猜测——父节点下第一个敌人不一定是发射者，解析错误会导致自伤保护失效（打自己）。

### 调用方

**EnemyAttackTemplate.SpawnEffectAtEnemy()**（敌人攻击特效）：

```csharp
// scripts/actors/enemies/attacks/EnemyAttackTemplate.cs
if (node2D is Kuros.Fx.IAttackerProvider attackerProvider)
{
	attackerProvider.Attacker = Enemy;
}
```

**RigidBodyWorldItemEntity 投掷系统**（投掷武器特效，如回旋镖）：

```csharp
// scripts/items/world/RigidBodyWorldItemEntity.cs（SpawnThrowDestroyEffects / Destroy）
if (node2D is Kuros.Fx.IAttackerProvider attackerProvider)
{
	attackerProvider.Attacker = LastDroppedBy;
}
```

### 实现方

| 类 | 文件 |
|---|---|
| `LaserBeamA` | [scripts/fx/LaserBeamA.cs](../scripts/fx/LaserBeamA.cs) |
| `LaserBeamUltimate` | [scripts/fx/LaserBeamUltimate.cs](../scripts/fx/LaserBeamUltimate.cs) |
| `EnemyPaperBullet` | [scripts/fx/EnemyPaperBullet.cs](../scripts/fx/EnemyPaperBullet.cs) |
| `RotatingCube` | [scripts/fx/RotatingCube.cs](../scripts/fx/RotatingCube.cs) |
| `EnemyWaiterAThrowProjectile` | [scripts/actors/enemies/attacks/EnemyWaiterAThrowProjectile.cs](../scripts/actors/enemies/attacks/EnemyWaiterAThrowProjectile.cs) |
| `BoomerangAttackEffect` | [scripts/effects/BoomerangAttackEffect.cs](../scripts/effects/BoomerangAttackEffect.cs) |
| `ECoreAttackEffect` | [scripts/effects/ECoreAttackEffect.cs](../scripts/effects/ECoreAttackEffect.cs) |

### 新增实现步骤

1. 类声明加 `, IAttackerProvider`
2. 提供 `GameActor? Attacker { get; set; }` 属性（可以是显式属性，或委托给已有 `_attacker` 字段的访问器）

```csharp
public partial class MyNewFx : Node2D, IAttackerProvider
{
	public GameActor? Attacker
	{
		get => _attacker;
		set => _attacker = value;
	}
}
```

> **注意**：C# 字段不能实现接口属性。必须用 `{ get; set; }` 属性，否则编译报错 CS0535（同 IFacingDirectional）。

### 与 ResolveAttacker 的关系

`ResolveAttacker()`（父节点猜测）保留为**兜底**：生成方已显式设置 `Attacker` 时优先使用显式值，未设置时退回父节点解析。

---

## 四、设计原则

```
调用方                          接口                           实现方
──────                         ──────                         ──────
EnemyAttackTemplate  ──→  IFacingDirectional  ←──  EnemyBullet
												   EnemyPaperBullet
												   LaserBeam

SamplePlayer         ──→  IDamageable          ←──  DestructibleWorldItem
												   (未来：BreakableWall, ExplosiveBarrel...)

EnemyAttackTemplate  ──→  IAttackerProvider    ←──  LaserBeamA
RigidBodyWorldItem   ──→                       ←──  LaserBeamUltimate
(投掷系统)                                       ←──  EnemyPaperBullet
													   RotatingCube
													   EnemyWaiterAThrowProjectile
													   BoomerangAttackEffect
													   ECoreAttackEffect
```

- **调用方只依赖接口**，不 import 实现类的命名空间
- **新增实现类无需修改调用方**
- **接口放核心层**（`Kuros.Core` / `Kuros.Fx`），实现放各自模块

---

## 五、通用涂鸦按键显示（2026-12-08）

实施顺序：先盘点世界/UI 按键，再实现通用镂空徽章和旧控件适配，逐项接入，最后检查 GPU 透明度、改键、暂停、重挂载与真实场景。此组件只显示输入提示，不决定能否交互，也不消费按键、执行购买、传送、挣脱或跳过。

### 显示组件及职责

| 文件 | 职责 |
|---|---|
| `scripts/ui/InteractionKeyHint.cs` / `scenes/ui/components/InteractionKeyHint.tscn` | 正式可复用的 Tool Control 场景；保存每个实例的独立样式、解析按键标记、排列徽章和正文、监听改键事件，并提供编辑器预览 |
| `scripts/ui/KeyHintPresenter.cs` | 旧 Label/Button 的适配层；优先复用原控件下的 KeyHintDisplay 场景实例，无实例时从模板创建；保留 Text、节点路径、显隐、布局锚点、按钮点击和输入所有权 |
| `scripts/ui/KeyHintBadge.cs` | 单个徽章与独立材质；短键圆形、长键胶囊形，统一白色底板 |
| `scripts/ui/KeyHintGlyph.cs` | 字体和鼠标图形的黑色遮罩；不创建每个按键的独立美术贴图 |
| `shaders/ui/key_badge_shape.gdshader` | 静态手绘轮廓与边缘抗锯齿；不使用 TIME 让文字持续晃动 |
| `shaders/ui/key_badge_cutout.gdshader` | CanvasGroup 合成后按字形遮罩镂空或填充半透明黑色；Alpha 为 0 时透出真实背景 |
| `shaders/ui/key_badge_shape.gdshaderinc` | 底板和黑色字形填充共用的轮廓函数，保证填充不越过底板边缘 |

徽章的 Shader 资源共用，每个实例的 ShaderMaterial 独立，尺寸/颜色参数不会串到其他提示。普通提示只在内容或样式变化时重建；不可见的适配器暂停逐帧检查。重挂载（例如 BuildCard 移入 SubViewport）时重新订阅显示和改键事件。所有新显示节点均忽略鼠标，原 Button、交互范围、焦点与长按累计仍由原控制器管理。

### 接入方式

```csharp
// 兼容已有的“[E] 购买”等文字，保留正文及状态信息。
KeyHintPresenter.Attach(hintLabel, actionName: "interact");

// 仅一个按键，直接读取动作当前键位；适合传送罐或跳过提示。
KeyHintPresenter.Attach(keyLabel, keyOnly: true, actionName: "interact");

// 固定数字键、TAB 或设置中尚未确认的候选键：使用控件原有 Text。
KeyHintPresenter.Attach(keyLabel, keyOnly: true);

// 动态生成的 NPC 提示、设置键位行：可传入自定义或继承的按键场景模板。
KeyHintPresenter.Attach(keyLabel, keyOnly: true, hintScene: KeyHintScene);
```

正文支持 `[E]`、`[Space]`、`[Esc]` 等合法键名，以及 `[action:move_left]` 这样的动作标记。普通的 `[伤害提升]` 等说明不会转换成按键。`[{KEY}]` 使用接入时的 ActionName。多键正文可同时包含多个徽章。鼠标左/右/中键用程序绘制的鼠标图形；其他较长键名使用胶囊底板。未绑定显示问号或原有未绑定文本。

既有控件的正文、字号、对齐、正文颜色和换行方式由适配器读取，写入组件内部的来源状态，不覆盖其导出配置。容器中的提示会增加布局最小空间；世界坐标提示保留父控件的原始矩形，由子组件围绕原中心扩张，避免运行时与编辑器位置不同。原 Label 的不可见文字使用原生自动换行及单行上限解除布局影响，不使用会一并裁剪子组件的 ClipText。设置候选键不读取已保存的 ActionName，以免把尚未确认的候选覆盖掉；冲突标红使用临时状态颜色，清除冲突后恢复该实例配置的底板颜色。

正式场景均通过实例化 `InteractionKeyHint.tscn` 显示，预览场景也实例化同一资源。独立使用时可配置 PromptText、KeyOnly、ActionName、FontSize；绑定 Label/Button 时正文和实际动作仍由来源控制器负责。外观配置包含 KeySize、PlateColor、GlyphColor、Roughness、GlyphStrokeRatio 和 GlyphFillAlpha，位置/锚点/缩放由组件自己的 Control 或世界锚点配置，适配器不再逐帧重置已摆放组件的变换。

### 每个场景单独调整

1. 在定义提示的源场景（如 `reward_chest.tscn`）中直接选中原提示控件下的 `KeyHintDisplay`。新增接入点将 `scenes/ui/components/InteractionKeyHint.tscn` 拖到提示 Label/Button 下，实例命名为 `KeyHintDisplay`；无需更换原控制器引用或展开按键组件内部节点。
2. 在组件根节点 `Appearance` 中调整 `KeySize`、`GlyphStrokeRatio`、`GlyphFillAlpha`、`Roughness`、`PlateColor`，保存当前父场景即可保留该实例的覆盖值。未覆盖的实例继续继承基础场景默认值。
3. `KeySize` 是底板高度，长键名自动扩展宽度；`0` 保持原有自动规则 `ceil(max(20, 正文字号 × 1.65))`，正数单独指定高度（最小 20）。修改正文 Label 的字号不会覆盖正数 KeySize。组件自动上报内容最小尺寸，直接放入 VBox 等容器时也会为较大的按键留出空间。
4. 原 HintLabel/KeyLabel 的位置、矩形和显隐入口保留；组件自身的 Control 偏移也可独立调整。较小的世界 Label 可以承载更大的按键，适配器不扩大它或裁掉子按键；容器内的 Label/Button 继续为内容留出布局空间。世界提示仍受相机缩放影响，CanvasLayer 内的 UI 提示按对应 UI 布局显示。
5. 编辑器内由 Tool 组件即时预览，动作标记使用 `Editor Preview / PreviewKey`；运行时读取实际绑定键。若父提示原本隐藏，先在编辑器中临时显示它或单独打开组件查看。预览不改父控件的 Text、主题颜色、SelfModulate 或保存的显隐，也不订阅运行时设置事件。
6. `NPCInteraction`、`DialogicInteraction`、`SettingsMenu` 的动态键位行使用根节点 `KeyHintScene` 模板。可创建基础按键场景的继承场景、调整根节点外观，再将其指定到该字段。静态的设置页说明仍使用自己的 KeyHintDisplay 实例。

调整源场景会影响所有未覆盖该参数的宿主实例，例如修改 reward_chest.tscn 中的按键将影响默认宝箱。若只调整某个房间中的一个宝箱/传送门，在房间中为该宿主实例开启“编辑子节点”，覆盖其 KeyHintDisplay 根参数并保存房间，不修改宿主源场景。修改通用 InteractionKeyHint.tscn 则属于全局默认样式变更。

显隐动画在KeyHintDisplay的Pop Animation组配置：ShowStartScale/ShowPeakScale、ShowRiseSeconds/ShowSettleSeconds控制弹出；HidePeakScale/HideEndScale、HideRiseSeconds/HideFallSeconds控制收起。业务仍立即隐藏原HintLabel/Button并撤销该世界提示的输入资格，动画本身不授予或延长购买、传送或开箱资格；后续气泡的确认资格由独立会话管理。KeyHintPresenter兼容两种层级：场景内的HintLabel/KeyHintDisplay，以及运行时兼容创建的KeyHintPresenter/KeyHintDisplay。

原控件隐藏时，适配器将显示节点临时放进同一Viewport/CanvasLayer内的可见Node2D容器，保留画面变换后播放收起；完成时恢复原父节点、锚点、偏移、尺寸与层级。不能只在已经隐藏的HintLabel子树里缩放，也不能将所有按钮强制移回适配器并重设为父Label尺寸。收起途中重新靠近会取消旧收起、恢复原层级并弹出；场景卸载会清理临时容器和显示节点。关闭EnablePopAnimation时直接沿用原显隐。

Label/Button 下的组件在运行时可自动建立显示适配；已有业务控制器的 Attach 调用仍有效，并优先复用同一个实例。只有缺少场景实例的旧接入点才由适配器从默认/指定模板创建兼容显示。动态创建的渲染节点不设置场景 Owner，因此不会随场景保存；Shader 资源可共享，ShaderMaterial 与外观状态始终独立。

`GlyphFillAlpha` 控制字形填充的不透明度，范围 `0–255`，默认 `100`：`0` 为完全透明镂空，`100` 约为39.2%不透明，`255` 为实色。`GlyphColor`控制填充颜色，默认黑色，原有世界按键样式保持；反色确认按钮配置白色和255。字母和鼠标图标共用这些参数；填充沿用现有字形遮罩，限制在底板轮廓内。修改时直接更新实例Shader参数，不重建文字；编辑器即时预览及场景保存均生效。

缩放时的抗锯齿：轮廓起伏只由 Roughness 及底板距离场控制，合成 Shader 直接采样原屏幕坐标，不再附加固定屏幕像素扰动。固定像素扰动会在低 Camera2D Zoom 下破坏已有抗锯齿，使 Roughness=0 的圆形也出现锯齿。组件自身显式使用线性纹理采样，不为修复按键修改项目全局像素对齐、相机 Zoom 或房间坐标。

`GlyphStrokeRatio` 控制额外镂空描边相对字形字号的比例，范围 `0–0.3`，默认 `0.045`，越大镂空越粗；`0` 只取消额外描边，保留字体原始笔画。正式组件与预览共用 `KeyHintGlyph.MaxStrokeRatio`（运行时上限、滑块）及 `StrokeRatioRange`（检查器范围），后续调整上限时在该文件同步修改这两个常量，不在预览或组件中另写限制。键盘字形的描边像素数为 `round(字形字号 × GlyphStrokeRatio)`，因此很小的比例变化可能落在同一像素档位。鼠标轮廓和分隔线以默认值为分界，将完整 `0–0.3` 范围映射到默认线宽的 0.73–1.63 倍，超过 0.15 后继续变化，同时避免吞没未按下的按钮区域；按钮内部标记和留白随图标尺寸缩放。运行时修改粗细、规整度或底板颜色立即刷新现有材质/遮罩，无需调用 RefreshBinding；大小与内容变化会合并到一次延迟重排。未配置的实例保留默认值。

### 当前按键盘点及接入清单

| 来源/场景 | 接入位置 | 键位来源 |
|---|---|---|
| `HiddenRoomPortal.tscn` | `HiddenRoomPortal` 的 HintLabel | interact；仅按键，保留清障预警及升降状态 |
| `reward_chest.tscn`、`challenge_console.tscn`、`reward_pickup.tscn` | 共用 `WorldActionInteractable` 的 HintLabel | 各装置 ActionName；正文、锁定与错误提示保留 |
| `shop_room_display.tscn` | ShopRoomDisplay 的 Prompt | 当前购买 ActionName；商品名、说明、价格不作为按键处理 |
| `EnemySpawnConsole.tscn` | EnemySpawnConsole 的 HintLabel | interact |
| `homeTable.tscn` | HomeComputerController 的 HintLabel/KeyHintDisplay | interact；靠近电脑显示，使用电脑或其他过场期间隐藏 |
| `C_end_01` 等电梯宿主 | ElevatorController 指定的 HintLabelPath | interact；加载状态仍为正文 |
| `Z_Begin` 等出租车宿主、`taxiSign.tscn` | TaxiController 指定的 HintLabelPath | interact |
| NPCInteraction / DialogicInteraction 宿主 | 指定或运行时创建的提示 Label | interact；空提示仍允许原自动触发流程 |
| `BuildCard.tscn` / BuildSelectionWindow | KeyLabel | 固定数字键，与现有选牌输入一致；原先隐藏的标签不被强行显示 |
| `CutsceneSkipHUD.tscn` | KeyHint | CutsceneManager.SkipActionName；原长按环和鼠标按住区域保留 |
| `EscapeHUD.tscn` | Instruction、ButtonLeft、ButtonRight | move_left / move_right；改键后不再显示过期 A/D；计数和闪烁保留 |
| `SkillWindow.tscn` | DetailButton | 现有固定 TAB；点击与键盘打开行为保留 |
| `DialogueWindow.tscn` | InstructionLabel | 现有固定 Space / Esc |
| `ItemObtainedPopup.tscn` | InstructionLabel | 现有固定 Space / Esc |
| `SettingsMenu.tscn` | 每个运行时键位行和输入页提示 | 原有已保存/待确认键值；确认、取消、冲突检查仍归 SettingsMenu |

一并检查但不转换：BattleHUD 暂停按钮使用暂停图标，不是键位文字；QuickBarPanel/ItemSlot 当前没有可见数字快捷键；CoreHUD 显示数量/热量而非键位；TitleScreen 的“按任意键”没有指定按键；菜单普通按钮、关闭 X 图标、API 密钥标签、物品数量/名称和说明不属于按键徽章。Dialogic 插件内部的下一句指示器继续使用插件布局，不改动第三方插件源文件。

### 世界装置的描边与按键同步（2026-12-09）

`Loading_elevator.tscn`、`EnemySpawnConsole.tscn`、`taxiSign.tscn`、`homeTable.tscn` 共用 `PlayerInteractionRange`。它按Area2D和玩家组在运行时建立一个检测节点，缓存玩家实体的BodyEntered/BodyExited重叠，并补读已存在的重叠；所有消费者通过Attach复用同一个节点。只接受玩家组的PhysicsBody2D，不使用HitArea、GrabArea或AttackArea。最后一个玩家离开或移除时才退出范围，不逐帧扫描玩家子Area，也不改动玩家或交互区的碰撞层、形状和位置。

职责分配：`PlayerInteractionRange`只维护范围及RangeChanged；各业务控制器负责交互资格、状态和提示显隐；`ProximityOutlineHighlight`消费同一范围结果，并接受控制器的SetFeedbackEnabled；`KeyHintPresenter/InteractionKeyHint`只绘制提示。忙碌时可关闭交互反馈，同时保留必要的正文状态，例如电梯加载文字不代表允许再次交互。

| 源场景 | 范围与业务入口 | 反馈规则 |
|---|---|---|
| `scenes/loading/Loading_elevator.tscn` | InteractArea → ElevatorController；C_end_01等宿主复用 | 空闲且玩家在范围内时同时显示；选关、关门、加载和到站关闭描边与按键，加载正文保留 |
| `scenes/actors/etc/EnemySpawnConsole.tscn` | InteractArea → EnemySpawnConsole | 玩家实体进入/离开时同步切换描边和按键 |
| `scenes/environments/taxiSign.tscn` | 路牌InteractArea → A_end、Z_Begin中的TaxiController | Idle/Called显示；Calling/Triggered关闭描边，保留需要的加载正文；不以控制器自身Area另作判定 |
| `scenes/environments/homeTable.tscn` | InteractArea → HomeComputerController | 玩家实体进入且过场上下文可用时显示；电脑会话或其他过场期间隐藏；HintLabel/KeyHintDisplay可单独编辑大小、位置与外观 |

商店的商品描边和购买按键已经共用ShopRoomDisplay的FocusedProduct，继续保留独立InteractionAnchor及资格缓存；家具描边属于拾取聚焦反馈，仍沿用物品系统。NPC提示及WorldActionInteractable的装置提示不使用上述ProximityOutlineHighlight，不为接入此修复额外添加一套范围算法。

### 验证

手动预览：打开 `scenes/tests/KeyHintPreview.tscn`，按 F6 持续运行，F8 停止。提供普通/数字/长键名/鼠标/当前交互绑定/多键正文示例，可通过界面滑块调整 Key Size（底板高度，0 自动）、Roughness、Glyph Stroke（镂空粗细）、Glyph Fill Alpha（字形黑色填充 Alpha）、正文字号、测试键和背景，也可在远程场景树修改根节点导出参数。修改仅作用于预览实例，不写玩家键位或正式 UI 配置。正式场景选中 KeyHintDisplay 后保存参数。

`KeyHintProbe.tscn` 是自动验证入口，要求隔离设置目录并在完成后退出；手动观察使用 KeyHintPreview，不直接 F6 运行 Probe。

`scripts/tests/RunKeyHintChecks.ps1 -Editor` 在 `.godot/key-hint-check/editor-project` 构建最小编辑器工程，复用正式组件源码、素材与编译程序集，验证真实 Tool 预览、源控件属性不被改写、即时外观更新，以及子场景实例覆盖值的编辑器保存/重载。该 Godot 版本的 `--editor + 自定义 SceneTree` 在不创建组件的空基线也报告退出清理残留；完整诊断保留在 `editor-stderr.log`，检查器只排除明确的退出 RID/资源清理信息，其他错误仍导致检查失败。

世界提示回归复用控制台的 56×88 父 Label、140 高按键及项目字体，分别在编辑器与运行时确认中心坐标一致。渲染检查在开启像素对齐的 Camera2D Zoom=1/0.43/0.2 下确认位置、完整外形及平滑圆形等值轮廓，截图为 `.godot/key-hint-check/world-zoom-*.png`；长键名也应保持同一中心。

过场 Skip 的圆环、标题和按键均由 `CutsceneSkipHUD.tscn` 提供，住宅出租车离场没有单独的坐标配置。`InteractionKeyHint` 的 Rows 最小尺寸通知可能早于内部 HFlowContainer 排版完成；同步居中会读到0高度，60像素按键随后下移约30像素。最小尺寸变化、组件尺寸变化和 Rows 排版完成时统一调用合并后的延迟 `QueueReposition`，待布局更新后重新居中；保留场景现有锚点、尺寸和外观参数。

`RunKeyHintChecks.ps1 -Rendered` 增加真实 Skip HUD 的重复播放、隐藏期间改键和窗口尺寸变化检查。`-SkipHudHomeOnly -Rendered` 是完整住宅诊断：读取实际住宅生成结果，播放正式 `A_end_intro` 镜头与动画，只把最终换场步骤替换为同长度等待以便采样。修复前按键中心Y=1059.5、圆环中心Y=1030，修复后连续三个取样均为Y=1029.5（原场景锚点带0.5像素差）。该完整场景在修复前后均有进程退出时的原生引擎崩溃，因此8项布局断言完成不等同于完整场景测试通过；诊断日志及前后截图保存在 `.godot/key-hint-check/home-skip-*`，检查器不忽略退出失败。

同一KeyHintProbe还在上述四个真实源场景中验证物理范围：只有大型玩家子Area靠近时不激活，脚下实体进入后描边与徽章同时显示，子Area退出/禁用不误关、重复Attach复用状态，以及玩家移除、多个玩家重叠和电梯/出租车/电脑忙碌状态。复用现有ChallengeProbePlayer，不另建手动测试场景。

弹出/收起另设时序用例，覆盖场景实例和运行时兼容实例、隐藏父容器、缩放旋转下的脱离变换、140像素自定义布局恢复、动画中途重新靠近及卸载清理。布局/物理/GPU静态取样在测试实例中关闭弹出动画，避免把中间缩放当成最终尺寸；时序用例再显式开启。2026-12-09本次-Rendered已通过154项，含新增边界、收起衔接和GPU缩放用例；替代此前因审批服务限制未运行的记录。

`scripts/tests/RunKeyHintChecks.ps1 -Rendered` 使用隔离设置目录，验证控件契约、候选键、改键/暂停、鼠标、隐藏后重显、重挂载、真实场景及选牌 SubViewport。GPU 图像验证 `GlyphFillAlpha=0/100/255` 的真实透明/半透明黑色/纯黑效果，底板及圆形外部透明度不受影响；还验证键盘和鼠标在 `0.15→0.3` 之间仍继续增粗。鼠标额外检查字号 16/36/64、粗细 0/0.045/0.15/0.3 下的字形遮罩，防止增粗后左右键无法区分。预览与透明图输出到 `.godot/key-hint-check/preview.png`、`alpha.png`，填充图为 `glyph-fill-100.png`、`glyph-fill-255.png`，鼠标对照图为 `mouse-strokes.png`。传送罐行为继续使用 `RunHiddenPortalChecks.ps1` 回归；宝箱与挑战入口继续使用 `RunChallengeChecks.ps1 -ChestVisualsOnly`。

## 六、挑战/商品/奖励的说明气泡（2026-12-09，已接入）

唯一实施规范为[CHALLENGE_ROOM_SYSTEM.md第19节](CHALLENGE_ROOM_SYSTEM.md)。挑战箱、商品、RewardPickup均采用“靠近聚焦自动显示说明→一次新的确认动作”，分别执行开始、购买、领取，不要求先按一次交互键查看。离开范围关闭说明。

InteractionBubble纯显示场景与InteractionBubblePresenter会话适配已接入；UIManager按视口创建说明界面，世界来源拥有锚点、资格和业务状态，WorldInteractionFocus仲裁这些来源现成的焦点。复用Dialogic气泡Shader与表现，不调用全局Timeline或修改插件；KeyHintPresenter通过HideAndNotify提供收起完成通知，不计算挑战/交易条件。

气泡不提供关闭按钮，玩家离开来源的有效范围后自动收起。确认操作现由`InteractionKeyButton.tscn`承担：默认黑色涂鸦圆底、白色当前交互键，圆形按键本身即可点击，不旁置E或重复绘制“开始/购买/领取”。自动说明不同时显示世界按键；普通已解锁宝箱及其他原手动装置继续使用InteractionKeyHint。

挑战气泡首行直接使用挑战名称，下方只显示目标内容。失败后改为加粗大字“哎呀，出错了”和红色小字“无论出现什么问题，有可能是我们的错误，无法重试”，隐藏原目标、具体失败原因和动作行。通用显示快照用EmphasizeTitle/ShowAction表达样式与只读状态；切换来源时恢复该来源样式，气泡组件不判断挑战业务类型。

世界交互的暂停条件只读取实际模态状态：暂停菜单、选牌、对话和过场。常驻SkillWindow技能栏不阻断交互；SkillDetailWindow详情通过原PauseManager暂停，关闭后恢复。不要将HUD的IsOpen或可见状态等同于模态窗口；正式回归必须包含BattleSceneManager默认加载的UI。

修改气泡中的`Body/Rows/Actions/Confirm`实例即可独立调整：根节点KeySize、Roughness、GlyphStrokeRatio控制大小、规整度和笔画；Normal/Hover/Pressed/Hover Pressed/Disabled组分别设置PlateColor与GlyphColor。默认普通黑底白字、悬停深灰底白字、按下及悬停按下反转为浅底黑字、禁用半透明。气泡内Button保留鼠标点击和禁用行为，强制FocusMode=None，键盘/手柄由Presenter按来源ActionName处理，ui_accept不提交业务；默认空格冲刺不被气泡确认或吞掉。独立复用InteractionKeyButton的其他UI仍自行配置焦点。内部InteractionKeyHint负责实际绑定及长键名/鼠标字形；ActionName由气泡来源传入，不写死E，开始/购买/领取语义保留为辅助访问名称。

独立复用时将`scenes/ui/components/InteractionKeyButton.tscn`拖入目标UI并连接Pressed。它使用原Button状态决定调色，不需要多份贴图或另一套按键检测。显示组件位于Content/KeyHintDisplay，避免被旧Label/Button适配器覆盖。实际气泡的纸面与尾巴合成在Surface，正文和按键在外层Body，避免嵌套CanvasGroup吞掉字形。

2026-12-11：气泡空格误确认已按挑战规范第19.5节收敛到来源ActionName和鼠标点击；空格保持冲刺，全局ui_accept和其他UI按钮焦点未修改。气泡专项111项、GL按键组件专项168项通过，后者包含无键盘焦点时真实鼠标点击。前后复现记录与无窗口Shader诊断见挑战规范第19节。

尾巴按Dialogic的Curve2D与CanvasGroup方式适配：尾尖实时跟随，本体缓动追踪，根部根据目标方向沿内侧边缘滑动并在角落连续过渡，产生动态拉伸与回缩。TailWidth控制根部宽度；TailCurvature范围0～1、默认0.6，只控制弯曲系数；FollowSpeed默认5，越小拖拽拉伸越明显，越大跟随越紧，0为立即跟随。静止时两端同一竖线仍接近直线，可用ScreenOffset.X调整静止布局。关闭业务会话不停止视觉跟随，来源销毁则使用最后位置完成退出；切换新来源直接就位。对应72项专项及拉伸/追上截图见挑战规范第19.10节。

反色按钮接入验证：`RunKeyHintChecks.ps1 -Rendered`通过162项，包含实际鼠标点击、改键、四种状态、禁用点击拒绝及GPU黑白反色，原镂空/鼠标/缩放检查保持。实际气泡预览点击一次且圆角外像素保持气泡底色，展开/退出截图已检查，宝箱专项68项正常退出。

手动预览：F6运行`scenes/tests/InteractionBubblePreview.tscn`；按住鼠标右键移动尾尖，松开观察本体追上，可点击确认键验证按钮，按当前interact键重新打开。修改组件的MaximumWidth、FontSize、ScreenOffset、FollowSpeed、BubbleColor、TailWidth、TailCurvature、OpenSeconds/CloseSeconds调整显示；建议FollowSpeed从5调到2观察更明显的拖拽。源场景的BubbleScene可指定自定义组件继承场景，BubbleAnchor独立于检测区及掉落/价格锚点。

自动说明的开启方式由来源负责：ChallengeChestAccess.AutoOpenPreview启用，RewardChest仅在锁定且有预览时转发给共用Presenter，气泡视图不判断挑战类型。进入范围时已按住的动作必须先松开再重新按下，松开本身不提交。气泡确认实时复查原目标/玩家/范围与资格；会话版本阻止旧动画或按钮回调执行。每帧动作消费须覆盖现有轮询路径，不能只依赖SetInputAsHandled。具体接口、所有权、取消、动画、锚点与验收不在本文复制，按主规范维护。

## 七、挑战进度HUD（2026-12-10）

`scenes/ui/hud/ChallengeHUD.tscn`是BattleHUD的独立显示子场景。整体位置、宽度和行距修改Content；名称、波次、倒计时与失败提示修改Title/Wave/Time/Status；目标行统一修改ChallengeObjectiveRow.tscn。字体、字号、颜色和描边保留在场景Theme/Theme Overrides中，脚本刷新不会覆盖。F6运行`scenes/tests/ChallengeHUDPreview.tscn`可单独查看示例。

挑战运行文案统一维护于 [data/challenge_texts.csv](data/challenge_texts.csv)：名称、目标说明、HUD进度、状态和失败气泡共用该表，场景仅维护样式。UTF-8保存后重新运行游戏生效，无需资源回写；占位符、资源文案键与校验规则见 [CHALLENGE_ROOM_SYSTEM.md 第23节](CHALLENGE_ROOM_SYSTEM.md)。

BattleHUD.AttachActor/SetPlayer绑定同一玩家；组件从该视口的challenge_progress_sources组选择匹配实际区域和活动状态的控制器，读取ChallengeProgressSnapshot。RefreshInterval默认0.1秒，ShowElapsedForUntimed默认false，PreviewMode仅预览场景设true。房间不再创建CanvasLayer/Label；挑战计时、目标锁定、成败、宝箱和奖励仍由原业务节点负责。节点树、显隐规则和验证统一维护在CHALLENGE_ROOM_SYSTEM.md第22节。
