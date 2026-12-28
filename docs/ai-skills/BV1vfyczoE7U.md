# AI 编程 Skills 学习笔记

[技术爬爬虾的原视频](https://www.bilibili.com/video/BV1vfyczoE7U/) · 20 分 42 秒 · [Matt Pocock 的 skills](https://github.com/mattpocock/skills) · [Lauren Tan 的 pstack](https://github.com/cursor/plugins/tree/main/pstack)

**先说清一个能观察的行为，写下怎样才算做对，再让 AI 动手。** 需求含糊时用提问和术语找出分歧，交付时用同一套操作复验。反复出错的地方，优先让程序自己发现。

本页根据 B 站章节、约每 5 秒一帧的公开预览及画面字幕整理，并核对了下方 14 份技能原文。未听取完整音轨。时间链接用于定位，K.U.R.O 练习为本文自拟。技能名链接指向源码，阅读和练习无需安装。

## 先看三个例子

- [01:30 需求设计](https://www.bilibili.com/video/BV1vfyczoE7U/?t=90)　作者想做一个能翻译并朗读 X 信息流的 Android 应用。让 AI 复述方案后，才发现它打算依靠无障碍服务滚动页面，双方得以提前讨论 WebView。**把目标和实现假设分开说**，能尽早发现“需求理解对了，技术路线还有分歧”。
- [06:17 把手感讲具体](https://www.bilibili.com/video/BV1vfyczoE7U/?t=377)　离开平台边缘后稍晚按跳跃仍能起跳，叫土狼时间（Coyote Time）。命中瞬间短暂停顿，叫打击停顿（Hit Stop）。前者要量输入时机，后者要检查停顿对象和恢复时机。把“手感更好”换成这两种描述，验收办法也随之明确。
- [11:02 验证先行](https://www.bilibili.com/video/BV1vfyczoE7U/?t=662)　离家提醒示例把规则写成两个相邻的测试点。假设门槛是离开家庭 Wi-Fi 满 20 秒，19 秒时不提醒，20 秒时提醒。另一个检查是保存清单、关闭应用、重开后确认条目仍在。前者检查规则边界，后者检查真实操作的结果。

## 遇到什么问题，选哪个 Skill

下表按视频的三个工作阶段归类。每次只选能解决当前问题的那一项。若只做学习练习，用本地草稿即可。原版 `to-spec` 和 `to-tickets` 可能向已配置的任务系统发布内容。

| 遇到的情况 | 技能原文 | 希望得到什么 |
| --- | --- | --- |
| 需求已说完，担心理解有偏差 | [in-your-own-words](https://github.com/cursor/plugins/blob/main/pstack/skills/in-your-own-words/SKILL.md) | 让 AI 用自己的话说出目标和要解决的问题，便于纠偏。 |
| 只有想法，关键选择还没定 | [grilling](https://github.com/mattpocock/skills/blob/main/skills/productivity/grilling/SKILL.md) | 先查已有资料，按依赖分轮提问，每题附推荐答案。视频中的 25 题只是一次演示。 |
| 说得出感受，叫不出名字 | [reframe](https://github.com/cursor/plugins/blob/main/pstack/skills/reframe/SKILL.md) | 找到能区分不同原因的专业术语，结合实例重写需求。 |
| 提示词只有“优化一下” | [sharpen](https://github.com/cursor/plugins/blob/main/pstack/skills/sharpen/SKILL.md) | 在原范围里补足原始材料、方法、工具和客观判据。 |
| 讨论很长，决定已定 | [to-spec](https://github.com/mattpocock/skills/blob/main/skills/engineering/to-spec/SKILL.md) | 将共识写成简明规格，交代问题、用户行为、边界和测试入口。 |
| 一次做不完 | [to-tickets](https://github.com/mattpocock/skills/blob/main/skills/engineering/to-tickets/SKILL.md) | 每项都能从操作演示到结果，写清依赖和验收条件。 |
| AI 改完后无法证明功能可用 | [create-verification-skill](https://github.com/cursor/plugins/blob/main/pstack/skills/create-verification-skill/SKILL.md) | 摸清项目启动、操作、取证和清理方法，做成可重复执行的项目技能。 |
| 新行为或缺陷需要回归测试 | [tdd](https://github.com/mattpocock/skills/blob/main/skills/engineering/tdd/SKILL.md) | 从独立需求推导预期，先确认测试因预期原因失败，再做最小改动使其通过。一次测一个行为。 |
| 切换会话或交给另一个助手 | [handoff](https://github.com/mattpocock/skills/blob/main/skills/productivity/handoff/SKILL.md) | 留下现状、证据、未决事项和下一步，已有规格直接给链接。 |
| 看不懂上一条回复 | [bro](https://github.com/cursor/plugins/blob/main/pstack/skills/bro/SKILL.md) | 让 AI 用简短、日常的语言重说一遍。 |
| [复盘时](https://www.bilibili.com/video/BV1vfyczoE7U/?t=967)发现同类错误反复出现 | [correct](https://github.com/cursor/plugins/blob/main/pstack/skills/correct/SKILL.md) | 依次考虑架构、类型、静态检查、测试、文档。用旧错误确认新检查确实有用。 |
| AI 总在找文件或反复试错 | [retro](https://github.com/mattpocock/skills/blob/main/skills/engineering/retro/SKILL.md) | 找出本次协作最费时的环节，提出能让下次更快定位和验证的改进。 |
| 给 AI 的规则越写越长 | [no-prose](https://github.com/cursor/plugins/blob/main/pstack/skills/no-prose/SKILL.md) | 先把可执行规则落实到检查里，再用同一任务盲测保留或移除说明的效果。 |
| 一个改动牵连许多模块 | [improve-codebase-architecture](https://github.com/mattpocock/skills/blob/main/skills/engineering/improve-codebase-architecture/SKILL.md) | 找出难理解、难测的接口，对照改造前后的调用方式，再选值得调整的部分。 |

## 在 K.U.R.O 里练一次

**练习问题**　P2 短按时指向机关 A，松开前 A 失效，旁边还有同类机关 B。玩家应看到什么？

[项目规则](../../P2_ARCHITECTURE.md)规定短按锁定按下时高亮的同房目标，失效就取消。关键是区分“松开前失效”和“已接令后目标消失”。[输入控制器](../../scripts/companions/P2CommandController.cs)负责记录按下时的目标并在松开时复核，[任务控制器](../../scripts/companions/P2TaskController.cs)负责接令校验与后续执行。

选两个同房的[点按机关](../../scripts/companions/CompanionInteractable2D.cs)（`Mode = Once`，每次指令触发一次，可重复下令），让光标同时落在两者的可选范围内，且离 A 更近。让 P2 在地面待命，每次操作前记录任务编号和两边的激活次数。这样，如果松开时错误地重新选目标，B 就有机会被选中。

| 操作 | 本次输入应产生的结果 |
| --- | --- |
| A、B 都有效，指向 A 正常短按 | 只有 A 执行一次。 |
| 指向 A 按下，下一帧禁用 A，在长按阈值前原地松开 | A、B 均不执行，任务编号不变，没有新增落点。 |
| 保持 A 禁用，在原处重新短按一次 | 这次 B 应执行一次，证实上一步 B 确实可选。 |

[现有 P2 测试](../../scripts/tests/P2TaskProbe.cs)里能看到正常短按、接令后删除目标、持有时撤销权限等检查。这些断言各自有用，却没有单独证明第二行的输入时序。上表是验收设计，未运行游戏，也未认定存在缺陷。

**可直接发给 Codex 的练习**

> 请阅读 `docs/ai-skills/verify-kuro-p2/SKILL.md`，只读检查 P2 短按时，若目标 A 在按下后、松开前被禁用，是否有测试能证明同一光标范围内的 B 不会代替 A 执行。按操作顺序列出现有断言能证明的事、还缺的证据和最小补测方案。不要运行游戏或改文件。

打开[项目验证 Skill 示例](verify-kuro-p2/SKILL.md)可以看到，描述负责说明何时使用，正文负责说明从哪里查、怎样操作、什么证据足够。这份示例保存在文档目录，未注册为自动调用的技能。
