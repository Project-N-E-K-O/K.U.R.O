# K.U.R.O. 同伴插件

## 本机配对

1. 在 N.E.K.O. 插件工作台添加本项目的 [kuro_companion](kuro_companion) 目录。若使用压缩包，先解压并选择直接包含 `plugin.toml`、`__init__.py` 和 `client.py` 的同名目录。插件依赖宿主的 Python 插件 SDK 和 `websockets`。手动启动插件。
2. 在 Godot 打开 [ChallengeRoomPreview.tscn](../../scenes/tests/ChallengeRoomPreview.tscn)，按 F6，在「红灯潜行」房型中点「连接 NEKO」。默认地址是 `ws://127.0.0.1:48917`。如需改端口，请同时修改场景中 `Socket` 节点的 `Port` 和 `plugin.toml` 中的 `[kuro].port`，随后重启插件。
3. 在插件管理界面调用“连接本机游戏”入口 `kuro_pair`，将游戏面板显示的六位数字填入字符串字段 `code`。请勿把配对码发到聊天中。插件只在内存中保留配对码，关闭监听或重启插件后需重新配对。
4. 点「巡扫范围」，先让外部 AI 自主前往橙色矩形内一点，再明确派遣到相同位置。自主闲逛应拒绝该点。派遣要在游戏内核对目的地并批准。只有接触实时红色光斑才会触警。等待批准时断线会取消该请求，已接令的任务仍由游戏执行。游戏内召回可中断任务。
5. 要测同房屏外代开，在顶部勾选「装备破解」。等待 `open_chest` 目标出现在观察结果中，再请求代开。实际发奖后才停机，取回完成后再报告任务结束。

重开红灯房或切换其组合会保留本机连接，清除旧请求和授权。请重新观察当前房间再下令。切换到其他房型会停止监听，返回红灯房后需重新配对。

## 模型可调用的工具

| 工具 | 用法 |
| --- | --- |
| `kuro_observe` | 读取房间、Yui、任务、机关与危险区。坐标均为当前房间局部的 `[x,y]`。每次观察提供一个新的 `request_id`。 |
| `kuro_task` | 使用最近观察给出的 `request_id`、`intent`、`action`。移动和驻守填 `point`，机关或宝箱填观察中的 `target` 编号。每个编号只提交一次，重发只查询结果。 |
| `kuro_status` | 用原 `request_id` 查询。断线后先重新观察，再查询原请求。换房或版本更新后原编号失效。 |

`autonomous` 仅能提出 `move_to`，由游戏检查避让路线。`dispatch` 可提议 `move_to`、`hold_position`、`interact`、`hold_interact` 或 `open_chest`。每次均需在游戏中批准。目标及操作须与观察一致。收到 `pending` 表示等待批准，`accepted` 表示接令，`moving` 和 `waiting` 表示仍在执行。以 `completed`、`cancelled` 或 `failed` 判断最终结果。

观察中的 `sample_ms` 是游戏取样时刻。`hazards.avoid` 给出巡扫区的四个角，`spots` 给出光斑圆心 `center`、两条半轴的端点 `axis_x`、`axis_y` 及路径端点 `start`、`end`。这些点均使用房间局部坐标。移动时由游戏根据最新状态复核路线和接触。

## 独立连接测试

退出占用同一端口的试玩实例。以下命令从项目根目录执行。第一条仅在测试 Python 缺少 `websockets` 时使用，依赖安装在项目缓存内。

```powershell
python -m pip install --target .godot/searchlight-check/deps websockets==15.0.1
.\scripts\tests\RunSearchlightChecks.ps1 -Rendered -Socket
```

脚本启动隔离的 Godot 测试场景，自动交给 Python 客户端一次本机配对码。它会检查迟到请求、重复提交、断开、重连与取消，再对同一光斑分别发起闲逛和派遣。只有隔离探针会模拟一次批准。通过时打印 `NEKO SOCKET COMPLETE`、`[Searchlight] COMPLETE` 和 `Godot exit 0`。这项检查使用插件的实际 Python 客户端与游戏进程。桌面宿主内的对话与模型选择工具须单独验证。

### 通过 SDK 重放

使用 Python 3.11 以上且可导入 `plugin.sdk.plugin` 及其依赖的环境，在项目根目录运行 `.\scripts\tests\RunSearchlightChecks.ps1 -Rendered -Sdk`。若 SDK 来自单独的源码目录，先将其父包所在目录及依赖目录加入当前终端的 `PYTHONPATH`。项目不附带第三方 SDK。

本次使用 SDK 0.1.0 验证。测试以隔离配置代替桌面宿主提供的配置，调用 SDK 注册的启动、配对、观察、任务、查询和停止入口。实际移动、批准与警报在 Godot 中执行。日志会额外打印 `SDK registered` 和 `NEKO SDK COMPLETE`。该方式不会向模型发送聊天消息。
