# CSV 数据导出与导入指南

项目使用 CSV 批量查看和调整资源参数。参数类表格需要运行回写工具更新资源和场景。挑战文案表 `data/challenge_texts.csv` 是例外：它本身就是运行时源文件，保存后重新运行游戏即可生效，无需回写资源。

2026-12-11：入口统一为一个编辑器窗口和一个命令行入口。完整导出和完整回写均包含九张表。奖励字段与事务边界见 [REWARD_SYSTEM.md](REWARD_SYSTEM.md)。旧 loot.csv 仍只支持旧表结构，不能代替新宝箱维护表。

| 操作 | 入口 | 结果 |
|---|---|---|
| 编辑器操作 | 在 Godot 脚本编辑器运行 [RunCsvEditor.gd](scripts/tools/RunCsvEditor.gd) | 窗口选择“导出/回写/只校验奖励”和“全部/基础/房间/奖励”后执行，取消不改文件 |
| 命令行操作 | [RunCsv.ps1](scripts/tools/RunCsv.ps1) 启动 [RunCsv.gd](scripts/tools/RunCsv.gd) | 与编辑器共用execute调度；用Mode和Scope选择操作与范围 |
| 维护挑战文案 | 直接编辑 [challenge_texts.csv](data/challenge_texts.csv)，保存为UTF-8 CSV后重新运行游戏 | 名称、说明、HUD进度与失败提示共同读取；不属于九张参数导出表，不会被完整导出覆盖 |
| Godot 文件系统中的「重新导入」 | [csv-data-importer](addons/csv-data-importer/import_plugin.gd) 的 CSV Data 导入器 | 从 CSV 或 TSV 生成可读取的 CsvData 资源，源 .tres 和 .tscn 保持原值 |

## 导出

完整导出仍只生成九张参数表；不会生成或覆盖 `challenge_texts.csv`。文案列、占位符规则与检查入口统一见 [CHALLENGE_ROOM_SYSTEM.md 第23节](CHALLENGE_ROOM_SYSTEM.md)。

在项目根目录运行：

~~~powershell
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Export -Scope All
~~~

脚本默认查找项目上一级的Godot .NET编辑器，可用 `-GodotPath` 覆盖。本地VS Code的 **Ctrl+Shift+B** 任务指向此统一入口。

所选范围先生成 `.csv.tmp`，全部生成成功后由ExportCsv替换相应CSV，编辑器与命令行均能完成提交，不依赖PowerShell重命名，也不临时修改project.godot或插件列表。替换失败返回失败，已经成功替换的表可能已更新；多个文件的替换不构成跨文件原子事务。表格中尚未回写的修改应在重新导出前处理。

Scope：`Base`为物品/技能/旧掉落/角色四表，`Rooms`为房间目录一表，`Rewards`为奖励四表，`All`为全部九表。`Validate`目前仅支持`Rewards`，其他范围明确拒绝，不假装提供尚未实现的全局校验。

```powershell
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Export -Scope Rooms
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Validate -Scope Rewards
powershell -ExecutionPolicy Bypass -File scripts/tools/RunCsv.ps1 -Mode Import -Scope All
```

可用 `-DataDirectory res://.godot/csv-review` 指定表格目录；资源定位仍由原工具负责。PowerShell默认构建C#并隔离引擎用户目录，可用`-SkipBuild`复用刚完成的构建。直接调用引擎的格式为 `godot --headless --path PROJECT -s res://scripts/tools/RunCsv.gd -- --mode=export --scope=all --data-dir=res://data`。裸命令只显示帮助，不执行导出；未知模式、未知范围、重复参数或操作失败均返回非零退出码。

## 导入并回写源文件

1. 用最新导出表作为编辑起点。保留原表头，保存为 UTF-8、逗号分隔的 CSV。
2. 打开 scripts/tools/RunCsvEditor.gd，在 Godot 脚本编辑器的 **文件 → 运行** 执行，窗口选择“回写”和所需范围。
3. 查看输出面板。“全部”按技能、物品、掉落、角色、奖励、房间目录顺序处理，完成后检查相应 .tres 和 .tscn 的差异。

回写先检查所需基础表的表头/列数，奖励表与房间目录先调用各自校验；BOM表头可正常识别。遇到读取、资源加载、保存或校验失败会报告失败并停止后续模块。“全部”是顺序调度，不能保证跨模块回滚：保存阶段失败时，前面已经保存的资源可能已更新。奖励四表内部仍保留原来的事务回滚，房间目录保持整表校验后保存。

