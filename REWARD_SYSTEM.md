# 统一奖励资源与维护规范

更新日期：2026-12-09。本文规定已接入的共享奖励、来源投放、资格检查与奖励 CSV。钥匙经济和具体谜题仍未接入；未定平衡数值与已实现接口分别说明。第8节奖励说明气泡已接入，领取/放弃和共享奖励规则保持。

职责边界见 [HOTEL_FLOOR_SYSTEM.md](HOTEL_FLOOR_SYSTEM.md)，购买见 [SHOP_SYSTEM.md](SHOP_SYSTEM.md)，挑战结算见 [CHALLENGE_ROOM_SYSTEM.md](CHALLENGE_ROOM_SYSTEM.md)，导入导出见 [CSV_EXPORT_IMPORT_GUIDE.md](CSV_EXPORT_IMPORT_GUIDE.md)。

## 1. 当前结构与所有权

```text
resources/rewards/default_reward_catalog.tres        RewardCatalog，22份定义
└─ RewardId → RewardDefinition
   ├─ 名称、图标、说明模板与效果参数
   ├─ 只读 CanGrant 与实际 TryGrant
   └─ 构筑/钱包/背包仍委托原业务所有者

来源投放引用同一奖励
├─ DefaultShopCatalog → ShopOfferPool → ShopOfferDefinition
│  └─ 价格、库存、商品稀有度与出现权重
└─ challenge_chest_profile.tres → ChestRewardEntry
   └─ 普通/稀有档次、档内权重、不可用策略与可选兜底

世界领取
├─ RewardPickup：固定奖励、交互领取、选牌或放弃
└─ CurrencyRewardDefinition → CoinLootContent → 真实 Coin
```

- RewardCatalog 是 Resource，不是 Autoload；只管理资料与稳定 ID，不保存金币、已购库存、宝箱打开状态或挑战进度。它不替代 StageGeneratorManager.Catalog 的酒店房间目录。
- 商品和宝箱引用同一 RewardDefinition；售价、库存、宝箱概率与来源兜底不进入奖励本体。武器继续引用 ItemDefinition，不复制攻击、技能等属性。
- CurrencyRewardDefinition 描述金币金额范围，Resolve 时固定金额；宝箱仍逐枚生成1金币的真实 Coin，保留现有抛物线、烟雾与自动拾取。直接发放也走既有玩家 AddGold，不新增钱包。
- RewardRarity（奖励普通/稀有）与构筑保底目标品质分开。保底目标通过 BuildService 的 GuaranteeRare/GuaranteeEpic 表达；例如下一次 Rare 保底本身属于普通奖励。
- 配置资源只读复用；随机结果、锁定缓存、库存和领取状态属于运行实例。

## 2. 卡牌升级与来源策略

