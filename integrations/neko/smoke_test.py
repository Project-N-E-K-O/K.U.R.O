"""Exercise the loopback protocol against the isolated Godot test scene."""
import argparse
import asyncio
from pathlib import Path
import re
import sys

# Load only the standalone transport, without importing the plugin SDK.
sys.path.insert(0, str(Path(__file__).resolve().parent / "kuro_companion"))
from client import KuroClient


def check(condition, label):
    if not condition:
        raise RuntimeError(label)
    print(f"PASS {label}", flush=True)


async def read_code(args):
    if args.code is not None:
        return args.code
    deadline = asyncio.get_running_loop().time() + 60
    while asyncio.get_running_loop().time() < deadline:
        try:
            code = args.pair_file.read_text(encoding="utf-8-sig").strip()
            if re.fullmatch("[0-9]{6}", code):
                return code
        except (OSError, UnicodeError):
            pass
        await asyncio.sleep(0.1)
    raise RuntimeError("pair file not ready in 60 seconds")


async def run(args):
    if args.sdk:
        from sdk_test import SdkClient
        client = SdkClient(args.port)
        await client.start()
    else:
        client = KuroClient(args.port)
    try:
        check((await client.pair(await read_code(args)))["ok"], "pair")
        state = await client.observe()
        check(state["ok"] and len(state["yui"]) == 2 and "hazards" in state, "observe")
        token = state["request_id"]
        context = {field: state[field] for field in ("session", "room", "version")}
        proposal = {"op": "kuro_task", **context, "id": token, "intent": "dispatch",
                    "action": "move_to", "point": state["yui"]}
        # Deliberately malformed wire requests exercise Godot's checks independently
        # of the restrictions in the high-level plugin client.
        for key, stale in (("session", "-"), ("room", "-"), ("version", -1)):
            reply = await client._exchange({**proposal, key: stale})
            check(not reply["ok"] and reply["reason"] == "stale_context", f"reject stale {key}")
        invalid = await client.task(token, "dispatch", "open_chest", target="missing")
        check(invalid["reason"] == "target_unavailable", "reject unobserved target")
        reply = await client.task(token, "dispatch", "move_to", point=state["yui"])
        check(reply.get("status") == "pending", "wait for game approval")
        duplicate = await client._exchange({**proposal, "confirmed": True})
        check(duplicate == reply, "duplicate cannot grant dispatch")
        check(await client.status(token) == reply, "query original status")
        await client.disconnect()
        check((await client.status(token)).get("reason") == "observe_required", "require fresh observation")
        await asyncio.sleep(0.2)
        current = await client.observe()
        check(current["ok"] and all(current[k] == v for k, v in context.items()), "reconnect and observe")
        cancelled = await client.status(token)
        check(cancelled.get("status") == "cancelled" and cancelled.get("reason") == "disconnected",
              "disconnect cancels pending approval")
        check(await client.task(token, "dispatch", "move_to", point=state["yui"]) == cancelled,
              "no automatic replay")
        if args.probe:
            point = current["hazards"]["spots"][0]["center"]
            blocked = await client.task(current["request_id"], "autonomous", "move_to", point=point)
            check(blocked.get("status") == "failed", "autonomous patrol entry blocked")
            fresh = await client.observe()
            move = fresh["request_id"]
            sent = await client.task(move, "dispatch", "move_to", point=point)
            check(sent.get("status") == "pending", "identical destination waits for local approval")
            for _ in range(100):
                progress = await client.status(move)
                if progress.get("status") in ("completed", "failed", "cancelled"):
                    break
                await asyncio.sleep(0.05)
            check(progress.get("status") == "completed", "approved task reaches destination")
            check((await client.observe())["hazards"]["alarm_seconds"] > 0, "observe active alarm")
        print("NEKO SOCKET COMPLETE")
    finally:
        await client.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=48917)
    parser.add_argument("--sdk", action="store_true", help="Run through the installed N.E.K.O. SDK handlers")
    parser.add_argument("--probe", action="store_true", help="Run the isolated scene's approval and movement checks")
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--code")
    group.add_argument("--pair-file", type=Path)
    try:
        asyncio.run(run(parser.parse_args()))
    except RuntimeError as exc:
        sys.exit(f"FAIL {exc}")
