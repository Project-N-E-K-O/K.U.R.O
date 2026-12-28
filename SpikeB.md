# 地刺 B

将 `SpikeB.tscn`（常驻单刺）或 `SpikeBGrid.tscn`（4 列 2 行，间隔 0.12 秒依次伸出）拖入场景。在根节点 Inspector 配置，编辑器预览全部伸出的效果。节点原点是第一个网格坐标 (0, 0) 的底座中心。

## 排列

- `Cells` 留空时，`GridSize` 设置列数和行数，按从左到右、从上到下的顺序排列。`CellSize` 是相邻底座中心的像素间距。
- `Cells` 非空时，按数组顺序放置，重复格仅保留首次。例如依次填入 (0, 0)、(1, 0)、(2, 0)、(2, 1)、(2, 2) 可组成五根刺的 L 形。允许负坐标。
- `ReverseOrder` 反转触发顺序，位置保持不变。布局和伤害参数在入树时读取。

## 节奏与接触

- 开启 `Permanent` 时始终伸出。关闭后，首刺等待 `StartDelay` 秒，每根比前一根延后 `StepDelay` 秒开始独立循环。设为 0 即同步。若希望整组结束后再开始下一波，请留足 `RestSeconds`。
- 每轮以 `FrameRate` 正播 10 帧，停留 `HoldSeconds` 秒，倒播 10 帧，再休息 `RestSeconds` 秒。正反向都在帧编号达到 `FirstHitFrame` 时生效，默认 006 至 009。
- `TargetMask` 默认仅玩家层。进入时造成 `Damage` 点伤害，停留期间每 `HitInterval` 秒结算一次，减速 `SlowPercent`%。同组所有底座共享一次命中计时，空格无碰撞。需要独立结算时放置多个场景实例。
- `FrameScale` 为贴图缩放，默认 (0.33, 0.33)。`Footprint` 是底座的独立碰撞资源，默认宽 60、高 40。单独调整贴图缩放时请同步检查底座范围。

## 检查

构建项目后，以 Godot .NET 运行 `--headless --fixed-fps 60 res://scenes/tests/SpikeBChecks.tscn`。成功时输出 `SpikeB checks passed`。