构筑服务仅面向蓝、紫、金卡。黑卡使用 [独立领取与装配接口](BLACK_CARD_DESIGN.md#第二阶段接口)，不参与升级选牌、刷新、保底、预约、剔除、体验、升阶或替换。全替换按普通永久卡检查资格并执行，保留黑卡及其槽位。只有黑卡时，随机升阶和两种替换均不可用。黑卡领取和普通选牌共用选择占用状态，黑卡不会消耗普通升级的额外候选或刷新次数。无核心时经同一领取机会确认固定金币补偿。

商店当前没有未满级卡不代表以后没有。商品生成时固定内容，不冻结未来购买资格；无目标时保留原商品并锁定购买，之后获得有效卡牌自动开放，不扣金币、不消费库存、不改发 Rare 保底。

BuildServiceRewardDefinition 已取消自动替代行为。Fallback 仅作为 Legacy (Unused) 序列化兼容字段保留，不执行；显示与资格检查不消费随机数。`Build_UpgradeRandom_Chest.tres` 的引用已迁移到共享 `Build_UpgradeRandom.tres`，重复资源已移除。

宝箱条目可配置 `UnavailablePolicy = Exclude / UseFallback`。UseFallback 的 Fallback 引用另一份共享奖励，只在抽取时主奖励不适用且兜底适用时使用，不递归执行奖励链。默认卡牌升级条目采用 Exclude，没有升级目标时在同档抽其他有效条目；不固定改发500经验。

| 时机 | 商店 | 宝箱 |
|---|---|---|
| 生成/打开 | 固定商品，不按玩家当前构筑、血量、容量或金币重抽 | 打开时确定档次，在该档的有效候选中抽取一次 |
| 靠近 | 显示说明与当前锁定原因；满足条件才显示购买按键 | 展示已经固定的奖励，不因反复靠近重抽 |
| 交易/领取 | 最新条件复查通过才扣款发奖 | 再次检查当前资格；暂时不满足时保留原奖励，不重新随机 |
| 放弃选牌 | 已付款及库存不恢复 | 消耗整次奖励机会 |

宝箱在其他选牌窗口占用时拒绝打开，不将临时占用转成免费换奖。已经确定的世界奖励不再根据来源兜底重抽。系统取消与主动放弃分开：前者保留同一奖励，后者消耗机会。

## 3. 宝箱概率与固定快照

正式配置：`resources/rewards/challenge_chest_profile.tres`。先抽普通/稀有档次，再按档内权重抽有效条目；添加、删除或过滤某档奖励不会改变档次概率。默认有15个条目，常见/稀有空池兜底分别引用金币10、金币10～20的共享定义，不跨档降级。

| 当前可编辑初始值 | 值 |
|---|---:|
| BaseRareChance | 0.30，即普通70%/稀有30% |
| RareBonusPerExtraObjective | 0.10，每多完成一项增加10个百分点 |
| RareBonusPerDifficultyTier | 0.02，每个显式难度档增加2个百分点 |
| MaximumRareChance | 1.00 |
| RarityMode | WithBonuses |

70/30基准由用户明确；10/2个百分点是本次可编辑初始平衡值，不是固定经济结论。首个完成目标使用基准，完成1/2/3项目标且 DifficultyTier=0 时稀有率为30%/40%/50%。

只改某个房间时，为该 RewardChest 指定独立的 ChestRewardProfile 资源路径与 ProfileId，Catalog 仍引用共享目录。PoolId 保持相同可继续维护同一套条目；只改该配置的概率，不复制奖励定义。单独固定100%稀有时选择 Fixed、BaseRareChance=1。直接修改默认共享配置会影响所有引用它的箱子。

- WithBonuses：基准 + 难度档加成 + 额外完成目标加成，最终限制在0和上限之间；普通概率取剩余部分。
- Fixed：只使用 BaseRareChance，不接受上述加成，0%与100%严格生效。
- 只改变稀有概率，不额外同时放大经验、金币数值或宝箱数量。负楼层编号不直接作为难度档。
- RewardChest 接收挑战完成数量及难度上下文，不自行查询楼层。打开后保存 SelectedReward；生成失败只重试相同内容和运动，不重新抽奖励。
- RewardProfile 非空时优先使用它。LootTable 只在 RewardProfile 为空时作为旧场景兼容入口；`resources/loot/ChallengeChestDrops.tres` 保留兼容及历史回归，不是第二份正式奖励配置。
- 选定档没有有效候选及有效同档兜底时明确拒绝打开，不无限重抽、不破坏固定100%稀有。

## 4. CSV 文件与字段

四张表已生成并接入维护工具，英文表头和可读枚举名，不用0/1/2表示类型。完整实际列名以各文件表头为准。

| 文件 | 一行表示 | 关键字段 |
|---|---|---|
| [rewards.csv](data/rewards.csv) | 一份共享奖励 | ResourcePath、RewardId、RewardKind、DisplayName、IconPath、DescriptionTemplate，以及 Service / ChoiceCount / ConsumableKind / Amount / MinimumAmount / MaximumAmount / PriceMultiplier / ItemPath / Quantity / CandidatePaths |
| [shop_offers.csv](data/shop_offers.csv) | 一个商品池中的投放条目 | ResourcePath、OfferId、PoolId、PoolCount、AllowDuplicates、RewardId、RewardRarity、BasePrice、Stock、SelectionWeight、展示覆盖 |
| [chest_rewards.csv](data/chest_rewards.csv) | 一个宝箱池中的奖励 | PoolId、EntryId、RewardId、RewardRarity、WeightWithinRarity、UnavailablePolicy、FallbackRewardId |
| [chest_profiles.csv](data/chest_profiles.csv) | 一份宝箱概率与表现配置 | ResourcePath、ProfileId、PoolId、RarityMode、普通/稀有百分数、加成/上限、同档兜底ID、表现与场景路径 |

- 支持 BuildService、BuildConsumable、Experience、Health、Currency、ShopCoupon、Item、RandomItem 八种 RewardKind。枚举区分大小写，例如 Common、Rare、Fixed、WithBonuses、UpgradeRandom。
- 同一 Shop PoolId 的 PoolCount/AllowDuplicates 必须一致；多个宝箱 Profile 可引用同一 PoolId，档内条目只维护一份，概率各自配置。
- 百分数列填写0～100的数字，不附加百分号。普通+稀有必须为100；CSV金额、效果次数、物品数量与世界实例数量不是同一概念。
- ID 为稳定引用键，显示名和行号不是身份。新奖励可用受支持的 RewardKind 与目录内 ResourcePath 创建；改ID需同步更新所有引用。
- 宝箱配置应放在奖励目录根层以参与导出。删除CSV中的投放行可移出该池，但不会自动删除磁盘资源文件；停用整份宝箱配置需先解绑场景引用并移除相应资源，避免它在下次目录扫描时重新导出。
- 名称和说明的空字符串表示清空；图标空值表示移除；对应类型的参数空值保留已有值或新资源默认值。无关类型的参数留空。`@embedded` 保留已有内嵌引用，不能用它凭空创建内嵌资源；候选路径列表用竖线分隔。
- 武器属性仍由 items.csv 管理，奖励表仅引用 ItemPath/CandidatePaths，不复制武器属性。暂时不可购买是运行状态，不导出为永久锁定字段。

## 5. 使用与事务规则

```powershell
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Export -Scope Rewards
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Validate -Scope Rewards
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Import -Scope Rewards
```

也可在 Godot 脚本编辑器运行 `scripts/tools/RunCsvEditor.gd`，选择操作及“奖励系统”范围。命令行与编辑器共用RunCsv.execute，仍由原RewardCatalogCsv处理四表；命令行隔离引擎用户目录。`All`导出/回写均包含全部九表，含房间目录；`Validate`目前只支持奖励。运行时继续读取 `.tres`，不在进入房间时解析 CSV。统一操作说明见[CSV指南](CSV_EXPORT_IMPORT_GUIDE.md)。

先保存 Inspector 改动 → 导出 → 外部编辑 → Validate → Import → 查看资源差异。尚未回写的 CSV 不可被重新导出覆盖。奖励四表先全部解析和验证，再暂存资源并提交；失败恢复原文件。批量旧物品/掉落导入不因此变为整个九表的原子事务。

检查内容包括唯一ID、规范化资源路径、外键、已知类型/枚举、有效数值/权重、概率合计、说明模板与来源配置；写回保留外部引用和既有资源 UID。奖励资源写入限于目录所在子树；商品写入限于商品目录子树。CSV支持中文、逗号、引号和多行说明，验证失败不部分写入奖励资源。

## 6. 验证与边界

专项入口为 `scripts/tests/RunChallengeChecks.ps1`，覆盖实际商店显示与交易、卡牌时机变化、只读随机序列、分档概率、固定0%/100%、CSV往返/UID/失败不写入、正式网格子类型规划与挑战清场结算。实际结果记录在挑战文档的验证节，不沿用旧版测试数量宣称新规则通过。

钥匙余额/品质/购买、具体谜题关卡和跨场景中途存档仍未接入；保留讨论方向，不隐含新增经济系统。现有特殊敌人必掉武器表保持不变。

## 7. 编辑器保存与奖励引用（2026-12-07）

已复现此前“手动补齐Reward引用，编辑器保存后再次丢失”的原因：ChestRewardProfile、ChestRewardEntry和RewardCatalog是Tool资源，而多数RewardDefinition派生类未声明Tool。真实编辑器加载一份包含15个正确引用的测试配置时，只有已声明Tool的2个金币奖励能被保留；其余13个被读成null，再次保存后写回空引用。只运行游戏模式测试无法覆盖这个过程。

- 统一RewardDefinition基类及全部派生数据类的`[Tool, GlobalClass]`声明。物品奖励所引用的ItemDefinition、属性条目、效果条目、耐久配置，以及掉落表现及其出生特效配置，同样声明Tool，避免在依赖链的下一层再次丢引用。这些是配置资源，不在编辑器自动发奖、生成特效或执行游戏流程；WorldItem行为、伤害与物品经济没有改动。
- 修复已损坏的challenge_chest_profile.tres，保留原有EntryId、档次、权重与概率参数；Reward仍引用共享目录，Presentation仍引用ChestDropPresentation。
- 新增资源类时，若它会被Tool配置通过强类型导出属性引用，应同步检查Tool声明及其嵌套数据依赖。Tool状态不能仅由基类或外层容器代替。参见[Godot编辑器脚本说明](https://docs.godotengine.org/en/stable/tutorials/plugins/running_code_in_the_editor.html)。
- ChestRewardEntry/ChestRewardProfile的校验会指出具体EntryId、缺失的Reward/场景引用或非法概率字段；RewardChest在实际开箱失败时附带节点路径与配置资源路径记录原因，不再把所有问题混成一句“概率或奖励池配置无效”。
- 涉及这些C#类型的修改后，应停止游戏并重启Godot，重新加载磁盘资源；已打开的旧编辑器实例可能仍持有空引用，不能继续用旧缓存覆盖修复后的配置。

编辑器检查入口：`scripts/tests/RunRewardEditorChecks.ps1`，或`RunChallengeChecks.ps1 -EditorResourcesOnly`。它使用独立APPDATA/LOCALAPPDATA并只保存`.godot/challenge-check`内副本，执行真实`--editor`加载、保存及常规重载，检查15个宝箱条目、22份共享定义、武器候选/物品数据及嵌套掉落特效。普通完整运行回归与编辑器检查分别报告。

本次编辑器保存前后均为15/15，72项数据断言完成，常规重载进程退出码0。但当前工程扫描Dialogic的旧图标UID时仍有Unrecognized UID诊断，编辑器关闭仍有RID泄漏诊断；严格编辑器包装脚本因此不报告全绿。首次采用IGNORE_DEEP重载还触发过自定义引擎数组销毁崩溃，现已改用常规重载，不把崩溃进程算作通过。本次未扩展修复插件或引擎；运行回归结果见挑战规范的本次记录。

运行验证：`RunChallengeChecks.ps1 -RewardsOnly`通过110项，`-ObjectivesOnly`通过219项，退出码均为0。完整模式仍执行正式网格规划，但本次在该阶段遭遇原生gchandle崩溃，没有宣称完整回归通过。

## 8. 世界奖励说明气泡（2026-12-09，已接入）

本次奖励GL专项118项、宝箱/气泡专项65项均正常退出；详细验证和无窗口原生释放问题见[挑战规范第19.10节](CHALLENGE_ROOM_SYSTEM.md)，不在本文另设一套UI验收结论。

共享显示与确认协议见[挑战规范第19节](CHALLENGE_ROOM_SYSTEM.md)，商店价格和购买规则仍见[商店规范](SHOP_SYSTEM.md)。本节不扩展奖励数据或CSV字段。

- 已落地RewardPickup采用OnFocus：靠近并聚焦时显示现有固定Reward的名称、说明与“领取”按钮，离开关闭；免费奖励不显示购买价。Coin保持自动拾取，普通武器/家具不在本次基础拾取改动范围。
- 内容继续读取共享RewardDefinition及其ItemDefinition适配信息，不新增气泡专属奖励资源、Timeline或另一份说明表，也不因反复查看/关闭重抽内容。
- 查看资格与领取资格分离：暂时无法领取仍可看说明，领取按钮禁用并显示原因；资格查询只读、状态变化合并刷新，确认时由TryClaim及原奖励服务再次复查。
- 打开/关闭说明不等于领取或放弃，不能预先生成随机选牌。真正确认领取后，选择型奖励继续进入原有选牌窗口；主动放弃消耗本次奖励，系统中断保留同一奖励，不重新抽类型。
- 世界说明关闭不负责取消正在进行的奖励选择，也不把范围离开当成系统回滚。领取/放弃成功后由RewardPickup消费并删除来源，气泡同步失效；飞行期间不展示可执行领取按钮。
