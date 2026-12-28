# 隐藏房黑卡设计评审

「黑卡」是开发代号，玩家界面统一称「协议移植」。第二阶段已提供构筑管理器接口。第三阶段已接入专用电脑和现有邮箱，可在测试场景体验二选一提取和配置。正式黑卡池暂为空，下列 18 张卡的战斗效果尚未接入，本阶段没有新增邮件资源。楼层运行规则以 [酒店楼层规范](HOTEL_FLOOR_SYSTEM.md) 为准。

[隐藏房电脑](#隐藏房电脑) · [四次抽取](#四次抽取) · [18 张候选黑卡](#候选黑卡) · [机械脉冲](#机械脉冲的时序提案) · [各层对照](#其他楼层如何分配房间) · [B 层选定方案](#b-层选定方案) · [代价卡迁移评估](#为什么保留原有代价卡) · [选核与卡池](#接入现状与边界) · [60 张原卡逐张对照](#逐卡对照)

## 第二阶段接口

1. 在 [构筑管理器场景](scenes/managers/BuildSelectionManager.tscn) 的 `BlackCardPool` 注册黑卡，普通卡继续使用 `EffectPool`。同一张卡只注册一次。用 [BuildEffectDefinition](scripts/systems/BuildEffectDefinition.cs) 配置独立的 `EffectId`、`Rarity = Black`、宿主 `BuildClass` 及原卡 `BlackSourceCardId`。例如机械脉冲的宿主是 `Machine`，来源是 `BuildThrow_A_002`。来源必须是另一个可装配核心的专用普通池卡。每张黑卡配置一个独立的效果入口，同一 ID 只安装一份，不参与普通同族取代。
2. 效果继承 `ActorEffect` 并实现 [IBlackCardEffect](scripts/managers/BlackCardSession.cs)。装上时只挂可撤销的能力，换下时移除监听、计时器与属性修改。即时发奖类效果不能装配，备用卡也会预检。隐藏房终端节点实现 [IBlackCardSource](scripts/managers/BlackCardSession.cs)，在 `CanUseBlackCards` 按实际实例检查同房和距离。玩家主动打开「协议移植」时调用 `TryOpenBlackCards(player, source, out session, out reason)`。成功后由本次会话占用选牌，关闭时调用 `session.Close()`。玩家或来源退树会自动释放。不要在入树或查看图标时调用打开接口。
3. 从 `session.Options` 读取两张候选，确认时传回其中的原资源调用 `TryClaim`。空手时看 `IsCompensation` 和 `CompensationAmount`，调用 `TryClaimCompensation`。当前场景配置为固定 10 金币。装核后配置缺失会返回失败。每层成功领取一次，两种奖励共享机会。主动关闭未确认的会话不会消耗机会。
4. [构筑管理器](scripts/managers/BuildSelectionBlackCards.cs) 按本局保存各层领取状态和各宿主的候选。酒店沿用已提交的楼层配置，独立测试用当前场景。折返时保留原位置，其他楼层已领走的候选才补位。`CollectedBlackCards` 按获得顺序列出全局收藏，按当前宿主筛选后供配置使用。`EquippedBlackCards` 按槽位列出当前生效卡。通过 `session.TrySetLoadout(ids, out reason)` 一次提交完整组合。换核保留原槽位，开新局清空。
5. 运行 `./scripts/tests/RunBlackCardChecks.ps1` 编译并依次运行 [框架回归](scenes/tests/BlackCardProbe.tscn) 和 [正式酒店换层回归](scenes/tests/BlackCardHotelProbe.tscn)。测试在独立临时用户目录中使用模拟终端与内存卡，并复用真实玩家、核心和可卸载的属性效果。测试不会把卡写入正式资源。

## 玩家会遇到什么

装配机械核心的玩家打破一面隔断，在隐藏房里靠近电脑。交互后，从桌面打开「协议移植」。例如「提取」页给出来自投掷的「脉冲扩散」和来自投影的「背身接应」。按设计，选脉冲可以在敌群里移动放波，选背身可以故意向前挥空反击身后。两种打法都由机械的放热启动。下一次正常升级仍只会出现机械专用卡和 Normal 通用卡。

### 已确认的规则

- 按 B、C、D、E 四个网格层规划，每层保证一间隐藏房，每间可领一次。现版 E 仍是独立预览，接入正式路线后才有第四次机会。线性楼层与独立隐藏楼层不计。B 层选定 5×5 自由布局，含首尾的主路占 5 格，分支占 4～6 格。
- 首版每核 **6 张黑卡，每间二选一**。独立黑卡池按当前核心抽取，只在隐藏房电脑开放。借用其他核心的招牌能力，保留本核的输入、资源和原有升级三选一。不会装上第二颗核心。
- 已领黑卡本局保留，换下后仍可用，也不再进入候选。未装核心时可领取固定的 10 金币补偿。
- 现有蓝、紫、金卡保留原位。Normal 不作为移植来源。额外惩罚不作为黑卡的必要条件。

## 隐藏房电脑

四层都找到并各领一张时，本局可收集 **4 张**，同时最多 **2 张生效**。建议允许两张生效卡来自同一外核。玩家在隐藏房专用电脑调整，普通技能界面只读。「协议移植」内的「提取」和「配置」分别确认。

| 玩家操作 | 电脑里的「协议移植」应用 | 结果 |
| --- | --- | --- |
| 破墙或传送进房，靠近电脑并交互 | 镜头推近，桌面显示「协议移植」「邮箱」「设置」和电源键，焦点落在[节点汇流图标](assets/ui/menu/desktop_protocol.svg)上 | 进房、开机都不抽牌 |
| 打开「协议移植」 | 「提取」展示两项候选的来源、名称和效果。已装核心但候选池为空时显示「暂无可移植协议」 | 首次生成后锁定本层候选，返回桌面、关机再开均不重抽 |
| 选中一项，按「确认提取」 | 转到「配置」。有空位自动接入，满位保留原组合，新协议进入收藏 | 再看「提取」页时显示「本层已提取」，仍可在这台电脑调整配置 |
| 打开「配置」 | 先取消要换下的协议，再勾选备用协议，按「应用配置」。当前生效的组合显示「已接入」 | 确认前原配置继续生效。满四张时有六种双卡搭配 |
| 取消调整、关应用或关机 | 丢弃未应用的配置草稿，保留已确认的提取与配置。最小化后恢复同一窗口 | 未确认提取保留本层机会。退出应用回桌面，退出电脑才恢复游戏 |
| 未装核心时打开「提取」 | 按「领取金币」获得固定 [10 金币](resources/rewards/Coins_10.tres) 补偿 | 与提取协议共享本层机会。暂时忙碌、缺玩家或配置错误都不发补偿 |

例如前两层已装「脉冲扩散」和「热力绊线」，第三层领到「背身接应」。关机离开仍能跑动放波、拉线。若预期下一房会被包围，可把绊线换成背身接应。下一台电脑仍能把绊线换回来。没找到前两间时，后面的第一张仍自动装上，按实际领取数推进。

### 电脑与应用怎样协作

1. 从 [homeTable](scenes/environments/homeTable.tscn) 派生专用场景，放入 [B](scenes/newlevels/B_hidden_01.tscn)、[C](scenes/newlevels/C_hidden_01.tscn)、[D](scenes/newlevels/D_hidden_01.tscn)、[E](scenes/newlevels/E_hidden_01.tscn) 的内容场景。保留原家具、传送锚点和出入口。用实际所属房间提供的相机区域，住宅默认的 `../CameraZone` 在这些内容根下找不到。按实例复核 [同房权限](scripts/scenes/RoomScope2D.cs) 和交互距离，避免相邻房、重名桌或过期窗口代领。
2. [BlackCardTable](scripts/environments/BlackCardTable.cs) 复用 [电脑控制器](scripts/environments/HomeComputerController.cs) 的提示、推镜、暂停和退出。桌面入树前用 `UseBlackCardTerminal` 绑定专用电脑和玩家。电源键直接返回游戏。图鉴、出击记录、选档、回标题和退出游戏在这里不可用。住宅、选档和结算均不开放「协议移植」。
3. [协议移植](scenes/ui/windows/BlackCardApp.tscn) 使用独立窗口，沿用[桌面](scripts/scenes/DesktopMenu.cs)的任务栏和焦点管理，避免重复暂停。打开时从当前终端申请会话，最小化可切换到邮箱，关闭、关机和卸载时释放会话。邮箱沿用现有信件和当前档案的未读状态，未新增邮件资源或投递条件。详见[菜单流程](menu-flow.md#隐藏房专用电脑)。

### 专用电脑回归和预览

运行 [RunBlackCardComputerChecks.ps1](scripts/tests/RunBlackCardComputerChecks.ps1) 使用独立档案检查 B、C、D 的电脑配置。默认在 [C 层试玩](scenes/Stage_test.tscn) 的隐藏房验证交互、读信、设置、协议提取、任务栏和退出复位。传 `-Floor E` 切换到 [E 层预览](scenes/tests/Stage_E_test.tscn) 复查相同流程。测试调用隔断的开通接口后将角色放到桌前，使用不同的场景身份模拟四次提取和两项协议的换装，不改正式卡池。正式酒店换层测试另行运行。

加 `-OutputDir <工程外目录>` 启用图形模式，导出 1920×1080 的房间（`room.png`）、桌面（`desktop.png`）、邮件（`mail.png`）、三版「提取」页（`style-1.png` 至 `style-3.png`）和「配置」页（`claimed.png`）。三版依次为双路汇流（`Routing`，默认）、轨道（`Orbit`）和频谱（`Spectrum`），由应用场景的 `Appearance` 指定。展示用的「脉冲扩散」「背身接应」只在[调试样例](scripts/tests/BlackCardPreviewData.cs)中临时创建，两者共用可撤销的测试效果，图文不代表已实现战斗技能。

双路汇流的左右节点按候选顺序显示来源核心，中央显示玩家当前核心。配置页顶部显示当前核心，各行显示对应协议的来源核心。两页复用核心定义的 `OrbScene`，保留外壳与动态内芯，缺少场景时沿用几何符号。

窗口截图中，`routing-ready.png`、`routing-left.png`、`routing-right.png` 依次展示待选和左右选中状态。`routing-config.png` 展示首次接入，`routing-full.png` 展示四项测试协议和槽位已满时的提示。`routing-used.png` 和 `compensation.png` 分别展示本层已提取和未装核心时的窗口。

## 四次抽取

每核 6 张，两个外核各 3 张。例如机械可抽 3 张投掷来源和 3 张投影来源。四次都领取，仍会收集到六张中的四张，能同时生效的是六张中的两张。二选一让第四次在剩余三张中仍有随机性。

**建议抽法**。先排除本局已领取的唯一 ID，包括备用卡。两种来源都有剩余时各等概率抽一张，某一来源耗尽时从另一来源等概率抽两张不同的卡，随机左右顺序。没选中的卡下次仍可出现。某个来源只剩一张时，若一直没选它，后续可能连续看到这张。下表按同一核心的实际领取轮次计算，漏房不会额外扣牌。

| 第几次领取 | 未获得 | 两个来源各剩多少 | 可出现的候选对数 | 领取后生效 / 备用 |
| --- | ---: | --- | ---: | --- |
| 第一次 | 6 | 3 + 3 | 9 | 1 / 0 |
| 第二次 | 5 | 2 + 3 | 6 | 2 / 0 |
| 第三次 | 4 | 1 + 3 或 2 + 2 | 3 或 4 | 2 / 1 |
| 第四次 | 3 | 0 + 3 或 1 + 2 | 3 或 2 | 2 / 2 |

按此规则枚举单核四次领取，忽略左右顺序，共 6,696 条展示与选择序列，覆盖 15 种四张收藏。所有序列都有两张不同的未领取候选。前三次都选投掷来源时，第四次从三张投影来源里抽两张。建议首版不刷新，不占升级券、保底、预约或额外候选。应用提供返回，关闭不消耗机会，也不发普通升级的弃选金。

## 候选黑卡

以下名称和效果用于比较玩法，强度尚未定稿。箭头由原卡指向使用它的核心。每张黑卡保留自己的 ID 和触发逻辑，避免持有另一张特定卡才有用。

### 机械核心

| 候选名 | 来源 | 玩家能做什么 |
| --- | --- | --- |
| 脉冲扩散 | 投掷 A002 脉冲扩散 | 放热起手和其后每秒从本体当前位置发一波，热尽停发 |
| 热力绊线 | 投掷 A003 节点串联 | 放热起点与本体拉线，穿线敌人减速，拉开才有效 |
| 熔甲 | 投掷 A009 对象转型 | 满热释放获得一次短时格挡，已有护盾时不覆盖 |
| 余热复演 | 投影 A006 残留指令 | 热尽后，在放热期间最后一次近战出手处重演该击一次 |
| 背身接应 | 投影 B002 背身接应 | 放热中正面挥空，背后残影反击近身敌人，本体不转身 |
| 贴身追击 | 投影 B004 附身 | 放热时近战命中，由贴身残影延迟补一击，每招限一次 |

放热中的本体和放热起点可以形成不同的攻击位置。三张投影来源牌分别鼓励在出手处留伏击、主动背对敌人和正面压制。只记录本体主动近战，残影不触发下一次追击。

### 投掷核心

| 候选名 | 来源 | 玩家能做什么 |
| --- | --- | --- |
| 助跑投射 | 机械 A005 惯性驱动 | 持乱码块同向助跑，下一投射程随路程增加，转身重计 |
| 末格冲锤 | 机械 B005 爆发推力 | 最后一格充能生成的原件首次命中强推，撞墙追加一次冲击 |
| 落地焰环 | 机械 B006 热能抽离 | 满充生成的原件投出后在最终落点放灼烧环 |
| 诱饵方块 | 投影 A005 诱饵投影 | 最近生成的静置乱码块短时吸引普通敌人，举起即解除 |
| 投掷残像 | 投影 B006 多重映射 | 原件投出后延迟重演一条虚影轨迹，只判伤，不生成物品 |
| 同型校准 | 投影 C004 同型校准 | 连续用同型原件命中提高下次撞击伤害，换型或落空清零 |

原件指玩家真正投出的那一件。满充和末格在生成扣费前判断，单格时两者可同时满足。应专测单格爆发和扩容后的收益变化。分裂件、虚影、自动析出和清场销毁不复制黑卡奖励。

### 投影核心

| 候选名 | 来源 | 玩家能做什么 |
| --- | --- | --- |
| 高电灼印 | 机械 A008 灼热反馈 | 高电量时投影命中点燃目标，全组共用冷却 |
| 停耗余温 | 机械 B003 死亡余温 | 活动投影击杀后暂停持续耗电，启动和受击照付 |
| 电能闪避 | 机械 B008 热能闪避 | 活动投影期间，闪避次数耗尽可用电量闪避，扣后保留重启所需电量 |
| 投影绊线 | 投掷 A003 节点串联 | 本体与主投影连线减速穿线敌人，附身时连至附身起点 |
| 撤收爆震 | 投掷 A004 冲击投放 | 主动收回时在主投影处震退敌人，断电与残留散去不触发 |
| 分叉首击 | 投掷 A008 进程分叉 | 每组首次有效攻击向两侧散射碎片，只出一组 |

玩家投影和敌人投影都能受益。按本次部署的活动组计数，双体共享次数和冷却。残留不再开新效果，附身保留适用的命中和连线逻辑。

## 先试哪三张

1. **机械借投掷「脉冲扩散」**。同一批敌人分别测试低热、满热、原地不动和边跑边放。玩家应该能通过每秒所在的位置控制下一波落点。如果只在跑动时有用，就会和「热流冲击」重叠。只在满热有用则会接近「热能抽离」。
2. **投掷借投影「诱饵方块」**。把一块放在侧面吸引敌人，等敌人聚拢再举起投出。只保留最近一块的引敌能力。拾起、销毁、失效或离房时立即释放敌人。可借用现有分心接口，先核实家具能否提供合法受击目标。
3. **投影借机械「死亡余温」**。用即将断电的投影抢一次击杀。击杀后出现短暂续航，连续击杀只刷新时间。玩家投影与敌人投影各测一次，尤其要辨别击杀来自投影本身还是玩家、残留或二次伤害。

这三张分别验证移动范围、敌人选目标、核心资源三类互动。先在测试房用机械的脉冲与背身接应验证电脑二选一。正式开放前按每核六张验证四轮领取与两张生效。

### 机械脉冲的时序提案

> 放热开始时，从你脚下发出一圈脉冲。此后每秒在你当前的位置再发一圈，直到热量耗尽。

- 借用 [投掷 A002](resources/builds/BuildThrow_A_002.tres) 的扩散波前、同房检查、命中去重与表现。原卡按每个乱码块独立随机起始，机械另设一个本体计时。每波锁定当时脚下的位置，移动只改变下一波的起点。建议用原卡第一档半径 400 和每敌每波 10 伤害做对照组，扩散用时 0.45 秒。数值均为试验起点。
- 只在一次新的有效放热开始时立即发第一波，含「爆发推力」触发的自动释放。以 [机械核心](scripts/builds/buildcore/MachineCoreEffect.cs) 的 `ReleaseStarted` 为入口，`IsBuffActive` 且热量大于零时续发。`IsReleasing` 只覆盖释放冷却。同段重按不补首波、不重置节拍、不叠计时。归零当帧不新发，已发波只在原房完成。离房、换核、死亡或卸载清理旧波与监听。
- 无修饰时每秒耗热 33。初始 0、20、66、100 点热量，按理想连续时间和零点不发的规则，分别应有 0、1、2、4 波。满热时在第 0、1、2、3 秒发射。若首波延迟一秒，20 点热量释放将完全没有反馈。需用不同帧率复核整秒边界。
- 「缓速放热」「死亡余温」可以延长时间，「热能闪避」可以提前结束。禁止脉冲命中本身通过「战斗升温」和「热流循环」给自己回热。当前机械回热监听不区分伤害来源，只沿用范围伤害标签不足以阻断循环。保留正常击杀归属和其他技能自己的合法反馈。
- [热流冲击](scripts/builds/machine/MachineHeatFlowImpactEffect.cs) 检查目标最近一次受伤时间。先比较只带它、只带脉冲、两者同时带时的命中日志。如果新卡挤掉原有接触伤害，应单独评估各自的触发间隔。不要给所有技能统一改伤害规则。

## 其他楼层如何分配房间

占格、房间实例和可领奖次数分开计算。一个 2×1 关卡占两格，玩家只进一间房。下表的主路格数包含入口和出口，基础占格包含普通布局的首尾，另计后续扩展与隐藏房。

| 楼层 | 网格 | 基础占格 | 主路 | 主路外 | 玩法约束 |
| --- | --- | ---: | ---: | --- | --- |
| [B 大堂北区现版](resources/stages/grid_floor_b.tres) | 3×3 自由 | 9 | 3 | 6 格 | 不留随机空格，不能追加隐藏房。现有竖向大房放不下，治疗和商店没有设置配额 |
| [C 餐厅北区](resources/stages/grid_floor_c.tres) | 5×5 自由 | 10～13 | 9 | 1～4 格 | 分支可串联并增加普通通道。合并已有格形成大房。[治疗、商店](resources/stages/stage_2a.tres)各恰好一间，可能在分支 |
| [D 办公北区](resources/stages/grid_floor_d.tres) | 5×5 主干与分支 | 10～13 | 7 | 3～6 间直连支路房 | 分支不串联，大房向空格扩展。部分战斗、治疗房区分主支。[治疗、商店](resources/stages/stage_3a.tres)各 0～1 间 |
| [E 客房区预览](scenes/tests/Stage_E_test.tscn) | 11×5 主干与分支 | 21 | 12 | 9 间直连支路房 | 固定种子 4959，展示主干走廊与支路套房。18 间普通内容和 1 间隐藏房。首尾仅补地面，暂未接入正式路线 |

B、C、D 均配置横竖大房各 50% 尝试、各至多一间。C 的主路更长，路外内容相对少。D 的主路短两格，让玩家更常在继续前进与探索侧室之间选择。E 主要展示整套素材和房间分区。餐厅、办公区的其他线性路线、固定工厂和独立隐藏楼层不走这一套追加逻辑。

### 同种子装配比较

使用 4959～4990 共 32 个种子。普通内容统计战斗、挑战、商店、治疗，排除首尾和隐藏房。主路场景数包括首尾。B 的四个候选都用 5×5、5 格主路，未修改房型配额。大房可以使实际场景数小于占格数。

| 配置 | 基础留空 | 主路场景均值 | 普通内容范围与均值 | 主路外房间均值 | 隐藏房次数 | 传送 / 隔断 | 含竖向挑战房 |
| --- | --- | ---: | --- | ---: | ---: | ---: | ---: |
| B 现版 | 0 | 3.00 | 6～7，平均 6.47 | 5.47 | 0/32 | 0 / 0 | 0/32 |
| C 现版 | 12～15 | 8.09 | 6～11，平均 8.75 | 2.66 | 32/32 | 17 / 15 | 17/32 |
| D 现版 | 12～15 | 6.53 | 7～11，平均 9.31 | 4.78 | 32/32 | 16 / 16 | 17/32 |
| B 自由，固定 9 格 | 16 | 4.69 | 5～7，平均 6.19 | 3.50 | 32/32 | 17 / 15 | 9/32 |
| B 直连分支，基础 9 格 | 16 | 4.78 | 6～7，平均 6.78 | 4.00 | 32/32 | 17 / 15 | 17/32 |
| B 自由，基础 9～11 格 | 14～16 | 4.84 | 6～9，平均 7.13 | 4.28 | 32/32 | 17 / 15 | 15/32 |
| B 自由，基础 10～13 格 | 12～15 | 4.72 | 6～11，平均 8.50 | 5.78 | 32/32 | 17 / 15 | 17/32 |

### B 层选定方案

**5×5 自由布局，5 格主路，4～6 个分支占格，另加 1 间隐藏房。** 配置使用 `LayoutMode = Free`、`Columns = Rows = 5`、`MainRouteRoomCount = 5`、`RandomBlockedMin = 14`、`RandomBlockedMax = 16`，沿用横竖大房样板与当前 B 层房型规则。25 格扣掉 14～16 个基础留空，得到 9～11 格。主路五格只能沿中行直行，分支可以串联或互通。隐藏房占掉一个预留格，最后还剩 13～15 个空格。

这条路线让首层保持最短主路，同时给探索留一些变化。实测 32 个种子中，主路实际 4～5 个场景，主路外 3～6 间，普通内容平均 7.13 间。17 次用传送入口，15 次用可破坏隔断。现版无法排入的 [B 竖向挑战](scenes/newlevels/B_challenge_04.tscn) 出现了 15 次。

需要留意补给波动。当前 B 没有 C、D 的全层配额。入选配置的 32 次里，8 次没有商店，9 次有至少两间商店，12 次没有治疗房，10 次有至少两间治疗房。这轮保留现有规则，试玩时记录首层清房耗时、补给与黑卡到手的先后顺序，再判断是否需要新增配额。

### 怎样保证每个正式网格层恰好一间

现有 [入口策略](resources/stages/hidden_room_TypeA.tres) 的 `MaxRooms = 1` 是上限。[隐藏房规划](scripts/scenes/GridFloorHiddenRooms.cs) 只用剩余随机空格，还要求有合法隔断或成对传送锚点。当前候选不足可以少建并告警。仅调留空不能从规则上确保必出。

建议让正式楼层明确声明最少 1、最多 1，测试和其他配置保持原来的可选策略。在规划阶段先找合格位置，候选不足时在预览前有限重试，静态缺少房型或入口配置时报告明确失败原因。只接受含一间隐藏房和一条合法连接的方案。没有合格方案时走现有失败流程，不覆盖普通房、挪动家具或临时造门。沿用统一目录，隐藏场景进加载清单，不进电梯预览。实现时同步更新 [楼层规范第 7 节](HOTEL_FLOOR_SYSTEM.md)。

### 运行抽样和局限

沿用本地既有 Godot Mono 4.5.1 调试程序集，使用独立临时用户目录，无窗口运行，候选配置只更改内存副本。正式 [房型回归](scripts/tests/GridRoomRulesProbe.cs) 的 16 项检查通过，覆盖 C、D 各 32 个种子的房型规则、预览和加载清单等。另对 7 种配置各装配 32 次，最后装配一次 E 预览，225 次均取得房间结果。按生成器的隐藏房数量和实际挂载的隐藏房场景交叉核对，结果吻合。

日志含资源 UID 回退、无窗口着色器报错，连续切场期间另有一次 Dialogic 气泡引用已释放实例，退出时报告一项资源仍在使用。以上结果只用于核对布局和房间数量。未逐一操控角色穿门或传送，未测界面表现、战斗手感、性能或黑卡强度。样本全成功也无法替代生成器的必出约束。

## 为什么保留原有代价卡

| 比较项 | 借用外核招牌能力 | 强力加负面并迁走旧卡 |
| --- | --- | --- |
| 玩家获得的选择 | 同一核心可选走位、时机或空间控制。用一次就能看出改变 | 已有核心资源取舍，需额外规定何种惩罚才配黑卡。挑到原来常见的效果时探索惊喜小 |
| 内容改动 | 三核各设计 6 张，18 张新卡，保留现有 60 张 | 按下表迁 9 张，仍要重做 9 张补位。若每核也要 6 张黑卡，还缺机械 4 张、投掷 5 张。原卡升阶和同族互换也要处理 |
| 性能 | 范围检测、诱饵和残影可能增加开销，优先做按事件触发、有数量上限的效果 | 纯属性调整开销低。但双体投影、多人引敌、攻频提升仍有原本的运行开销 |
| 回归成本 | 集中测宿主触发、二次伤害、数量上限与卸载 | 额外重测原卡池概率、流派成型、层数、互斥、价格和原卡相关测试 |

只对比一张数值牌时，强力加负面更快。若要求全量搬迁、补位并保持相同黑卡规模，按下面 9 张估算，两条路线都要构思 18 张新卡，迁移方案还需处理 9 张旧卡。这个数量只用于比较内容规模，每张制作成本不同。

### 若改走代价路线，哪些牌会离开

以下是两档口径的试算。前 7 张含明确的承伤、容量、恢复时间或额外耗电代价。最后 2 张是成对的节奏选择。如果把降低某个指标也算惩罚，还要继续审查下一段的卡。补位仅用于评估代价路线，当前不安排替换。

| 原卡 | 代价 | 同品质补位构思 |
| --- | --- | --- |
| 机械 A007 高速导热 · 紫 | 移动产热加快，减容 30% / 50%，自然降温加快 | 蓄热接力 · 从奔跑转为攻击的首次命中保留惯性产热一小段时间 |
| 机械 A010 异常超频 · 金 | 每溢出一点热量，承伤增加 2% | 二段点火 · 满热释放结束时储存一次短放热，不能再次储存 |
| 投掷 A006 数据升级 · 紫 | 升到二、三级后，充能恢复时间增加 35% / 70% | 压实 · 每隔数次生成一块高阶乱码块，保留高阶块与转盾的配合 |
| 投影 A005 诱饵投影 · 紫 | 外放投影受击扣电 4%，全组间隔 0.5 秒 | 挑衅信号 · 部署时短暂引敌一次，按组冷却 |
| 投影 B006 多重映射 · 金 | 双体时持续耗电与过载费增加 20% | 复写末击 · 玩家投影完整打完一套后再演一次末击 |
| 投影 C006 同型增援 · 金 | 双体时持续耗电与过载费增加 20% | 复写招式 · 首次成功打出招牌攻击后追加一次弱化版本，不复制治疗 |
| 投影 C007 极限执行 · 金 | 攻击动作速度提高 50%，攻击间隔与招式冷却减半，持续耗电增加 40% | 战术复位 · 活动敌人投影击杀后缩短下一招冷却，不重置支援治疗 |
| 投影 A001 节能模式 · 蓝 | 省电同时回电变慢 | 待机节流 · 投影未进入攻击时小幅节电 |
| 投影 A002 快充模式 · 蓝 | 回电加快同时耗电加快 | 余电回收 · 主动收回后短时加快回电，重复操作不叠加 |

这 9 张合计 2 蓝、3 紫、4 金。投影会失去 4 张金卡中的 3 张，其中敌人投影的两张金卡全部移走。机械的史诗单卡权重为 5，投掷和投影为 10。补位还需匹配分支、单卡权重、层数与取代关系。

**还需区分的取舍**。机械减容与快速放热改节奏，燃烧效率把增伤集中在前半段，热能闪避用热量抵扣闪避，延迟损伤改变承伤时间。投掷轻量化与重量化改变射程、持物和伤害，转盾消耗物件。投影残留会推迟回电，巨大投影也扩大外放受击面，附身时不能引敌或换位。这些代价是否值得迁移取决于玩法目的，不能只筛负数。

### 资源与效果脚本的差异

在 Godot 内读取实际注册池，按 [效果实例化入口](scripts/core/effects/EffectSpawnConfig.cs) 创建并释放所有专用卡效果。60 个不同卡牌 ID 全部实例化成功，三核各 10 蓝、6 紫、4 金。检查参数时发现两个资源键在效果根节点上没有对应属性，分别为死亡余温的 `TierValues` 和进程分叉的 `SplitCounts`。下列玩法影响由代码推断，尚未实战复验。

- [高速导热](scripts/builds/machine/MachineHighSpeedConductionEffect.cs) 的增益写入移动产热，卡面写所有热量积累。不能据此假定命中回热也翻倍。
- [死亡余温](scripts/builds/machine/MachineDeathEmberEffect.cs) 的时长字段是 `DurationValues`，[卡牌](resources/builds/BuildMachine_B_003.tres) 填的是 `TierValues`，默认值刚好同为 1、2、3。它用加法修饰降低耗热，配快速放热时仍可能继续消耗。
- [进程分叉](scripts/builds/throw/ThrowSplitterEffect.cs) 按当前层直接决定副本数量，第一层增加一枚，第二层增加两枚。[卡面用的数量数组](resources/builds/BuildThrow_A_008.tres) 与当前结果相符。只改数组会改变文案，不会改变实际枚数。
- [轻量化](scripts/builds/throw/ThrowTierShiftEffect.cs) 将降档系数设为负数，[撞击计算](scripts/items/ItemDefinition.cs) 又乘带符号的档差。按二档降一档推算，固定项为 +10，与文案的 −10 相反。需用同一物件、同一目标实测后再认定。
- [冲击投放](scripts/builds/throw/ThrowImpactDeploymentEffect.cs) 允许波及物件，但显式关闭对攻击者自身的伤害。[对象撤回](resources/builds/BuildThrow_B_006.tres) 写了两档耐久，常规选牌上限沿用默认一层。以上均未在本轮改动。

## 接入现状与边界

**选核**。[卧室](scenes/levels/A_begin.tscn) 的 [CoreParcel](scripts/builds/buildcore/CoreParcel.cs) 从注册池取外观，玩家接近落地核心并交互后，通过 [BuildSelectionManager.EquipCore](scripts/managers/BuildSelectionManager.cs) 装配。当前入口没有红色核心卡三选一。[红卡背景](scenes/ui/components/BuildCard.tscn) 与 [Core 分类](scripts/systems/RunRecord.cs) 仍在，记录列表没有专门用红色标核心。旧文档中开局选 Waiter 的流程不再适用。

**抽牌**。[管理器场景](scenes/managers/BuildSelectionManager.tscn) 的正式核心为 Machine、Replica、Throw，每核 10 蓝、6 紫、4 金。共 60 张专用卡，另有 12 张在池 Normal。无核仍可正常抽通用升级。Waiter 未注册且 [不可装备](resources/builds/buildcore/WaiterCore.tres)，A001～A003 与 B001～B003 只有占位描述，未配置卡牌效果。

**建议的职责分配**

1. 一张黑卡只登记一次，保留统一的效果查询、持有历史、换场恢复和出击记录。黑卡单独筛选，宿主类别决定能否拿，来源卡决定展示和抽取分组。例如机械脉冲归 Machine，来源是 BuildThrow_A_002。不要放开机械的 Throw 白名单，也不要把原投掷卡直接装到玩家身上。
2. 复用 [选牌服务](scripts/managers/BuildSelectionRewards.cs) 的占用与提交校验，黑卡由电脑应用展示。普通候选明确限定蓝紫金，黑卡候选只读当前宿主并排除已收集卡。现有逻辑仅排除 Core，未配置的品质倍率默认为 1。只增加一个 Black 枚举会漏进普通抽取。额外检查刷新、预约、剔除、保底、体验和普通奖励。
3. 随机升阶、单卡替换、全部替换的可用性检查和执行都要跳过黑卡。如果只在抽取时排除，全部替换仍会要求给黑卡找同品质替代，导致整项服务不可用。黑卡也不能因原卡的同族取代而消失。[同族规则](scripts/systems/BuildEffectDefinition.cs) 读取首个效果场景路径，复用波形和判伤即可，分开触发和卡牌身份。
4. [出击记录](scripts/systems/RunRecord.cs) 用整数保存稀有度。新增 Black 时追加在 Core 之后，保留旧值 0～3。选牌、已持有列表、浅色记录页面分别检查黑底对比度和来源提示。黑卡名称下可写「投掷来源 · 机械专用」。
5. [构筑管理器](scripts/managers/BuildSelectionManager.cs) 维护本局黑卡的领取历史与生效位。备用卡不挂效果，换装只对增减的卡应用或移除效果。重复确认同一组合不重复注册监听、补发入手奖励或刷新冷却。提交失败保留原组合。[现有记录](scripts/systems/BuildPickRecord.cs) 的非生效项在 [构筑列表](scripts/ui/BuildCardList.cs) 标为「已替换」，黑卡需要区分「生效」与「备用」。换核暂停不适用的卡，切回只恢复原组合一次，开新局清空。
6. 电脑只管理交互会话。本局按楼层记录候选快照与领取结果，同层重新装配沿用记录。开门、破墙、传送、地图破解及场景入树都不抽牌。确认时复查来源实例、同房、距离、玩家、当前核心和本局状态，拒绝过期提交。领卡或固定补偿成功才标记已领，换装不写领取次数。关闭、中断和卸载依照 [奖励事务](REWARD_SYSTEM.md) 释放本次占用。已领后仍可在电脑调整。
7. [楼层生成器](scripts/scenes/GridFloorGenerator.cs) 负责符合楼层要求的房间和入口，沿用统一目录。专用电脑随隐藏房内容挂载，实际装配时绑定所属房间，无须在生成器内增加选卡流程。

## 实施验收顺序

1. **先验证楼层**。用正式 B、C、D 的多种种子生成，分别覆盖两种入口、不同尺寸来源房、锚点受阻和无合法候选。验证选定方案与实际装配一致，保留家具和锚点，预览不提前揭示隐藏房。再验证普通横版、独立隐藏楼层和 E 预览保持原规则。
2. **再跑通一房一奖**。用机械核心分别从两种入口进入，靠近电脑、打开应用、查看两张候选、关机再开、确认领取、关机放热、离房重进、普通升级。候选不因重开改变，领取一次后仍能配置，升级三选一不出现黑卡。空手玩家仅发一次固定补偿。验证最小化、逐级返回、重复交互、死亡、卸载、角色恢复控制及镜头归位。住宅电脑、选档和结算页保持原样。
3. **核对四轮和服务隔离**。三核各跑四次二选一，覆盖连选同源三次、交替选、漏房和备用卡排除。第三、四张入备用，换上后可换回。取消、重复应用及换装失败均保留原生效效果。检查预约、排除、保底、刷新、体验、随机升阶、单换与全换，复核普通卡的反向取代和跨场景恢复。新局重置，换回原核时不能增加第二份效果或监听。
4. **最后测组合**。机械对照短放热和延长放热，投掷检查分叉、撤回、穿透、清场，投影检查单体、双体、附身、残留、断电、反复部署。比较同种子同场景下的命中次数、伤害归属、敌人目标、帧耗时及卸载后残留。

## 逐卡对照

每行从一张原卡出发，分别看另外两核。「★」表示入选上方 18 张候选。其余列出可替代方向或暂缓理由。卡名链接到原卡资源，短编号链接到实际效果脚本。

### 投掷提供的效果

| 编号 | 原卡 | 当前作用 | 借给机械 | 借给投影 |
| --- | --- | --- | --- | --- |
| [A001](scripts/builds/throw/ThrowStackExpandEffect.cs) | [堆栈扩容](resources/builds/BuildThrow_A_001.tres) · 蓝 | 增加乱码块充能格数 | 与扩容核心同质，拆成多段放热会重写核心 | 额外存一次部署与共享电池冲突 |
| [A002](scripts/builds/throw/ThrowPulseBurstEffect.cs) | [脉冲扩散](resources/builds/BuildThrow_A_002.tres) · 蓝 | 每个在场乱码块独立向外发出脉冲 | ★ 放热起手和其后每秒从本体当前位置发一波，热尽停发 | 活动主投影周期发波，双体与残留不额外发波 |
| [A003](scripts/builds/throw/ThrowLinkObstacleEffect.cs) | [节点串联](resources/builds/BuildThrow_A_003.tres) · 蓝 | 块间连线伤害并减速穿线敌人 | ★ 放热起点与本体拉线，穿线敌人减速，拉开才有效 | ★ 本体与主投影连线减速穿线敌人，附身时连至附身起点 |
| [A004](scripts/builds/throw/ThrowImpactDeploymentEffect.cs) | [冲击投放](resources/builds/BuildThrow_A_004.tres) · 蓝 | 乱码块销毁时范围爆炸并击退 | 热量耗尽时向周围击退一次，与已有范围卡相近 | ★ 主动收回时在主投影处震退敌人，断电与残留散去不触发 |
| [A005](scripts/builds/throw/ThrowHitRecoveryEffect.cs) | [即时回收](resources/builds/BuildThrow_A_005.tres) · 蓝 | 造成伤害会缩短当前充能时间 | 战斗升温已有同类收益 | 手动充电已有同类收益 |
| [A006](scripts/builds/throw/ThrowSpawnUpgradeEffect.cs) | [数据升级](resources/builds/BuildThrow_A_006.tres) · 紫 | 乱码块升档，充能恢复变慢 | 增加释放强度并延长冷却，缺少投掷特征 | 强化部署换更长回充，与已有耗电取舍相近 |
| [A007](scripts/builds/throw/ThrowCopyNearbyEffect.cs) | [复制粘贴](resources/builds/BuildThrow_A_007.tres) · 紫 | 生成时复制近旁高亮家具 | 没有造物动作，需另造实体，不移植 | 扫描家具会挤占敌人样本和长按输入 |
| [A008](scripts/builds/throw/ThrowSplitterEffect.cs) | [进程分叉](resources/builds/BuildThrow_A_008.tres) · 紫 | 一次投掷分裂为多枚散射件 | 放热首击向两侧追加扇形碎片，排除碎片再分裂 | ★ 每组首次有效攻击向两侧散射碎片，只出一组 |
| [A009](scripts/builds/throw/ThrowShieldTransformEffect.cs) | [对象转型](resources/builds/BuildThrow_A_009.tres) · 金 | 持有乱码块时将它转换成按次数抵挡的护盾 | ★ 满热释放获得一次短时格挡，已有护盾时不覆盖 | 主动收回时剩余电量达标可换盾，限制反复开关 |
| [A010](scripts/builds/throw/ThrowAimPositionEffect.cs) | [坐标寻址](resources/builds/BuildThrow_A_010.tres) · 金 | 瞄准指定位置生成乱码块 | 定位放热起点会改变现有即时释放操作 | 部署本就可以指定位置 |
| [B001](scripts/builds/throw/ThrowTierShiftEffect.cs) | [轻量化](resources/builds/BuildThrow_B_001.tres) · 蓝 | 轻量化降档，减伤文案与计算符号有冲突 | 没有投掷档位，先核对原卡伤害 | 没有投掷档位，不改投影体型 |
| [B002](scripts/builds/throw/ThrowTierShiftEffect.cs) | [重量化](resources/builds/BuildThrow_B_002.tres) · 蓝 | 升档提高伤害，距离与持物手感跟随档位 | 没有物件档位，保留原核 | 与巨大投影相近，体型与碰撞成本高 |
| [B003](scripts/builds/throw/ThrowCarrySlowReliefEffect.cs) | [负载减免](resources/builds/BuildThrow_B_003.tres) · 蓝 | 减轻持有投掷物的移速惩罚 | 没有放热移动惩罚，不移植 | 部署不要求持物，不移植 |
| [B004](scripts/builds/throw/ThrowChargeEffect.cs) | [投掷预载](resources/builds/BuildThrow_B_004.tres) · 蓝 | 按住投掷蓄力，增加伤害、距离与击退 | 长按蓄力和立即放热输入竞争 | 与长按扫描和召唤冲突 |
| [B005](scripts/builds/throw/ThrowProcessLockEffect.cs) | [进程锁定](resources/builds/BuildThrow_B_005.tres) · 蓝 | 持物时霸体并减伤 | 和齿轮关节、异常超频的状态写入重叠 | 投影在场时短时抗打断，须与诱饵分工 |
| [B006](scripts/builds/throw/ThrowRecallEffect.cs) | [对象撤回](resources/builds/BuildThrow_B_006.tres) · 紫 | 原件落地后可再拾取，有投掷次数上限 | 热尽落下余热供回收，需要新增拾取物 | 收回时掉落电池碎片，存在开关刷取风险 |
| [B007](scripts/builds/throw/ThrowGlitchPrecipitationEffect.cs) | [故障析出](resources/builds/BuildThrow_B_007.tres) · 紫 | 一次性道具销毁时有概率生成乱码块 | 热尽留下可投物，须引入实体管理 | 投影退场掉实体，反复部署可刷取 |
| [B008](scripts/builds/throw/ThrowPassThroughEffect.cs) | [延迟销毁](resources/builds/BuildThrow_B_008.tres) · 紫 | 投掷物穿透敌人，落点销毁 | 放热首击向后排贯穿，和近战多目标重叠 | 仅给远程样本穿透，近战形态无收益 |
| [B009](scripts/builds/throw/ThrowRemoteGrabEffect.cs) | [隔空抓取](resources/builds/BuildThrow_B_009.tres) · 金 | 远程瞄准抓取物品 | 放热间隔空抓物与输入焦点争用 | 隔着投影拾物会牵涉房间、背包和物品权限 |
| [B010](scripts/builds/throw/ThrowChainResponseEffect.cs) | [连锁响应](resources/builds/BuildThrow_B_010.tres) · 金 | 销毁时借用快捷栏投掷武器效果 | 热尽触发投掷武器，空背包无收益 | 收回时触发武器，依赖装备且容易重复触发 |

### 机械提供的效果

| 编号 | 原卡 | 当前作用 | 借给投掷 | 借给投影 |
| --- | --- | --- | --- | --- |
| [A001](scripts/builds/machine/MachineAttackHeatEffect.cs) | [战斗升温](resources/builds/BuildMachine_A_001.tres) · 蓝 | 命中产热，当前按热量点数结算 | 与即时回收重复，留给原核 | 手动充电已覆盖离场命中回电 |
| [A002](scripts/builds/machine/MachineModifyHeatCapEffect.cs) | [扩容核心](resources/builds/BuildMachine_A_002.tres) · 蓝 | 提高热量上限 | 与堆栈扩容重复 | 扩电只拉长出场时间，辨识度低 |
| [A003](scripts/builds/machine/MachineModifyHeatCapEffect.cs) | [减容核心](resources/builds/BuildMachine_A_003.tres) · 蓝 | 降低热量上限，更快满热，持续缩短 | 减格换快充，初始仅一格，易成空选 | 缩小电池换提前解锁，易与快充混淆 |
| [A004](scripts/builds/machine/MachineDecayDelayEffect.cs) | [降温延迟](resources/builds/BuildMachine_A_004.tres) · 蓝 | 停步后延迟自然降温 | 充能不会自然流失，无对应状态 | 电池不会在闲置时流失，无需移植 |
| [A005](scripts/builds/machine/MachineInertiaDriveEffect.cs) | [惯性驱动](resources/builds/BuildMachine_A_005.tres) · 蓝 | 同向移动逐渐提高产热，转向清零 | ★ 持乱码块同向助跑，下一投射程随路程增加，转身重计 | 本体连续同向跑动，为活动组减耗，折返失效 |
| [A006](scripts/builds/machine/MachineHeatRecoveryEffect.cs) | [热量回收](resources/builds/BuildMachine_A_006.tres) · 紫 | 未释放时自动回到低热保底线 | 空仓时首格加速恢复，和即时回收接近 | 断电后回到重启线更快，偏数值 |
| [A007](scripts/builds/machine/MachineHighSpeedConductionEffect.cs) | [高速导热](resources/builds/BuildMachine_A_007.tres) · 紫 | 移动产热加快，减容且自然降温更快 | 快充换减格，依赖已扩容，不宜首发 | 回电加快但持续更短，与快充模式重复 |
| [A008](scripts/builds/machine/MachineScorchingFeedbackEffect.cs) | [灼热反馈](resources/builds/BuildMachine_A_008.tres) · 紫 | 达到热量阈值后，命中可施加灼烧 | 满充生成的原件首次命中点燃一名敌人 | ★ 高电量时投影命中点燃目标，全组共用冷却 |
| [A009](scripts/builds/machine/MachineHeatFlowCycleEffect.cs) | [热流循环](resources/builds/BuildMachine_A_009.tres) · 金 | 释放期间也能获得热量 | 在场有块时仍会充能，无需移植 | 部署时由本体近战回少量电，限制每秒次数，防无限驻场 |
| [A010](scripts/builds/machine/MachineOverclockEffect.cs) | [异常超频](resources/builds/BuildMachine_A_010.tres) · 金 | 溢热加移速和攻速，承伤同时提高 | 满充等待可换强投，易诱导停战等待 | 低电冒险提速，与极限执行接近 |
| [B001](scripts/builds/machine/MachineModifyHeatDrainEffect.cs) | [快速放热](resources/builds/BuildMachine_B_001.tres) · 蓝 | 释放期耗热加快，原增伤窗口缩短 | 缺少持续释放状态，不移植 | 已有加速耗电的快充模式 |
| [B002](scripts/builds/machine/MachineModifyHeatDrainEffect.cs) | [缓速放热](resources/builds/BuildMachine_B_002.tres) · 蓝 | 释放期耗热减慢，增伤窗口延长 | 延长场上寿命需要额外计时，不移植 | 与节能模式和连打供能重复 |
| [B003](scripts/builds/machine/MachineDeathEmberEffect.cs) | [死亡余温](resources/builds/BuildMachine_B_003.tres) · 蓝 | 敌人死亡暂缓耗热，同时冻结产热 | 原件击杀后短时加快首格充能，限制连杀刷新 | ★ 活动投影击杀后暂停持续耗电，启动和受击照付 |
| [B004](scripts/builds/machine/MachineHeatFlowImpactEffect.cs) | [热流冲击](resources/builds/BuildMachine_B_004.tres) · 蓝 | 放热时跑动或闪避造成接触伤害 | 举块冲刺以家具撞敌，单次冲刺每敌一次 | 活动投影移动穿过敌人时擦伤，静止无效 |
| [B005](scripts/builds/machine/MachineBurstThrustEffect.cs) | [爆发推力](resources/builds/BuildMachine_B_005.tres) · 蓝 | 满热命中自动释放，首击增伤并击退 | ★ 最后一格充能生成的原件首次命中强推，撞墙追加一次冲击 | 部署后第一次有效攻击推开目标，双体共一次 |
| [B006](scripts/builds/machine/MachineThermalSunderEffect.cs) | [热能抽离](resources/builds/BuildMachine_B_006.tres) · 紫 | 满热释放时以玩家为圆心扩散火环 | ★ 满充生成的原件投出后在最终落点放灼烧环 | 满电部署在主投影落点生成火环，重开需冷却 |
| [B007](scripts/builds/machine/MachineBurnEfficiencyEffect.cs) | [燃烧效率](resources/builds/BuildMachine_B_007.tres) · 紫 | 释放增伤前高后低，末段降到零 | 生成后越快投出，首次撞击加成越大 | 敌人投影已有瞬间爆发，避免重复 |
| [B008](scripts/builds/machine/MachineHeatDashEffect.cs) | [热能闪避](resources/builds/BuildMachine_B_008.tres) · 紫 | 放热时可用热量支付闪避 | 缺少闪避次数时可花一格充能闪避，须防误扣 | ★ 活动投影期间，闪避次数耗尽可用电量闪避，扣后保留重启所需电量 |
| [B009](scripts/builds/machine/MachineGearJointEffect.cs) | [齿轮关节](resources/builds/BuildMachine_B_009.tres) · 金 | 释放期间获得霸体 | 进程锁定已含持物霸体，不重复 | 部署成功给本体短时抗打断，反复开关不刷新 |
| [B010](scripts/builds/machine/MachineDelayedDamageEffect.cs) | [延迟损伤](resources/builds/BuildMachine_B_010.tres) · 金 | 承伤延至放热结束合并结算 | 持物时暂缓受伤，放下与销毁结算复杂 | 收回时结清伤害，断电、换房与濒死结算风险高 |

### 投影提供的效果

| 编号 | 原卡 | 当前作用 | 借给机械 | 借给投掷 |
| --- | --- | --- | --- | --- |
| [A001](scripts/builds/replica/ReplicaEnergyEffect.cs) | [节能模式](resources/builds/BuildReplica_A_001.tres) · 蓝 | 节能同时减慢持续耗电与自然回电 | 缓速放热已提供续航，节奏重复 | 场上乱码块不持续耗电，缺少对应状态 |
| [A002](scripts/builds/replica/ReplicaEnergyEffect.cs) | [快充模式](resources/builds/BuildReplica_A_002.tres) · 蓝 | 快充同时加快持续耗电与自然回电 | 接近快速放热与高速导热 | 只能改恢复，缺少持续消耗端 |
| [A003](scripts/builds/replica/ReplicaRangeEffect.cs) | [广域投射](resources/builds/BuildReplica_A_003.tres) · 蓝 | 提高部署最远距离 | 放热以本人为中心，没有部署点 | 扩展定点生成距离需先有坐标寻址 |
| [A004](scripts/builds/replica/ReplicaChargeEffect.cs) | [手动充电](resources/builds/BuildReplica_A_004.tres) · 蓝 | 无投影时本体有效命中额外回电 | 与战斗升温重叠 | 与即时回收重叠 |
| [A005](scripts/builds/replica/ReplicaLureEffect.cs) | [诱饵投影](resources/builds/BuildReplica_A_005.tres) · 紫 | 外放投影吸引普通敌人，受击额外耗电 | 放热时留一个短时引敌残影，需要新增诱饵 | ★ 最近生成的静置乱码块短时吸引普通敌人，举起即解除 |
| [A006](scripts/builds/replica/ReplicaLingerEffect.cs) | [残留指令](resources/builds/BuildReplica_A_006.tres) · 紫 | 主动收回后投影仍可短暂作战 | ★ 热尽后，在放热期间最后一次近战出手处重演该击一次 | 命中位置稍后重放一次冲击，与多重映射择一 |
| [B001](scripts/builds/replica/ReplicaPincerEffect.cs) | [夹击](resources/builds/BuildReplica_B_001.tres) · 蓝 | 本体与分身同招命中同敌后短时免持续耗电 | 需要第二伤害源，首张可能无法触发 | 投中后本体追击同敌返一段充能，设冷却 |
| [B002](scripts/builds/replica/ReplicaRearEffect.cs) | [背身接应](resources/builds/BuildReplica_B_002.tres) · 蓝 | 正面落空时，分身可转向后方补位 | ★ 放热中正面挥空，背后残影反击近身敌人，本体不转身 | 投出时生成短时背后拦截，需独立近战判定 |
| [B003](scripts/builds/replica/ReplicaComboEffect.cs) | [连打供能](resources/builds/BuildReplica_B_003.tres) · 蓝 | 玩家投影连续命中可减少持续耗电 | 持续直击减缓耗热，和热流循环接近 | 连续投中加快充能，和即时回收接近 |
| [B004](scripts/builds/replica/ReplicaAttachEffect.cs) | [附身](resources/builds/BuildReplica_B_004.tres) · 紫 | 投影贴身追击，可主动选择附身 | ★ 放热时近战命中，由贴身残影延迟补一击，每招限一次 | 附身后同步投掷与多重映射重复 |
| [B005](scripts/builds/replica/ReplicaSwapEffect.cs) | [换位](resources/builds/BuildReplica_B_005.tres) · 紫 | 受击前与安全外放分身换位免伤 | 满热释放留锚点，受击回锚，安全检查成本高 | 与场上乱码块换位，涉及家具占地与落坑 |
| [B006](scripts/builds/replica/ReplicaMultiEffect.cs) | [多重映射](resources/builds/BuildReplica_B_006.tres) · 金 | 多一具玩家投影，双体更耗电 | 多重近战追击与附身方向重复 | ★ 原件投出后延迟重演一条虚影轨迹，只判伤，不生成物品 |
| [B007](scripts/builds/replica/ReplicaGiantEffect.cs) | [巨大投影](resources/builds/BuildReplica_B_007.tres) · 金 | 放大玩家投影和攻击范围，外放受击区也放大 | 放热首击生成一次大范围残影斩，武器适配较多 | 投掷时放大命中区，须同步轨迹预览 |
| [C001](scripts/builds/replica/ReplicaBurstEffect.cs) | [瞬间爆发](resources/builds/BuildReplica_C_001.tres) · 蓝 | 敌人投影登场增伤逐渐衰减 | 与燃烧效率高度重合 | 刚生成的乱码块短时高伤，鼓励即投 |
| [C002](scripts/builds/replica/ReplicaPursuitEffect.cs) | [跃迁追击](resources/builds/BuildReplica_C_002.tres) · 蓝 | 敌人投影追不上目标时择安全点跃迁 | 释放时瞬移追敌，改变玩家位置风险高 | 落空后自动追敌削弱瞄准意义 |
| [C003](scripts/builds/replica/ReplicaOptimizeEffect.cs) | [样本优化](resources/builds/BuildReplica_C_003.tres) · 蓝 | 扫描积累永久减耗，换型保留 | 按击杀永久提效，偏成长数值 | 按投中新家具种类降低充能时间，记账复杂 |
| [C004](scripts/builds/replica/ReplicaCalibrationEffect.cs) | [同型校准](resources/builds/BuildReplica_C_004.tres) · 紫 | 重复扫描同型号叠伤，换型清空 | 连续直击同种敌人提高后续放热伤害，反馈不直观 | ★ 连续用同型原件命中提高下次撞击伤害，换型或落空清零 |
| [C005](scripts/builds/replica/ReplicaSignatureEffect.cs) | [预载指令](resources/builds/BuildReplica_C_005.tres) · 紫 | 敌人投影优先使用合法招牌技 | 没有自动出招者，不接管玩家出招 | 没有招式表，易与连锁响应重复 |
| [C006](scripts/builds/replica/ReplicaReinforcementEffect.cs) | [同型增援](resources/builds/BuildReplica_C_006.tres) · 金 | 额外召唤同型投影，双体更耗电 | 没有样本与独立召唤位 | 双份实体可复制资源，与进程分叉重叠 |
| [C007](scripts/builds/replica/ReplicaOverdriveEffect.cs) | [极限执行](resources/builds/BuildReplica_C_007.tres) · 金 | 攻击动作速度提高 50%，攻击间隔及招式冷却减半，持续耗电增加 40% | 已有异常超频，且玩家攻击不走敌人冷却 | 缺少自主攻频，强行缩短投掷动作影响手感 |
