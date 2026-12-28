"""One serialized request/response stream to a running local K.U.R.O. game."""
from __future__ import annotations

import asyncio
from contextlib import suppress
import json
import logging
import math
import re
from uuid import uuid4

import websockets
from websockets.exceptions import WebSocketException


def failure(reason, **data):
    return {"ok": False, "reason": reason, **data}


class KuroClient:
    def __init__(self, port=48917):
        if type(port) is not int or not 1024 <= port <= 65535:
            raise ValueError("invalid local port")
        self._url = f"ws://127.0.0.1:{port}"
        self._lock = asyncio.Lock()
        self._ws = None
        self._code = None
        self._ticket = None
        self._context = None
        self._targets = set()
        self._orders = set()
        # The websockets debug logger can include the entire pairing frame.
        self._logger = logging.Logger("kuro.local", level=logging.CRITICAL + 1)

    async def _disconnect(self):
        self._ticket = None
        ws, self._ws = self._ws, None
        if ws:
            with suppress(OSError, WebSocketException, asyncio.TimeoutError):
                await ws.close()

    async def disconnect(self):
        """Retain the in-memory pairing for a future observe, never replay a task."""
        async with self._lock:
            await self._disconnect()

    async def close(self):
        async with self._lock:
            self._code = None
            self._context = None
            self._orders.clear()
            await self._disconnect()

    async def _exchange(self, message):
        if self._ws is None:
            return failure("observe_required")
        try:
            await asyncio.wait_for(self._ws.send(json.dumps(message, allow_nan=False)), 3)
            data = json.loads(await asyncio.wait_for(self._ws.recv(), 5))
            if isinstance(data, dict) and isinstance(data.get("ok"), bool):
                return data
        except asyncio.CancelledError:
            await self._disconnect()
            raise
        except (ValueError, OSError, WebSocketException, asyncio.TimeoutError):
            pass
        # The server may have acted before the response was lost. Discard this
        # stream so a late response cannot be consumed by a different call.
        await self._disconnect()
        return failure("connection_lost_observe_then_check_status")

    async def _connect(self, code):
        options = {"open_timeout": 3, "close_timeout": 1, "logger": self._logger}
        if int(websockets.__version__.split(".")[0]) >= 15:
            options["proxy"] = None
        try:
            self._ws = await websockets.connect(self._url, **options)
        except (OSError, WebSocketException, asyncio.TimeoutError):
            return failure("game_unavailable")
        reply = await self._exchange({"op": "pair", "code": code})
        if not reply["ok"]:
            await self._disconnect()
            self._code = None
            return failure("pairing_required")
        self._code = code
        return {"ok": True}

    async def pair(self, code):
        if not isinstance(code, str) or not re.fullmatch("[0-9]{6}", code):
            return failure("invalid_code_format")
        async with self._lock:
            await self._disconnect()
            self._code = None
            return await self._connect(code)

    async def observe(self):
        async with self._lock:
            self._ticket = None
            if not self._code:
                return failure("pairing_required")
            # The peer can close while the model is thinking. Only an explicit
            # read may establish a new connection. Never replay a lost command.
            if self._ws is not None:
                reply = await self._exchange({"op": "kuro_observe"})
            if self._ws is None:
                reply = await self._connect(self._code)
                if not reply["ok"]:
                    return reply
                reply = await self._exchange({"op": "kuro_observe"})
            if not reply["ok"]:
                return reply
            if not (isinstance(reply.get("session"), str) and isinstance(reply.get("room"), str)
                    and type(reply.get("version")) is int and isinstance(reply.get("targets"), list)):
                return failure("invalid_observation")
            context = {key: reply[key] for key in ("session", "room", "version")}
            if context != self._context:
                self._orders.clear()
            self._context = context
            self._targets = {(t["id"], t["action"]) for t in reply["targets"]
                             if isinstance(t, dict) and isinstance(t.get("id"), str)
                             and isinstance(t.get("action"), str)}
            order = reply.get("task")
            if isinstance(order, dict) and isinstance(order.get("id"), str) and order["id"]:
                self._orders.add(order["id"])
            if isinstance(reply.get("pending"), str) and reply["pending"]:
                self._orders.add(reply["pending"])
            self._ticket = uuid4().hex
            return {**reply, "request_id": self._ticket}

    async def _status(self, request_id):
        if self._ticket is None:
            return failure("observe_required")
        if not isinstance(request_id, str) or request_id not in self._orders:
            return failure("unknown_request")
        return await self._exchange({"op": "kuro_status", **self._context, "id": request_id})

    async def status(self, request_id):
        async with self._lock:
            return await self._status(request_id)

    async def task(self, request_id, intent, action, point=None, target=None):
        async with self._lock:
            if not isinstance(request_id, str) or self._ticket is None:
                return failure("observe_required")
            if request_id in self._orders:
                return await self._status(request_id)
            if request_id != self._ticket:
                return failure("stale_observation")
            if intent not in ("autonomous", "dispatch") or (intent == "autonomous" and action != "move_to"):
                return failure("invalid_intent")
            frame = {"op": "kuro_task", **self._context, "id": request_id, "intent": intent, "action": action}
            if action in ("move_to", "hold_position"):
                if (target is not None or not isinstance(point, list) or len(point) != 2
                        or not all(type(v) in (int, float) and -3.4e38 <= v <= 3.4e38 and math.isfinite(v)
                                   for v in point)):
                    return failure("invalid_point")
                frame["point"] = point
            elif (action in ("interact", "hold_interact", "open_chest") and point is None
                  and isinstance(target, str) and (target, action) in self._targets):
                frame["target"] = target
            else:
                return failure("target_unavailable")
            self._orders.add(request_id)
            reply = await self._exchange(frame)
            return {**reply, "id": request_id}
