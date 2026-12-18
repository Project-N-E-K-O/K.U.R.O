# 卧室核心快递

在 `scenes/levels/A_begin.tscn` 中选中 `CoreParcel`。靠近未打开的快递盒时显示白色描边和交互键。开箱动画开始时关闭盒子描边，重新靠近或换批时保持关闭。玩家在演出期间可移动。核心落地后才能靠近查看说明气泡并交互装配。换核时，旧核心从玩家身上弹回刚腾出的格子，在两个随机落点中选择离原落点更远的一个。开箱和换核都不检测路径或落点上的障碍物。

玩家可以空手离开，不发跳过金币。当前 `DefaultBuildClass` 为 `Normal`，空手时仍有通用升级卡。住宅开启了 `HideExperienceUntilCore`，首次装配时经验条从左侧弹入，换核不重播。其他场景可以单独选择是否隐藏。

## 新增或替换核心

1. 在 `resources/builds/buildcore/` 新建 `BuildCoreDefinition`。填写唯一的 `CoreId`、名称、说明、`BuildClass` 与可抽取卡牌的 `AllowedEffectClasses`。
2. 将继承 `ActorEffect` 的场景赋给 `CoreEffectScene`。在效果自己的 `OnRemoved` 中撤销它添加的属性、监听和临时物体。预览中的核心关闭 `Equippable`，通过 `LockedReason` 自定义提示。
3. 将以 `Node2D` 为根的外观场景赋给 `OrbScene`。可参考 `scenes/builds/orbs/`，底层使用 `shaders/materials/` 中的动态材质，上层使用 `assets/builds/parcel/` 中的中心透明 PNG 外壳。当前外壳原图为 1024 × 1024，在 `Shell` 上缩放至 256 × 256。将同一张 PNG 赋给 `Icon` 供出击记录使用。缺少场景时依次使用 `Icon` 和箱子的 `FallbackIcon`。需要独立战斗仪表时通过 `BuildSelectionManager.CoreChanged` 绑定。
4. 加入 `scenes/managers/BuildSelectionManager.tscn` 的 `CorePool`。箱子的 `Choices` 留空时按池顺序展示所有已注册核心，也可拖入池中相同的资源指定子集和顺序。无需修改开箱或拾取代码。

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

运行 `./scripts/tests/RunP2Checks.ps1 -Parcel -Rendered`。测试使用独立存档目录，在 `.godot/p2-check/` 输出 `parcel-*.png`。不加 `-Rendered` 可进行无窗口逻辑测试。
