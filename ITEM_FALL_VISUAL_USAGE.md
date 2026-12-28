# 通用物品坠落替身

## 运行结构

Animation_item.tscn 保留原 UID 和路径，当前仅 7 个节点：

```text
AnimationItem (ItemFallVisual)
├─ ItemPosition
│  └─ Sprite2D
├─ effect
│  ├─ star1
│  └─ star2
└─ AnimationPlayer
   ├─ RESET
   └─ fall
```

物品原来的 fall_xxx 名称现在是外观配置键，不再是 AnimationPlayer 中的动画名。原场景已验证的 52 条曲线去除节点名和无关隐藏轨道后完全相同，统一为一条 12 轨的 fall，保留原下沉、缩放、旋转、层级与星光曲线。物品差异仅写入 Sprite2D，不会被父节点 ItemPosition 的动画覆盖。

## 配置

现有 GroundObjectController 的 FallEffectScene 仍指向 Animation_item.tscn，FallAnimationName 仍可填写 fall_emoji_bomb、fall_bed_a 等原名称，不必逐个迁移。FallPhysics 在实例进入场景树之前解析外观，再实际播放 fall 并按区域持续时间缩放速度。

其他生成链直接实例化该场景、设置根节点 AnimationName=fall_xxx 后 AddChild，也由 ItemFallVisual.Ready 兼容。直接对 AnimationPlayer.Play("fall_xxx") 的调用应改为根 ConfigureForKey(key)，再播放 fall；动画库只包含 RESET 和 fall。

外观表位于 resources/effects/item_fall/visual_catalog.tres。各实例共享表和贴图，坠落时只实例化一棵通用动画节点树。

楼层家具统一在表的 Profiles 中登记外观，并在 GroundObjectController.FallAnimationName 中填写对应的键，留空 FallVisualProfile。例如 Furniture_E_bedB 使用 fall_bed_b。外观沿用地面家具的实际贴图、缩放和裁切范围，位置相对地面检测点计算。其他需要单独覆盖外观的物品可在 FallVisualProfile 中指定独立资源。

E 层家具的地面与坠落贴图均使用 0.33 缩放。床头柜等贴图上下留白不对称，地面的 Outline 已校正贴图位置。坠落外观取家具本体相对地面检测点的偏移，使用完整贴图，忽略描边层额外扩展的区域。

ItemFallVisualProfile 包含真实贴图、Sprite 局部位置、基础缩放、旋转、Offset、Centered、翻转、区域裁切、帧配置、颜色和材质。默认从原动画场景提取真实 Sprite 参数，不以背包 Icon 替代。位置参数与 GroundObjectController.FallEffectOffset 的世界生成偏移独立。

查找顺序为调用方显式 FallVisualProfile → 替身根节点 VisualProfile → Catalog 中的配置键 → fall_small。当前表未登记 fall_small，新增外观时应验证配置键能解析到目标贴图。

星光材质每个实例独立复制，防止不同播放进度互相覆盖 shader alpha。贴图和外观表仍共享。根下 AnimationPlayer 只操作通用动画变换，不改写 Sprite 外观基础变换。

## 备份与验证

迁移时使用的原始大场景临时备份已在验证完成后删除，不参与运行。原动画映射表中的两个逗号语法错误已在迁移过程中修复。

迁移后场景从 109 个节点变为 7 个；Animation_item.tscn 从约 1.86 MB 变为约 10.5 KB，外观表约 20.3 KB。尚未进行实际帧耗时基准测试，不据此承诺固定 FPS 提升。

1622 项运行断言通过，包括 52 个原名称各 7 个时间点的外观、变换、层级、星光变换与 alpha 等价性，进入场景树前配置、2 条动画/7 节点约束、fall_small 兼容、持续时间缩放、并发材质隔离、独立回收及显式外观覆盖。临时迁移与测试场景、脚本、日志在验证后清理。
