"""N.E.K.O. entry points. Only the game UI can approve dispatch requests."""
from plugin.sdk.plugin import NekoPluginBase, Ok, lifecycle, llm_tool, neko_plugin, plugin_entry

from .client import KuroClient


@neko_plugin
class KuroCompanionPlugin(NekoPluginBase):
    def __init__(self, ctx):
        super().__init__(ctx)
        self.client = None

    @lifecycle(id="startup")
    async def startup(self, **_):
        config = await self.config.dump(timeout=5.0)
        port = config.get("kuro", {}).get("port", 48917) if isinstance(config, dict) else 48917
        # The startup loop is temporary. Open the socket only from the pairing entry.
        self.client = KuroClient(port)
        return Ok({"port": port, "status": "pairing_required"})

    @lifecycle(id="shutdown")
    async def shutdown(self, **_):
        if self.client is not None:
            await self.client.close()
        return Ok({"status": "closed"})

    @plugin_entry(
        id="kuro_pair", name="连接本机游戏",
        description="由玩家在插件管理界面输入游戏面板上的六位配对码。请勿发至聊天。",
        input_schema={"type": "object", "required": ["code"], "properties": {
            "code": {"type": "string", "pattern": "^[0-9]{6}$", "writeOnly": True}
        }},
    )
    async def kuro_pair(self, *, code=None, **_):
        return Ok(await self.client.pair(code))

    @llm_tool(
        name="kuro_observe",
        description="查看当前房间、Yui、机关、巡扫区与任务。坐标为房间局部 [x,y]。新任务只使用最近一次观察给出的 request_id。断线后先重新观察，再查旧任务状态。",
        parameters={"type": "object", "properties": {}},
    )
    async def kuro_observe(self, **_):
        observation = await self.client.observe()
        observation.pop("session", None)
        return observation

    @llm_tool(
        name="kuro_task",
        description="仅对新意图提议一次任务。自主闲逛限 autonomous + move_to。玩家明确派遣用 dispatch，需在游戏中批准。位置选 point，机关选观察中的 target 和对应动作。pending 是待批准，完成以 kuro_status 为准。不要自动重派。",
        parameters={"type": "object", "required": ["request_id", "intent", "action"], "properties": {
            "request_id": {"type": "string"},
            "intent": {"type": "string", "enum": ["autonomous", "dispatch"]},
            "action": {"type": "string", "enum": ["move_to", "hold_position", "interact", "hold_interact", "open_chest"]},
            "point": {"type": "array", "minItems": 2, "maxItems": 2, "items": {"type": "number"}},
            "target": {"type": "string"},
        }},
    )
    async def kuro_task(self, *, request_id=None, intent=None, action=None, point=None, target=None, **_):
        return await self.client.task(request_id, intent, action, point, target)

    @llm_tool(
        name="kuro_status", description="按原 request_id 查询任务。不要用新编号或新目标重复执行。",
        parameters={"type": "object", "required": ["request_id"], "properties": {"request_id": {"type": "string"}}},
    )
    async def kuro_status(self, *, request_id=None, **_):
        return await self.client.status(request_id)
