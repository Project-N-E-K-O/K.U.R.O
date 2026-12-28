# KURO 项目实施路线图

**当前优先做音效。** 已接入[战斗、反制、武器和家具材质](#战斗与家具音效)，以及[拉杆房、宝箱、金币与 Yui 协作](#拉杆房试听表)。下一步在实际关卡试听不同距离下的预警与接令声。

[项目进度](#项目进度) · [听感设计](#听感设计) · [拉杆房试听表](#拉杆房试听表) · [全项目声音清单](#全项目声音清单) · [接入设计](#接入设计) · [实施与验收](#实施与验收)

本文记录当前工作区能核实的实现、已确认的玩法和下一步建议。**已有**指找到运行路径或正式配置，实机验收另记。**部分**指已有基础但仍缺关键环节。**待设计**和**暂缓**不计作已承诺的功能。除音效优先外，下列顺序供排期参考。

## 项目进度

| 顺序 | 模块 | 当前依据 | 下一步与完成标志 |
| --- | --- | --- | --- |
| 01 | 音效与音乐 · 阶段 A、B 和部分 C 已接入 | [常驻播放器](scripts/audio/AudioManager.cs)、[声音库](resources/audio/GameAudio.tres)、[总线](default_bus_layout.tres)、[协作反馈](resources/audio/Cooperation.tres)、[战斗和物件反馈](#战斗与家具音效)已接通 | 实机听辨多敌人交战时的预警、接令与反制，补充音效调试信息 |
| 02 | 剧情与对话 · 部分 | [Dialogic 过场步骤](scripts/systems/cutscene/steps/DialogicStep.cs)、[本局记忆和永久剧情标志](scripts/systems/memory/GameMemoryService.cs)可复用 | 用 Godot 资源配触发规则，Dialogic 维护对白，过场资源编排镜头。两条剧情被中断后可分别从未完成段落恢复，跳过或重进不重复发奖 |
| 03 | 出击中途续档 · 部分 | [存档与出击结算](scripts/managers/SaveManager.cs)已有。[酒店会话](HOTEL_FLOOR_SYSTEM.md)仍缺完整持久化 | 先验证一层内退出重进，恢复实际布局、探索、敌人与波次、机关、家具、掉落、商店、构筑及 Yui 单局状态，再测换层。不能重复领物或结算星星 |
| 04 | 构筑二 · 投影协议 | [ReplicaCore](CORE_DELIVERY.md#replicacore) 已可从住宅装配，支持本体同步、倒地扫描、敌人部署和电量 | 试玩对比分路与合击收益，调整不同型号耗电，再设计专属卡 |
| 05 | 挑战与奖励 · 已有，扩展待定 | [正式目录](resources/stages/hotel_room_catalog.tres)中 B、C 两主题的 03、04 挑战房均归入 Puzzle。已有[挑战规则](CHALLENGE_ROOM_SYSTEM.md)、[奖励](REWARD_SYSTEM.md)和[商店](SHOP_SYSTEM.md) | 优先打磨现有机关与弹幕房。新增谜题、钥匙库存、品质和购买规则另行定案，当前试听不依赖它们 |
| 06 | 图鉴与邮箱 · 部分 | [图鉴](scripts/ui/CompendiumWindow.cs)仍有占位条目，[桌面邮箱](scenes/ui/menus/DesktopMenu.tscn)禁用 | 图鉴接真实目录和当前档发现进度。邮箱待用途确定后再开放。若包含奖励，读档和重复打开只能领取一次 |
| 07 | 外部伙伴 · 部分 | [游戏状态](scripts/systems/ai/GameStateProvider.cs)及[模型请求](scripts/systems/ai/OllamaGenerateClient.cs)已有。尚缺 N.E.K.O. 桌面伙伴完整联调证据 | 验证接管、当前身份、玩家拒绝、迟到回复、断线回退与重连。游戏保留判定和结算权，外部回复不能直接播成功音 |

**并行维护。** [Yui 正式目录](resources/companions/Progression.tres)已列出治疗、护盾、诱饵、破解、飞行和投掷六项。旧挡伤已移除，v2 存档按[技能规范](P2_SKILL_SYSTEM.md#2-养成存档与装备槽)清理旧记录并退星。三技能槽及永久装备槽已有实现。飞行分支二待设计，[Spine 清单](P2_SPINE_ANIMATIONS.md)中的 `pickup` 待接入，建议动画按制作进度推进。[选卡暂存队列](BUILD_SELECTION_QUEUE_DESIGN.md)继续暂缓。

## 听感设计

沿用[酒店提示音与卡通动作音](P2_AND_GAMEPLAY_ROADMAP.md#音效先统一风格和素材清单)。[声音库](resources/audio/GameAudio.tres)共 84 条 Cue，使用 102 个 WAV，含战斗 13、武器 32、家具与投掷同伴 44、协作 12，以及原有拉杆临界预警 1。参考《WaltzAndJam》中动作的重音间隔、音高变化和变体设计，音源独立制作。配音与外部语音仅预留。

| 玩家听到的声音 | 传达什么 | 建议做法 |
| --- | --- | --- |
| 有节奏的酒店提示音 | 宝箱是否许可、是否已经出货 | 杆座落下后再响两声上行门铃。拉杆松开带弹簧回摆，超时落锁。开箱时先松扣再弹盖，掉落生成时才播放连续冒泡声 |
| 有弹性的卡通动作音 | 谁在用力，碰到了什么 | 挥击用中低频风声，命中有短回弹，玩家受伤时尾音下滑。木头像积木散落，金属像薄锅颤动，软家具泄气，设备破坏时音高快速滑落。轻重仍由材质配置控制 |
| 轻巧的同伴提示 | Yui 是否接令、物品是否送达 | 接令用一声带气息的上滑音。压杆成功后已有箱边提示，省掉重复的到位音。送达时先听见物品轻落，领取成功才有和弦。自动捡币不报接令 |
| 短促、突出的危险与反制音 | 需要立即行动，或反制已经成功 | 预警保留来袭方向，反制用清脆重音截断同次普通命中的听感。密集破坏时仍能听清，慢动作中也能辨认 |

**已确认的触发规则。** 脚步、挥动等跟动作对帧，购买、反制、奖励到账等跟实际结果。两者共用声音库。每次反馈由一个来源触发。默认只听当前房间，明确允许的跨房提示和能影响玩家的危险例外。短时间内合并重复碰撞和破碎声，危险与关键操作优先。静音时仍保留灯光、描边、字幕、气泡和进度条。

**音色对照。** [预警](assets/audio/lever_last_second.wav)用半秒的高低双音，[宝箱放行](assets/audio/cooperation/chest_ready.wav)用上行双音，[Yui 接令](assets/audio/cooperation/yui_accept.wav)用一声连续上滑，[金币到账](assets/audio/cooperation/coin_credit1.wav)有三种短拨音。试听时背对箱子，检查能否分辨「收到指令、现在可开、快要失效、金币到账」。

## 拉杆房试听表

在 Godot 打开[挑战房统一试玩](scenes/tests/ChallengeRoomPreview.tscn)，按 F6 后选择「单杆测试」。先独行开箱，再让 Yui 压杆，最后由玩家压杆、装备破解的 Yui 代开。三条路线共用下面 11 项反馈。

[AudioManager 场景](scenes/managers/AudioManager.tscn)的 `Cooperation` 属性引用[协作配置](resources/audio/Cooperation.tres)，可在检查器里替换或留空各项声音。10 项新增反馈使用 [12 个合成 WAV](assets/audio/cooperation)，其中金币有 3 个变体。临界预警沿用拉杆自身的 `WarningCue` 和[原预警资源](resources/audio/LeverWarning.tres)。

| Cue ID | 唯一触发时机 | 听感、位置及取消条件 |
| --- | --- | --- |
| `yui.accept` | [P2TaskController.Start](scripts/companions/P2TaskController.cs) 受理玩家发出的新任务 | 居中单音。轮盘悬停、拒绝、自动捡币、恢复任务和重新就位不响 |
| `lever.press` | [拉杆](scripts/environments/ReboundLever.cs)实际从无人压住到被压住 | 杆座方向有弹簧感的咔哒。轮流接手但拉杆未弹起时不重播 |
| `chest.ready` | [关联权限](scripts/environments/TimedChestAccess.cs)的可开窗口由关转开 | 箱边上行双音。仅在新窗口响一次，窗口内补满时间不重复提示 |
| `lever.release` | 最后一位操作者松开，机关仍有效并开始回弹 | 杆座弹簧回缩。受理开箱导致的退役不响 |
| `lever.warning` | 仍在回弹且剩余时间从阈值上方跨入预警区 | 复用 [lever_last_second.wav](assets/audio/lever_last_second.wav)。每次跨入响一组，重按立刻停，补满后再次跨入可重播 |
| `chest.expire` | 有效窗口自然倒计时归零 | 箱扣轻响。退役、切房、重载和开箱动画期间都不报超时 |
| `chest.open` | [RewardChest](scripts/environments/RewardChest.cs) 受理开箱，或已解锁宝箱直接打开成功 | 箱边机械弹开声。受理时立刻停止预警，同一箱出货失败后重试不重复开盖 |
| `chest.dispense` | 宝箱确认生成至少一件掉落并触发 `Opened` | 短促出货声。多件掉落只响一次，失败时不播 |
| `reward.deliver` | [P2WeaponCarrier.Deliver](scripts/companions/P2WeaponCarrier.cs) 成功放下非金币物件 | 在实际落点播轻落声。任务取消、眩晕掉落和只到达箱边都不报已送达 |
| `coin.credit` | [金币](scripts/items/pickups/Coin.cs) 调用 `AddGold` 后、发出 `Collected` 前 | 玩家与 Yui 共用居中短音。同房 75 毫秒内合并，最多 3 声并发，金额仍逐枚结算。读档、退款、调试改余额不响 |
| `reward.grant` | [RewardPickup](scripts/items/pickups/RewardPickup.cs) 直接发放成功，或选择后 `Grant` 成功 | 走 UI 总线，`PlayWhilePaused` 允许选择确认时在暂停中发声，仍按房间过滤。仅打开选择、放弃和发放失败都不响 |

### 三个容易听错的时机

1. 压杆让宝箱暂时可开。此时 `IsUnlocked` 仍可能为假，`Unlocked` 也可能在场景初始化时发出。可开提示取实际窗口变化，关联箱体通过配置引用指定。同一轮回弹中重新压杆会补满时间，`Cycle` 不变。该轮可开音只响一次，预警则按每次重新跨入阈值播放。
2. `OpeningStarted` 表示请求受理，[TimedChestAccess](scripts/environments/TimedChestAccess.cs) 会让拉杆退役。`Opened` 才代表成功出货。最后一刻受理后，即使动画跨过原截止时间也不应再响警报。
3. 地上的奖励被清除可能是玩家放弃。领取音只跟成功发放，交给 Yui 取回时也遵守同一规则。

[拉杆](scripts/environments/ReboundLever.cs)负责计时和杆座反馈。每轮首次放行及自然到期时，`WindowFeedback` 通知[关联的权限组件](scripts/environments/TimedChestAccess.cs)，由仍受此权限控制的宝箱在自身位置播放提示。更换拉杆引用或离树时解除旧订阅。

## 全项目声音清单

首批素材按事件分组制作。后续每条资源登记 Cue ID、用途、唯一触发方、听众范围、定位、总线、循环、变体、优先级、文件来源及试听状态。ID 用于库内查找，业务组件通过 Inspector 选择资源。下表列出整体范围，已接入的内容见下方接入设计。

| 分组 | 首批内容 | 触发与复用方式 |
| --- | --- | --- |
| 界面与住宅 | 悬停、确认、取消、选档、Yui 解锁与装配、调试栏 | 界面音居中。焦点未变化时不重复悬停，住宅交易在保存成功后才确认 |
| 角色与武器 | 不同地面的脚步、冲刺、挥动、出手、回弹、入坑 | 对帧动作由 [Spine](scripts/controllers/SpineController.gd) 或 AnimationPlayer 标记。出手与命中分开，挥空只听挥动 |
| 战斗与敌人 | 出场、攻击预警、命中、受伤、护盾吸收、反制、击败、Boss 转阶段 | 方向提示放在实际来袭处。[扣血](scripts/core/GameActor.cs)统一订阅 AnyDamageTaken，免伤不播扣血音。[反制成功](scripts/core/events/CombatChallengeEvents.cs)取 CounterSucceeded。Boss 独立转阶段提示待接入 |
| 家具与环境物 | 拿起、落地、撞击、破裂，木材、金属、软垫与特殊设备 | 材质由物品声明，轻重可复用 [ThrowTier](scripts/items/ItemDefinition.cs) 或声音配置覆盖。先共用再叠特色层。[刚体破坏](scripts/items/world/RigidBodyWorldItemEntity.cs)取 Destroyed，碎片不逐件触发主破裂声 |
| 酒店与机关 | 战斗闸门、电梯、传送舱、空气墙、拉杆、挑战开始与倒计时 | 依实际启停、开闭与完成事件。靠墙只在接触开始提示，持续贴墙不逐帧响。沿用现有房间权限 |
| 同伴与技能 | 接令、拒绝、交付、眩晕与恢复、治疗、盾、投影、破解、飞行、投掷 | 以[技能生效](P2_SKILL_SYSTEM.md)为准。Yui 共用的 action 不能推断施放了哪项技能。保留气泡，飞行风声与投影底噪随会话结束 |
| 构筑与奖励 | [快递箱](CORE_DELIVERY.md)开启、核心弹落与换核、Machine 热量、Throw 生成物、升级、选卡、购物 | 同批落地声合并。[购买](scripts/systems/shop/ShopPurchaseService.cs)区分扣款待选、最终成功和放弃。Pending 不播领取音，立即返回与完成回调不能重复报成功 |
| 过场与对白 | 转场、广播、剧情提示、可选打字音 | Dialogic 与过场只选一处触发同一声。跳过时清理未播段落，禁止集中补播 |
| 氛围与音乐 | 住宅、楼层环境、探索、战斗、首领、结算与切层 | 环境循环归属房间或楼层，音乐按游戏状态切换。进入同曲房间延续播放，短暂开菜单不重启 |
| 语音预留 | 角色配音、外部伙伴发声 | 预留独立输出总线。语音输入另管，本轮不录制、不采集麦克风 |

## 接入设计

### 阶段 A 接入方法

[常驻管理器](scenes/managers/AudioManager.tscn)随游戏启动，加载[正式声音库](resources/audio/GameAudio.tres)。协作、战斗、武器、家具共用该库。以下为已实现的接口，后续各批次复用。

| 操作 | 配置与行为 |
| --- | --- |
| 添加声音 | 参照 [LeverWarning.tres](resources/audio/LeverWarning.tres) 新建 [AudioCue](scripts/audio/AudioCue.cs)，选择音源和总线，加入库的 `Cues`。库启动时检查空 ID、重名、空音源和无效总线。ID 忽略大小写及首尾空格，重名项禁止按 ID 播放。运行时更改列表内容后调用 [Rebuild()](scripts/audio/AudioCueLibrary.cs) |
| 播放与中断 | 世界音调用 [AudioManager.Instance?.PlayAt(cue, source)](scripts/audio/AudioManager.cs)，保存返回的句柄，取消时调用 `handle?.Stop()`。未获准播放会返回空。关闭 `Spatial` 时仍按房间过滤。一次性短音默认记录触发位置，`FollowSource` 跟随声源。循环和跟随都要求有效声源 |
| 指定听众 | 可显式指定 `Listener`，否则解析同世界中唯一的 `ListenerGroup` 成员。跨房例外须同时启用 `AllowCrossRoom`，并将事件确认的听众作为第三个参数传给 `PlayAt`。听众改变、离房或原房间卸载时停止旧声音 |
| 设置并发 | 定位与非定位两个池默认各预热 4 个，最多各 16 个，可在管理器场景调整。通过 `ConcurrencyGroup`、`MinIntervalSeconds` 和 `MaxSimultaneous` 控制同房重复音。池满时更高 `Priority` 可替换低优先级声音 |
| 调整混音 | 菜单短音使用 `PlayGlobal`，音乐使用 `PlayBgm`。未指定总线时短音走 SFX，音乐走 Music。[设置菜单](scenes/ui/menus/SettingsMenu.tscn)的三条滑杆由 [GameSettingsManager](scripts/managers/GameSettingsManager.cs) 保存至 `user://config/window_settings.cfg` 的 Audio 节，零位静音，重启恢复 |
| 验证预警 | [回弹拉杆](scripts/environments/ReboundLever.cs)通过 `WarningCue` 引用同一资源。缺少管理器、Cue 或音源时才尝试本地 `WarningSound`。房间过滤或通道限制拒播时保持静音。重按、开箱、过期及卸载会停止预警 |

### 战斗与家具音效

物品音效扩充了 18 条武器 Cue 和 19 条家具与同伴 Cue。音源存放在 [combat](assets/audio/combat)、[weapon](assets/audio/weapon) 和 [furniture](assets/audio/furniture)。在 [Cue 资源](resources/audio) 中替换 `Stream` 和 `Variants`、调节音量和并发。短音从主音源与变体中选取，尽量避免相邻两次重复，不消耗玩法随机序列。Yui 被举起、投出和落地走 Companion，其余战斗与物品音走 Combat，均汇入 SFX。

| 事件 | 已接入的 Cue | 触发与配置 |
| --- | --- | --- |
| 战斗启停与出场 | `combat.start / end / spawn` | [BattleArena](scripts/managers/BattleArena.cs) 真实封场和清场时在本房居中播放，卸载时静音。用 `PlayBattleSounds` 关闭。敌人动态生成并定位后在落点播放，同批合并。预装、预热不触发，可对单个敌人关闭 `PlaySpawnSound` |
| 攻击预警与反制 | `combat.warning / counter` | [EnemyAttackTemplate](scripts/actors/enemies/attacks/EnemyAttackTemplate.cs) 的 `EnableWarmupWarning` 控制预热提示，`WarmupWarningSource` 可指定来袭挂点。退出预热只停自己的提示。[战斗反馈](scripts/audio/CombatAudio.cs) 在伤害通知结束时，用成功反制音替换同一攻击者与受击者的这次命中 |
| 伤害与护盾 | `combat.hit / hurt / defeat / down / shield` | 敌人、玩家分别区分普通扣血和致死。护盾首挡、方向格挡和雨伞吸收走防护反馈，免伤窗口内连续攻击不会重复报扣血 |
| 武器 | 13 件近战、7 件投掷各有出手音，另有空手 | 挥动随主动画 hit 播放，挥空也响。玩家或 Yui 成功投出才播放投掷音，回旋镖实际接住才播回收音。中途换槽保留出手时的配置 |
| 家具 | 56 件常规家具、行李安检灯和 Yui 的投掷物定义 | 复用木材、金属、软垫、设备等[材质配置](resources/audio/materials)，按实际重量档调整音高。行李安检灯禁止拿起，仅配置撞击和破坏。Yui 使用独立的[拿起、投出和落地声](resources/audio/materials/Yui.tres)，不触发普通破碎声 |

#### 给单件物品换音效

在 [物品资源](resources/items) 的 `Item Audio` 分组指定配置。只改一件时先复制共享配置。若要换音源或改音量，也要新建或复制对应的 Cue，并为新 Cue 指定唯一 ID、加入声音库。共用配置或 Cue 的其他物品会跟随原资源的改动。

- **近战** 在 `WeaponAudio` 引用 [WeaponSoundProfile](scripts/items/WeaponSoundProfile.cs)。`AttackSteps` 索引 0 对应 hit 第 1 段，空项沿用 `Attack`。例如[机械冲撞臂](resources/audio/weapon/profiles/MechGlove.tres)前两段共用挥击声，第三段换收尾重音。缺省时依次查 [Weapons.tres](resources/audio/Weapons.tres) 的 `ItemOverrides`、`SwingByTag`、`Unarmed`。
- **投掷武器** 单独设置 `Throw` 和 `Return`。投出声可回退到物品 ID 覆盖，再到公共投出声。接回声回退到公共 `Return`，冷却结束不算接回。钻头、激光笔、回旋镖沿用原 ID 覆盖，其余 17 件已有[单件配置](resources/audio/weapon/profiles)。实伤、反制仍由战斗结果决定。
- **家具** 在 `FurnitureAudio` 引用 [FurnitureAudioProfile](scripts/items/FurnitureAudioProfile.cs)，可分别配置拿起、投出、飞行、放下或着地、撞击和破坏。只放下不播放投出声。[花盆](resources/audio/materials/Ceramic.tres)以 `Break` 替换主破坏声，[餐车](resources/audio/materials/FoodCart.tres)用 `BreakAccent` 叠加餐具声。留空的动作不发声。
- **飞行** 行李车和餐车共用轮声，无人机使用旋翼声。`Travel` 需要开启 `Loop`、`FollowSource`、`Spatial`。首次有效地面投影后才启动，跟随该实例，碰墙、着地、销毁或卸载时停止。瞬间碰壁或落地不会补播。

瞬时声音需要在物件释放前确定位置，调用 `PlayOneShotAt(cue, world, point)`。投掷物用实际地面投影判断房间。不同材质使用共同的接触组和破坏组抑制密集碰撞，预警和反制的优先级更高。独立预警保留各自的方向。

### 一次声音如何产生

1. **发起。** 对帧事件来自主动画轨道，描边副本不发声。SpineController 已有 hit 和 effect，建议另加声音事件或可配置标记映射。结果音从实际业务信号发起，缺少信号时只在状态改变处补通知，不轮询 UI、解析对白或监听按键猜测结果。
2. **配置。** 建议场景上的声音组件导出事件与 Cue 的对应关系，动作和业务可以引用同一声音库。发起时提供声源实例、位置或跟随挂点、所属房间、操作标识及必要的材质信息。库维护素材，触发者决定发生了什么，播放器不判断宝箱是否可开。
3. **筛选。** 先确认当前世界与房间，再按操作标识去重。被过滤的邻房事件不占播放器，也不能压掉本房的同类音。一次性破坏声在物件释放前记录位置和房间，跟随音在目标失效时停止。
4. **混音。** 按可配置的同组间隔、同时播放上限与优先级处理。先合并同房、同类、短时间内的普通命中、碎裂和同批入账，首声立即播放。不同方向的危险源分别保留。高优先级可替换低优先级，低优先级满额时丢弃过时音，不排队迟播。
5. **退出。** 静态信号与场景订阅在离树时解绑。循环绑定发起会话，取消、离房、退役与卸载均释放。旧停止回调只可影响原播放实例，不能停掉已复用的通道或下一首音乐。

### 房间范围与混音

**先决定谁能听，再决定从哪里听。** 居中声也可以只在当前房间播放。首轮建议沿用拉杆现有的 2D 定位，保留场景音量 −6 dB 和听距 4400 作为对照。若远端试听不清，再对比同房居中播放，不扩大到邻房。

| 范围 | 适用场景 | 判定 |
| --- | --- | --- |
| 当前房间，默认 | 战斗、机关、家具、房内同伴提示 | 同一 World2D，使用 [RoomScope2D](scripts/scenes/RoomScope2D.cs) 比较实际实例。摄像机缩放、同名模板、房间预生成不改变听众 |
| 明确跨房 | 能直接影响本玩家的危险、设计指定的跨房提示 | 由事件提供者确认目标与权限，音效组件显式允许。只放行该次提示 |
| 全局 | 设置、菜单、全局音乐 | 不依赖房间。离开原场景后清理旧场景专属声音 |

独立单房场景中，TryResolve 成功且双方均无房间时，允许同世界内正常发声。已分房但解析失败、正在换层或旧实例失效时，丢弃归属不明的房内声。楼层切换只消费[既有生命周期](HOTEL_FLOOR_SYSTEM.md)，不在音频模块增加选房或生成逻辑。

**[当前总线](default_bus_layout.tres)。** 总音量、音乐、音效三个滑杆分别控制 Master、Music、SFX。Master 下设 Music、SFX 和预留 Voice。SFX 下分 UI、Combat、Ambience、Companion。后续可在危险预警与反制时短暂压低环境和音乐，结束后回到用户当前音量。

**暂停与音乐。** [暂停管理](scripts/managers/PauseManager.cs)冻结世界时，场景音与预警随玩法暂停，界面可操作，音乐建议压低并保留进度。普通气泡和指令轮盘沿用世界的实际暂停状态。探索与战斗切换可参考 [BattleArena](scripts/managers/BattleArena.cs) 的 BattleStarted 和 BattleEnded，特殊房间以其实际战斗事件为准。切层、跳过过场和连续切曲时撤销过期淡出，不能误停新曲。

## 实施与验收

| 批次 | 可交付内容 | 通过条件 |
| --- | --- | --- |
| A · 已接入，待试听 | 一份正式库、总线、滑杆持久化、受控短音池、房间过滤、可停止预警 | 玩家或 Yui 持续压住期间不响预警。松手跨阈值一次，重按立即停，再次跨入可重播。静音后重启仍静音，关闭再打开设置不重置 |
| B · 协作已接入，待试听 | [拉杆房试听表](#拉杆房试听表)的 11 项反馈，含开箱、代开、送达、金币和奖励入账 | 独行、Yui 压杆、Yui 代开三条路线均通过。未装破解不误报接令成功，倒计时末刻开箱不响超时，出货失败不响到账。取消搬运不报送达，卸载无残音 |
| C · 战斗压力，部分接入 | 已接入对帧动作、实伤、反制、武器、家具材质和金币合并。调试面板待显示声音来源、合并、拒绝原因及通道数 | 同时打碎一批家具、敌人受击、Yui 接令并触发反制。能辨认预警与反制，播放数受限，金币金额和击杀判定保持一致 |
| D · 扩展与音乐 | 按清单接入住宅、商品、选卡、其余挑战、环境及音乐切换 | 过道亲自进入有战斗反馈，Yui 未触发敌群时无战斗警报。连续进出房间、暂停选卡、跳过过场、换层和回家后没有叠播或循环泄漏 |

**本批验证。** 音效首轮 189 项、重启 21 项通过。覆盖连段去重、换武器后接回、花盆破坏、行李车着地、同时投出两件家具与中断卸载。通道压至 3 个时，重复破碎被合并，反制优先替换破碎声。离屏 [P2 投掷用例](scripts/tests/P2ThrownProbe.cs)确认 Yui 的拿起、投出、落地依次各播放一次。完整 P2 回归随后停在 [Test_begin 与 C03 宝箱数量检查](scripts/tests/P2ChestProbe.cs)，该项尚未通过。

**音效回归。** 在项目根目录运行 [RunAudioChecks.ps1](scripts/tests/RunAudioChecks.ps1)，用独立配置和 Dummy 音频驱动启动两次。首轮检查播放、过滤、回收、[拉杆房与 Yui](scripts/tests/CooperationAudioProbe.cs)、[金币与奖励](scripts/tests/RewardAudioProbe.cs)、[战斗与反制](scripts/tests/CombatAudioProbe.cs)、[武器](scripts/tests/WeaponAudioProbe.cs)、[家具](scripts/tests/FurnitureAudioProbe.cs)、[密集混音](scripts/tests/AudioProbe.cs)与设置重开，第二轮检查启动恢复。实机试听另验方向、远端响度和清晰度。
