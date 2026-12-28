"""Run the same probe through the real SDK with an isolated host configuration."""
import logging
from pathlib import Path
import tomllib

import plugin.sdk.plugin as sdk
import kuro_companion


class Host:
    plugin_id = "kuro_companion"
    metadata = {}
    logger = logging.getLogger("kuro.sdk_test")
    bus = None
    config_path = Path(__file__).resolve().parent / plugin_id / "plugin.toml"

    def __init__(self, port):
        self.config = tomllib.loads(self.config_path.read_text(encoding="utf-8"))
        self.config["kuro"]["port"] = port

    async def get_own_effective_config(self, **kwargs):
        return self.config

    get_own_config = get_own_effective_config


class SdkClient:
    def __init__(self, port):
        host = Host(port)
        manifest = host.config["plugin"]
        module, name = manifest["entry"].split(":")
        cls = getattr(kuro_companion, name)
        if (module != "plugin.plugins." + host.plugin_id or manifest["id"] != host.plugin_id
                or not getattr(cls, sdk.NEKO_PLUGIN_TAG)):
            raise RuntimeError("invalid plugin manifest")
        self.plugin = cls(host)
        self.entries = self.plugin.collect_entries()
        self.port = port

    async def call(self, entry, **args):
        return await self.entries[entry].handler(**args)

    async def start(self):
        started = await self.call("startup")
        if (started.value["port"] != self.port or (await self.pair(""))["ok"]
                or (await self.call("__llm_tool__kuro_observe"))["reason"] != "pairing_required"):
            raise RuntimeError("invalid startup or pairing state")
        print("SDK registered", sorted(self.entries), flush=True)

    async def pair(self, code):
        return (await self.call("kuro_pair", code=code)).value

    async def observe(self):
        state = await self.call("__llm_tool__kuro_observe")
        if "session" in state:
            raise RuntimeError("model received private session")
        # Only the wire-level rejection tests need the private session.
        return {**state, "session": self.plugin.client._context["session"]} if state["ok"] else state

    async def task(self, request_id, intent, action, **kwargs):
        return await self.call("__llm_tool__kuro_task", request_id=request_id, intent=intent, action=action, **kwargs)

    async def status(self, request_id):
        return await self.call("__llm_tool__kuro_status", request_id=request_id)

    async def _exchange(self, frame):
        return await self.plugin.client._exchange(frame)

    async def disconnect(self):
        await self.plugin.client.disconnect()

    async def close(self):
        if (await self.call("shutdown")).value["status"] != "closed":
            raise RuntimeError("plugin shutdown failed")
        print("NEKO SDK COMPLETE", flush=True)