物品、技能和角色通过 file 列匹配文件名，掉落通过 table_file 和 entry_index 匹配。调整 ItemId 或 SkillId 时，对应的字符串字段也会被写回。

空单元格的处理取决于字段。物品和技能的普通字符串字段会写入空字符串，缺列时也如此。数值、布尔、数组等由对应的回写函数处理，空值通常跳过。角色列为空时保留场景原值。修改单个字段时，建议保留表内其他字段和值。

## 支持的表格和字段

| CSV | 源文件 | 回写定位 |
|---|---|---|
| data/items.csv | resources/items/*.tres | file，不带 .tres 的文件名 |
| data/skills.csv | resources/items/skills/*.tres | file，不带 .tres 的文件名 |
| data/loot.csv | resources/loot/*.tres | table_file，不带 .tres 的文件名。条目按从 1 开始的 entry_index 匹配 |
| data/characters.csv | scenes/actors/characters/*.tscn | file，不带 .tscn 的文件名 |
| data/hotel_room_catalog.csv | resources/stages/hotel_room_catalog.tres | ScenePath，接受 res:// 或 uid:// |
| data/rewards.csv | resources/rewards/default_reward_catalog.tres 及奖励定义 | ResourcePath、RewardId |
| data/shop_offers.csv | resources/shop/DefaultShopCatalog.tres 及商品定义 | ResourcePath、OfferId、PoolId |
| data/chest_rewards.csv | ChestRewardProfile 的共享池条目 | PoolId、EntryId、RewardId |
| data/chest_profiles.csv | resources/rewards/* 的宝箱配置 | ResourcePath、ProfileId、PoolId |

### 物品

- 基础字段包括 ItemId、DisplayName、Description、Category、Tags、MaxStackSize 与 attack_power。attack_power 更新已有 AttributeEntries 中匹配的属性条目。
- 投掷字段包括 IsThrowable、IsThrowWeapon、PreventDropDuringCooldown、SpawnEffectOnThrow、ThrowStartOffset、ThrowParabolicDuration、ThrowParabolicPeakHeight、ThrowHorizontalDistance、ThrowParabolicLandingYOffset、ThrowWeaponCooldown、UnpickedLifetime 和 ThrowTier。
- Tags 用竖线分隔，ThrowStartOffset 用「X|Y」表示。SkillRefs 导出关联技能文件名供查看，关联关系在 Godot Inspector 中编辑。

### 武器技能

- 基础字段包括 SkillId、DisplayName、SkillType、AnimationName、DamageMultiplier、CooldownSeconds、ShowHitboxDebug、Description、ActivationAction 和 AllowHoldContinuousAttack。SkillType 的 0 为 Passive，1 为 Active。
- Warmup、Active、Recovery 的 Duration 和 AnimationSpeed 列分别控制各阶段时长和播放速度。冲刺攻击另有带 Dash 前缀的阶段列，以及 DashAnimationName、DashDamageMultiplier、DashAttackSpeedSource、DashAttackFixedSpeed、DashAttackSpeedMultiplier 和 DashAttackDecayWindow。各字段的继承规则见 [WeaponSkillDefinition.cs](scripts/items/weapons/WeaponSkillDefinition.cs)。
- AttackFallImmunities 和 DashAttackFallImmunities 分别配置普通攻击和冲刺攻击的免坠落阶段。0 表示无，1 为 Warmup，2 为 Active，4 为 Recovery，可相加组合。导出缺省值为 0，导入缺列或空值时保留原值，填写 0 会清除配置。
- Effects、DashEffects 和攻击阶段特效条目在 Godot Inspector 中维护。

### 掉落表

- 本节现有工具按旧版表根 Entries/Item 字段读写，不遍历新版 Pools → Entries → Content。不能将 `data/loot.csv` 视为当前宝箱奖励、金币、分池权重或弹出运动的完整维护入口；Legacy Scatter 等字段也不控制新的抛物线表现。
- 同一个 table_file 可有多行。表级字段 SelectionMode、GlobalDropChance、MaxDrops、ScatterRadius 和 DefaultImpulse 使用该表第一行的值。SelectionMode 的 0 为 Sequential，1 为 PickOne。
- 每条掉落按 entry_index 回写 DropChance、MaxStacks、ImpulseStrength 和 ImpulseSpreadDegrees。item_file 用于查看掉落物引用，修改引用和增删条目在 Godot Inspector 中完成。

### 角色

当前处理场景根节点的 Speed、AttackDamage、AttackCooldown、MaxHealth 和 AiDescription。前三项以浮点形式回写。导出只读取 .tscn 根节点里显式配置的字段，空值表示该根节点没有对应配置。

## Godot 的 CSV Data 导入器

编辑器可将 CSV 或 TSV 导入为 [CsvData](addons/csv-data-importer/csv_data.gd)。在导入面板开启 Headers 后，records 的每行是按列名访问的字典。可按需要开启 Detect Numbers。代码通过原始 CSV 的 res:// 路径加载导入结果，例如：

~~~gdscript
var table := load("res://data/items.csv") as CsvData
for row in table.records:
	print(row["ItemId"])
~~~

## 酒店房间目录

每个 `RoomDefinition` 导出一行。横向和网格房间使用同一份目录，可按布局、楼层主题、房间类型和路线标签筛选。实际房间排列由 [StageConfig](scripts/systems/stage/StageConfig.cs) 和 [StageGeneratorManager](scripts/managers/StageGeneratorManager.cs) 决定。

| 列名 | 格式 |
|---|---|
| `ScenePath` | 已登记路径更新原房间；未登记但有效的场景路径新增房间。接受 `res://` 或 `uid://`，导出显示 `res://` 路径 |
| `FloorTheme` | 非空楼层主题，如 `C`、`F` 或 `HiddenA` |
| `RoomType` | 区分大小写的枚举名，如 `Begin`、`Combat`、`Challenge`、`End` 或 `BossCore` |
| `RouteTags` | 多个标签用竖线分隔，可留空清除标签。网格的 MainAndBranch 模式对普通内容识别 Main（主干）和 Branch（分支），未填写这两个位置标签或同时填写时两个位置都能使用 |
| `ElevatorPreviewName` | 电梯显示名，可留空清除自定义名称 |
| `ElevatorPreviewIcon` | 贴图资源路径，可留空移除图标。`@embedded` 保留该房间已有的内嵌图标 |
| `LayoutKind` | `Linear` 用于横向楼层，`Grid` 用于网格楼层。旧表缺列时已有房间保留布局，新房间默认 `Linear`，新增网格房必须填写 `Grid` |
| `ChallengeKind` | Challenge 房的 `Combat` / `Puzzle` 子类型。旧表缺列或空值时已有房间保留原值，新房间默认 `Combat`，其他房型导出为空 |

先保存 Inspector 里对目录的修改，再编辑 [房间 CSV](data/hotel_room_catalog.csv)，运行 `RunCsvEditor.gd` 选择“回写 → 房间目录”，或命令行 `-Mode Import -Scope Rooms`。可以调整 CSV 行顺序，也可以仅回写部分房间。CSV 中已登记路径更新资料，未登记路径创建 RoomDefinition，与已有房间一起按 CSV 行顺序写入同一个目录；CSV 未列出的旧房间保留在尾部，维持原相对顺序。仅调整行顺序也会保存；重复导入相同内容和顺序不写盘。已有定义继续复用，不因排序重建。空目录也可用 CSV 首次登记。删除房间、将已有定义更换为另一场景仍通过 Inspector 完成；修改 CSV 路径会新增登记，不会删除原路径。

回写前会将 `uid://` 和 `res://` 统一为同一场景身份。新增场景必须在项目内存在，扩展名为 `.tscn` / `.scn`，且可加载为可实例化的 PackedScene；不会执行场景逻辑或修改场景。检测到重复房间（包括 UID/路径别名）、无效场景、无效类型、无效布局或无法读取的图标时，保留原目录。新房间不能使用 `@embedded`，因为没有可保留的内嵌图标。整表验证通过后才保存，目录资源 UID 保持原值，重复导入不会追加同一路径。

例如登记已有的 B 类网格场景（保存为 UTF-8 CSV，保留八列表头）：

```csv
ScenePath,FloorTheme,RoomType,RouteTags,ElevatorPreviewName,ElevatorPreviewIcon,LayoutKind,ChallengeKind
res://scenes/newlevels/B_begin_01.tscn,B,Begin,,大堂入口,,Grid,
res://scenes/newlevels/B_combat_01.tscn,B,Combat,,大堂战斗房,,Grid,
```

上述两行可以单独导入，不必复制全部目录。外部文件可放回 `data/hotel_room_catalog.csv`，或通过 `RunCsv.ps1 -Mode Import -Scope Rooms -DataDirectory '外部目录绝对路径'` 读取该目录下同名 CSV。请勿在导入前重新导出覆盖尚未回写的表格。导入仅登记房间；网格几何、首尾连接、家具、敌人波次与隐藏入口仍由场景及现有生成器接口校验和维护。

## 奖励与投放四表

四表通过同一个 [RunCsv.ps1](scripts/tools/RunCsv.ps1) 的 `-Scope Rewards` 处理，Mode支持Export/Validate/Import；编辑器使用 [RunCsvEditor.gd](scripts/tools/RunCsvEditor.gd) 选择对应操作。“全部”同样包含四表，仍调用原RewardCatalogCsv，不复制奖励解析和提交逻辑。

实际字段、适用类型、空值语义和配置入口以 [REWARD_SYSTEM.md](REWARD_SYSTEM.md) 第4～5节为准，不在多处维护不同表结构。英文枚举名保持可读，普通/稀有百分数使用0～100的数字。

奖励四表先完成全量校验，再暂存并提交资源；失败回滚，保留已有外部引用和UID。可在专用命令中先用 Validate 检查，避免影响其他旧表；整套九表不是一个跨模块原子事务。武器属性仍属于 items.csv，商店临时锁定是运行状态，不能由CSV写成永久禁用。

## 内部结构与验证（2026-12-11）

核心脚本由八个收敛为六个：四个处理模块ExportCsv、ImportCsv、HotelRoomCatalogCsv、RewardCatalogCsv继续分别负责原有数据；两个入口为RunCsvEditor与RunCsv。编辑器窗口只收集操作/范围，并调用RunCsv.execute；命令行解析参数后调用同一方法。RunCsv.ps1仅负责构建、启动引擎、隔离用户目录和检查退出结果，不维护第二份表格清单，不处理CSV文件提交。旧的三个RunImport入口、奖励专用CLI和三个分散PowerShell启动脚本已移除；本地VS Code任务同步指向RunCsv.ps1。

`powershell -ExecutionPolicy Bypass -File scripts/tests/RunCsvChecks.ps1`通过32项隔离检查（16项调度、9项资源结果、7项窗口交互），进程退出码0。临时最小项目位于`.godot/csv-check/project-*`，复用本次编译程序集，测试不会回写正式资源。覆盖四种范围的精确表数、九表实际回写、BOM/中文、Speed=0.0、缺表/非法房间预检、不支持操作与重复参数的失败退出码、奖励校验不保存，以及挑战文案不被覆盖。窗口使用同一create_dialog在独立离屏图形视口验证取消、房间/全部导出及奖励校验，截图为临时项目内csv-window.png；此项不等同于完整编辑器启动/退出回归。

2026-12-11房间新增导入扩展后，同一入口通过62项隔离检查（17项调度、9项资源结果、7项窗口、29项房间导入），构建0错误、进程退出码0。新增覆盖混合更新/新增、B主题Grid字段、中文与带逗号文本、真实目录UID保留、重复导入不写盘、部分回写保留原房间、非法行不保存、UID/路径别名去重、Puzzle子类型、正常导出、空目录首次登记及旧表默认值；原场景字节保持不变。预期非法输入错误仅在专项进程中允许，其余引擎错误仍使测试失败。日志保留于`.godot/csv-check/project-04b6afcadc2640f4b3859d54ef9bcfd1`。未向正式目录导入新增房间。

同日将目录顺序改为跟随CSV后，同一入口通过72项隔离检查（17项调度、9项资源结果、7项窗口、39项房间导入），进程退出码0。增加新旧房间交错排序、仅排序的预检与保存、原定义额外元数据保留、排序后重复导入不写盘、部分表尾部相对顺序、导出顺序及空表不删房间。日志位于`.godot/csv-check/project-cca9aff31839409daf2ca1e4ce5d4fb3`。随后使用当前正式CSV执行`RunCsv.ps1 -Mode Import -Scope Rooms -SkipBuild`，63个房间的Rooms数组顺序已与CSV一致，全部RoomDefinition属性及目录UID保持原值，未修改源CSV或执行其他范围回写；回写前副本保留在`.godot/csv-order-review/`。

另外使用实际项目的新PowerShell入口完成全部九表临时导出（70物品、14技能、17旧掉落行、25角色、58房间、22奖励、10商品、15宝箱条目、1宝箱配置）、带空格输出路径的房间导出及奖励只读校验。未对正式资源执行批量回写。编译0错误、32条既有警告；未改动楼层生成、家具摆放和房间锚点。
