# Yui（P2）Spine 动画清单

本文统一记录 Yui 的动画 ID、播放入口、动作需求和接入进度。技能规则见 [P2_SKILL_SYSTEM.md](P2_SKILL_SYSTEM.md)，任务、碰撞和飞行位移见 [P2_ARCHITECTURE.md](P2_ARCHITECTURE.md)。

## 已导出动画

[P2 场景](scenes/actors/characters/P2.tscn) 通过 [骨骼资源](animations/spine/Enemy_A1_yui.tres) 引用 [Enemy_A1_yui.spine-json](assets/spine/main_character/Enemy_A1_yui.spine-json)。当前共 **12 个**片段，常规状态使用 9 个，手持和投掷场景使用 2 个，另有 1 个待接入。时长取导出时间轴末帧，单位为秒，四舍五入至两位。实际播放时间还受速度和中断影响。

| 动画 ID | 时长 | 播放 | 接入情况与动作用途 |
| --- | ---: | --- | --- |
| `walk` | 1.00 | 循环 | [Idle](scripts/companions/states/P2IdleState.cs) 静止悬浮与 [Walk](scripts/companions/states/P2WalkState.cs) 自由移动共用。当前没有独立的 idle 片段 |
| `move` | 0.67 | 循环 | Walk 快速跟随、召回和支援接近，由控制器的 IsFollowingMode 决定 |
| `action` | 1.00 | 单次 | [Action](scripts/companions/states/P2ActionState.cs) 用于开箱、一次性机关和多种支援起手 |
| `hold` | 0.93 | 循环 | [Hold](scripts/companions/states/P2HoldState.cs) 持续操作机关，包括压杆和地图破解 |
| `carry` | 0.73 | 循环 | [Carry](scripts/companions/states/P2CarryState.cs) 搬运武器或奖励返回玩家身边，双手与货物挂点对齐 |
| `flight_carry` | 0.60 | 循环 | [FlightCarry](scripts/companions/states/P2FlightCarryState.cs) 抓住玩家飞行，手部贴合玩家头顶 |
| `flight_carry_hit` | 0.73 | 单次 | [Hit](scripts/companions/states/P2HitState.cs) 飞行中玩家受击，Yui 惊慌脱手。P2 场景通过 FlightCarryHitAnimation 指定 |
| `hit` | 0.43 | 单次 | [普通受击](scripts/companions/states/P2HitState.cs) 在击退仍持续时将当前轨道停在 `HitImpactDuration`（默认 5/30 秒），位移结束后继续回正。播完后检查累计眩晕。飞行脱手不使用此停帧 |
| `stun` | 1.00 | 循环 | [Stun](scripts/companions/states/P2StunState.cs) 眩晕招式或投出落地直接播放，累计眩晕在最后一次普通受击结束后播放。`StunEffect` 默认引用 [StunStars](resources/effects/StunStars.tscn) 实例，可在实例上调整位置、轨道半径和周期 |
| `struggle` | 0.80 | 循环 | [玩家手持 Yui](resources/effects/Furniture_Yui_Hold.tscn) 时挣扎 |
| `thrown` | 0.67 | 循环 | [Yui 被投出](scenes/items/Furniture_Yui.tscn) 后飞行与回弹，旧骨架缺片段时回退到前倾的 move |
| `pickup` | 0.33 | 待接入，建议单次 | **已有素材**。[搬运任务](scripts/companions/P2TaskController.cs) 取物成功后直接进入 Returning，未见播放此片段。先预览动作与手部挂点再接入 |

### 共用动作与生效时机

- [控制器](scripts/companions/P2CompanionController.cs) 按任务阶段选姿势。[支援流程](scripts/companions/P2TreatmentHandler.cs) 使用 `action` 表现治疗、复活、护盾、诱饵启动和投掷武器。治疗、复活及护盾默认在 0.5 秒生效，[普通投掷](resources/companions/skills/Throw.tres) 和 [反制投掷](resources/companions/skills/branches/Throw_Counter.tres) 当前在 0.2 秒出手。调节 ActionImpact 时同步核对手势、道具显隐和效果。
- [投掷 Yui 的分支](scripts/companions/P2ThrownSkillHandler.cs) 隐藏原 P2，由 [手持和投掷场景脚本](scripts/fx/YuiFurnitureVisual.gd) 播放 `struggle` 和 `thrown`。直接放下恢复原角色，投出落地后才进入眩晕。下文的 `throw` 指 Yui 主动扔武器。
- 搬运与武器出手使用 P2 的 HeldVisualAnchor，目前跟随 SpineBoneNode 绑定的 bone5。Anchor_ItemDrop 用于落物定位。左右翻转时检查手与道具是否贴合，保留场景中的挂点配置。
- [飞行会话](scripts/companions/P2FlightSkillHandler.cs) 负责整体升降、绕头顶摆动、脱手惯性与落地分离。检查 Spine 动作时连同描边和地面阴影一起预览，避免重复添加整段位移。
- 玩家被携带时的 `idle_holding_item`、玩家倒地动作和[全息投影](resources/effects/YuiHologram.tscn)的玩家骨骼动作不计入 Yui 的片段数。

