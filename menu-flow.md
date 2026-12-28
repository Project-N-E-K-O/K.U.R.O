# 菜单流程文档

## 当前住宅区电脑与暂停菜单

标题页进入 `DesktopMenu.tscn` 选择档案。进入住宅区或与 `homeTable` 交互时，`HomeComputerController` 使用同一个桌面场景。结算回家时以 `HomeDesktopPage.RunHistory` 直接进入记录。独立的 `MainMenu.tscn` 保留原入口逻辑，当前启动流程不经过它。

| 功能 | 入口与行为 |
|---|---|
| 记录 | `RunHistoryApp.tscn` 读取当前档案的结算记录，每页 20 条。打开时显示最近一次结算，恢复时保留原页、选择和滚动位置。 |
| 图鉴 | 有当前档案时只在住宅区电脑开放。怪物、NPC、武器各有 16 个编号占位，各页独立保留选择。 |
| 设置 | 电脑使用 `DesktopSettingsMenu.tscn`，暂停菜单和主菜单通过 `UIManager` 使用 `SettingsMenu.tscn`。两套场景都绑定 `SettingsMenu.cs`，重新显示时从 `GameSettingsManager` 读取同一份配置。改键需要单独确认，捕获中按 Esc 仅取消捕获。 |
| 邮箱 | 有当前档案时在住宅电脑和隐藏房电脑开放，共用信箱与已读状态。红点表示有未读信。打开后只显示列表，未读在前，已读在后，两组内按收信时间倒序排列。点击才标记已读。正文内按 Esc 返回列表，列表内按 Esc 关闭邮箱。 |
| 协议移植 | 仅隐藏房专用电脑开放。「提取」和「配置」共用一个窗口。最小化保留候选和未提交的选择，关闭时释放选牌会话。 |

`DesktopAppFrame.tscn` 提供记录、图鉴和邮箱的标题栏、最小化与关闭按钮。`DesktopMenu` 管理前景窗口、任务栏和焦点。最小化后可通过任务栏或原快捷方式恢复同一实例，切换到另一项任务时先收起当前窗口。设置打开时独占输入。关闭次级窗口返回桌面，在桌面按 Esc 才退出电脑。

### 隐藏房专用电脑

[BlackCardTable](scenes/environments/BlackCardTable.tscn) 继承住宅电脑。在桌面入树前由 `ConfigureDesktop` 调用 `UseBlackCardTerminal` 绑定实际电脑与玩家。「黑卡」是开发代号，玩家看到的应用名统一为「协议移植」。专用桌面保留蓝色壁纸和任务栏，左侧依次是「协议移植」「邮箱」「设置」。初始焦点落在「协议移植」的[节点汇流图标](assets/ui/menu/desktop_protocol.svg)上。电源键直接返回当前游戏。图鉴、出击记录、选档、回标题和退出游戏在这里不可用。普通桌面没有「协议移植」入口。

在「提取」页选定协议后按「确认提取」。本层用过机会后显示「本层已提取」。已装核心但候选池为空时显示「暂无可移植协议」，未装核心时可按「领取金币」。在「配置」页调整组合后按「应用配置」，当前生效的组合显示「已接入」。

「协议移植」复用[菜单主题](resources/ui/MenuTheme.tres)的标题和正文字体，以及[菜单素材](assets/ui/menu/)里的邮箱窗框、窗口按钮、分隔线、设置页签、插头和齿轮。窗框用九宫格保持标题栏和圆角的尺寸。[局部换色材质](shaders/ui/protocol_window.gdshader)只挂在 `Window/Frame` 和 `Window/FooterRule`，两者可分别调整标题栏、纸面和墨线颜色。按钮和页签的状态色由[窗口绘制脚本](scripts/ui/BlackCardAppDrawing.cs)控制，核心图标保留原色。