### 被抓取时的挣扎

`struggle` 可复用于其他被抓取状态。建议循环 0.6～0.8 秒。保持抓取点稳定，身体小幅左右扭动。左手向左挥出并收回，右手再向右挥出并收回，每次只挥一只手。双脚一前一后用力踢蹬，每半个循环交换前后位置。表情参考 `flight_carry_hit`，双眼紧闭成「＞＜」形，张嘴大叫，表现出急着挣脱的慌乱感。首尾动作自然衔接。

## 待制作建议

以下 20 个 ID 均为建议，尚未在当前 Yui 骨骼中导出。优先级和时长供排期与试播参考。已有的 `pickup` 单独跟进接入，无需重复制作。

### P0 · 技能与交互

| 建议 ID | 用途 | 建议播放 | 动作需求与衔接 |
| --- | --- | --- | --- |
| `throw` | 主动投掷武器 | 单次 0.5～0.7 秒 | 后仰向后拉武器，前倾甩出，翅膀后展，轻微回弹。按当前资源第 0.2 秒松手，普通与反制共用 |
| `hack` | 地图破解 | 循环 0.8～1.2 秒 | 身体前倾，双手交替敲击虚拟键盘，视线集中，耳朵轻摆。适配不同破解时长，取消时可随时退出 |
| `heal` | 基础治疗与治疗圈 | 单次 0.8～1.0 秒 | 双手胸前合拢，闭眼蓄力，向玩家伸手，身体小幅上浮。治疗圈持续阶段由独立特效维持 |
| `revive` | 紧急复活 | 单次 1.0～1.5 秒 | 表情焦急，双手高举后向倒地玩家用力下按，身体反弹。下按对齐救援生效点 |
| `shield` | 展开护盾 | 单次 0.7～0.9 秒 | 双手胸前交叉，向前撑开，身体稍向后倾。撑开时出现盾环 |

### P1 · 待机与动作衔接

| 建议 ID | 用途 | 建议播放 | 动作需求与衔接 |
| --- | --- | --- | --- |
| `idle` | 静止悬浮 | 循环 1.5～2.0 秒 | 轻微呼吸、眨眼、耳尖摆动，双脚自然下垂，翅膀维持悬浮。自由移动继续使用 walk |
| `decoy_cast` | 诱饵启动 | 单次 0.6～0.8 秒 | 身体短暂收缩，双手向两侧展开，展开时切换全息投影 |
| `drop` | 主动放下物品 | 单次 0.3～0.5 秒 | 从 carry 向下伸手，松手后轻微上弹。受击掉落可直接中断 |
| `flight_start` | 抓住玩家 | 单次 0.3～0.5 秒 | 探身向下抓握，双臂绷紧，翅膀发力，末帧接 flight_carry |
| `flight_end` | 正常落地松手 | 单次 0.3～0.5 秒 | 接 flight_carry，松手后回弹并恢复悬浮，受击仍走 flight_carry_hit |
| `stun_end` | 眩晕恢复 | 单次 0.4～0.6 秒 | 摇头清醒，耳朵竖起，身体恢复平衡，避免延长实际眩晕 |

### P2 · 住宅、对白与情绪

| 建议 ID | 建议播放 | 动作需求 |
| --- | --- | --- |
| `idle_look` | 单次 | 左右张望，耳朵随视线转动，再回待机 |
| `idle_sleep` | 单次 | 闭眼打盹，缓慢下沉后惊醒 |
| `talk` | 循环 | 嘴部轻微开合，配合小幅手势，气泡关闭后收势 |
| `happy` | 单次 | 双手举起，身体轻快雀跃 |
| `angry` | 单次 | 叉腰鼓脸，耳朵向两侧压低 |
| `surprise` | 单次 | 突然后仰，双手张开 |
| `worry` | 循环 | 双手靠近胸口，眉毛下垂，视线朝向玩家 |
| `wave` | 单次 | 单手连续挥动，配合住宅提醒，避免持续抢占待机 |
| `point` | 单次 | 面向有效目标，伸手指引宝箱、机关或危险方向 |

## 接入与验收

1. 导出后核对骨骼的 animations 键和末帧时间。将对应记录从建议表移至已导出表，保留动作需求，标明是否已接入。
2. 优先在已有状态或技能资源上提供动画选项。新增技能专属片段时建议保留 `action` 回退，按实际行为决定是否需要新状态。独立特效由技能资源配置。
3. 对齐生效帧。测试正常播放、中断、目标失效、换房和卸载，确认结算只发生一次，未生效的支援不误扣冷却，循环姿势能退出。
4. 检查两种朝向、挂点和描边，验证拾取到搬运、起飞到降落、受击脱手、举起到投出四组衔接。可参考 [技能测试](scripts/tests/P2SkillProbe.cs) 和 [投掷测试](scripts/tests/P2ThrownProbe.cs)。