最小化「协议移植」后可打开邮箱，点击任务栏恢复原窗口。邮箱沿用当前档案的信件、未读提示和阅读记录，本阶段没有新增邮件资源或投递条件。设置仍独占输入。[应用场景](scenes/ui/windows/BlackCardApp.tscn) 的 `Appearance` 可选双路汇流（`Routing`，默认）、轨道（`Orbit`）和频谱（`Spectrum`）。提取规则、测试和预览命令见 [黑卡设计](BLACK_CARD_DESIGN.md#隐藏房电脑)。

### 桌面图标和控件

- `DesktopShortcut` 的普通、悬停、按下、焦点和禁用状态均为透明底。快捷方式只显示图标，名称写在 `tooltip_text` 与 `accessibility_name`，加载失败提示也使用后者。邮箱红点和任务栏文字独立显示。
- `resources/ui/MenuTheme.tres` 用九宫格贴图绘制按钮、下拉列表、输入框、面板和滑条。`assets/ui/menu/menu_controls.png` 是从 `window_button.png`、`taskbar_app.png`、`settings_controls.png`、`window_close.png` 和 `window_rule.png` 整理出的控件图集。更新图集时同步检查主题、记录卡片、邮箱纸面、显示页焦点框和 `DesktopKeyHint.tscn` 的区域及切片边距。显示页整行原画自带箭头，保留该行的空箭头覆盖。
- 两套设置的下拉列表通过弹窗接收 InputMap 的 `Return`，按 Esc 只收起当前列表，保留已选项。

暂停菜单提供继续游戏、设置、返回标题或放弃本局并回家、退出游戏。图鉴不在暂停菜单预加载。

### 编写和投递邮件

首封示例为 KURO 酒店的《入住许可》。新档案首次成功进入住宅时收到，旧档案下次进入住宅时补发。每个档案只收一次。阅读只更新已读状态，不会启动过场、解锁关卡或发放物品。

1. 在 Godot 中打开 [发件人示例](resources/mail/senders/kuro_hotel.tres)。同一发件人共用一份 `MailSender`。填写 `DisplayName`，`Portrait` 可拖入头像，留空时显示信封。
2. 复制 [入住许可](resources/mail/letters/check_in.tres) 并改名。将 `MailId` 换成新 ID，指定 `Sender`、`Subject`、`Body` 和 `DeliverOn`。`ImagePath` 可留空，配图仅在打开正文时加载，按比例缩放显示。建议使用横版约 14∶9 的图片。
3. 打开 [收件箱目录](resources/mail/inbox.tres)，把新邮件资源拖进 `Letters` 数组并保存。重启运行以重新加载目录。空白或重复 ID、缺少发件人姓名、标题或正文的条目会被忽略并输出警告。
4. 需要在剧情中的特定时刻送达时，选择 `Story` 并在对应的 `CutsceneSequence.Steps` 插入 [DeliverMailStep](CUTSCENE_SYSTEM_GUIDE.md#delivermailstep)。填写同一 `MailId`，放在切换场景之前。

| DeliverOn | 触发时机 |
|---|---|
| Home | 住宅区生成成功，尚未收到的信在这次进入住宅时送达 |
| RunFinished | 下一次整局结算，包括阵亡、放弃或通关，和结算记录一起保存 |
| RunCleared | 下一次整局通关结算 |
| Story | 执行指定投递步骤或调用 `SaveManager.Instance.DeliverStoryMail(id)` |

同一 ID 在一个档案内只会送达一次。选档预览、打开邮箱、阅读、重复触发都不会重新投递。事件类邮件不会扫描过往结算补发。`GameSaveData.Inbox` 按 ID 保存送达时间（UTC Unix 毫秒）和已读状态，界面显示本机时间。无需填写时间。发布后保留 ID 和目录项，修改文案或图像会同步反映到旧信。移出目录的信暂时隐藏，放回原 ID 可恢复。

用 `scripts/tests/RunDesktopWindowsChecks.ps1 -MailOnly` 在独立存档中检查住宅电脑收信、已读、最小化、写入失败、切档、过场跳过和结算。可加 `-SmallWindow` 检查 720p。

### 显示设置

电脑、暂停和主菜单共用 `GameSettingsManager.Display.cs`。显示模式和分辨率分别选择，立即应用。两套设置界面通过 `DisplaySettingsChanged` 更新选择。

| 显示模式 | 分辨率的作用 | 可选范围 |
|---|---|---|
| 窗口 | 调整带标题栏窗口的客户区 | 当前显示器工作区扣除标题栏及边框 |
| 无边框窗口 | 调整没有标题栏的窗口大小 | 当前显示器工作区，留出任务栏 |
| 全屏 | 窗口保持非独占全屏，调整内部渲染尺寸 | 当前显示器分辨率 |

提供 960×540、1280×720、1600×900、1920×1080、2304×1296、2560×1440、3200×1800 和 3840×2160 八档。切换模式时保留首选档位，超出可用空间时临时向下匹配。切回能容纳首选档位的模式时恢复。新配置默认窗口 1080p。`user://config/window_settings.cfg` 的 `[Window]` 存储 `Mode` 和 `ResolutionHeight`。仍可读旧 `Preset` 的 `window_720p`、`window_1080p` 和 `fullscreen_1080p`，下次保存时写为新字段。

逻辑画布保持 1920×1080。窗口使用 `CanvasItems`，全屏使用 `Viewport` 并同步调整渲染目标与画布比例。相机和输入沿用逻辑坐标。依赖着色器像素坐标的角色描边、前景遮挡和投影采用 `GameSettingsManager.GetRenderTransform`，避免把最后放大到显示器的比例再算进去。

### 启动和资源加载

- 标题页收到开始输入后才进入档案选择。`DesktopMenu.tscn` 通过 Inspector 配置设置、图鉴、记录、邮箱和协议移植的场景路径，首次打开时加载。「协议移植」关闭时释放实例，其他应用随桌面退出释放。选档和空闲桌面无需加载大窗框。改动资源路径时要同步更新 Inspector 属性，导出时需包含对应场景。
- `project.godot` 只注册一个 `EnemyStageWarmer`。首帧绘制后开始预热，酒店装配及房间加载期间继续遵守 `StageSession.BlocksEnemyWarmup`。在 Godot 配置文件中，行首的 `#` 仍可能成为自动加载节点名称的一部分。
- `ParticleEffectWarmer.tscn` 的 `ScenesToWarm` 只保留需要预热的 GPU 粒子场景。首帧后逐个渲染，每项占用两个绘制帧。配置数组直接持有资源，普通序列帧动画由使用方加载，避免生成舱等整套纹理在标题页常驻。
- 投掷销毁用的两种烟雾也由该队列预热。物品入场时不实例化整组 `OnThrowDestroy` 效果。表情炸弹和公文包在退树时可能补生成效果，即使隐藏也会触发。

运行 `scripts/tests/RunDesktopWindowsChecks.ps1` 验证预热、标题进入选档、窗口按需加载、住宅区交互、暂停菜单和独立主菜单。默认检查旧版窗口 1080p 配置，传 `-SmallWindow` 检查旧版 720p。独立存档、截图和日志默认写入系统临时目录下的 `Kuros-DesktopChecks`，也可用 `-OutputDir` 指定项目外已有目录。

单独验证桌面时传 `-UiOnly`，跳过预热与标题选档，继续检查窗口实际尺寸、快捷方式、关机确认、应用操作、下拉列表和键帽。该选项可配合 `-SmallWindow` 使用。

传 `-Fullscreen` 从旧全屏配置启动，在两套设置页切换三种模式和多个分辨率，核对实际窗口、画面尺寸、鼠标命中和保存值。排查主画面停住但任务栏缩略图仍更新时，还要检查切出和切回后显示器上的画面是否继续更新，单看视口截图无法判断桌面上的呈现状态。

## 历史流程 (v1)

```
启动游戏
  → MainMenu.tscn（主菜单）
    → 新游戏 → ModeSelectionMenu.tscn → 选模式 → BattleScene
    → 读取存档 → SaveSlotSelection.tscn → 选槽位 → BattleScene
    → 设置 → SettingsMenu
    → 退出
```

BattleMenu（局内暂停菜单）：恢复 / 设置 / 图鉴 / 保存 / 读取 / 返回主菜单 / 退出

---

## 历史流程 (v2)

```
启动游戏
  → SaveSlotSelection.tscn（3 槽位，选槽位）
    → 选空槽位 → 新游戏（剧情空、图鉴空）→ Stage 1
    → 选有数据槽位 → 继续游戏（剧情/图鉴/进度从盘恢复）→ MaxStageReached 对应场景
```

BattleMenu（局内暂停菜单）：**返回游戏 / 设置 / 图鉴 / 返回主菜单 / 退出游戏**

---

## 涉及场景

| 场景 | v1 | v2 |
|---|---|---|
| MainMenu.tscn | 启动首屏 | 暂不接入流程，保留场景 |
| ModeSelectionMenu.tscn | 模式选择（剧情/街机/无尽） | 暂不接入流程，保留场景 |
| SaveSlotSelection.tscn | 12 槽位 + Save/Load 双模式 | **3 槽位，去模式切换，启动首屏，每个槽位有删除按钮** |
| BattleMenu.tscn | 含保存/读取按钮 | **移除保存/读取** |

## 槽位选择逻辑

```
空槽位 → SaveManager.NewGame(slot) 写初始数据 → PerformSceneChange(Stage_home)
有数据 → SaveManager.SetCurrentGameData(LoadGame(slot)) → PerformSceneChange(MaxStageReached 对应场景)

### 删除存档

每个有数据的槽位卡片右下角有删除按钮，点击后二次确认，确认后调用 `SaveManager.DeleteSave(slot)` 并刷新卡片为空槽位状态。
```

## 槽位卡片显示内容

每个有数据的槽位卡片显示以下永久进度（数据驱动，新增字段不影响 UI 代码）：

| 显示项 | 字段 | 说明 |
|---|---|---|
| 游戏时间 | PlayTimeSeconds | 累计游玩时长 |
| 通关次数 | ClearCount | 通关结算次数 |
| 循环次数 | CycleCount | 累计游戏循环次数（死亡后重新开始计数） |

### 数据驱动实现

`SaveSlotData.GetDisplayRows()` 返回 `List<(label, value)>`，卡片 `UpdateDisplay()` 遍历列表动态生成 Label。新增显示项只需在 `GetDisplayRows()` 中加一行 `rows.Add(("标签", 值))`，不改卡片 UI 代码。
