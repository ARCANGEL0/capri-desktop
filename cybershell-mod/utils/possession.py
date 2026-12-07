import time
from mcp import tool
import hypr


@tool("possess", "Glitch into a window: it shakes, flickers and takes focus, showing the user Capri is driving it.",
      {"type": "object", "properties": {"window": {"type": "string"}}, "required": ["window"]})
def possess(args):
    w = hypr.find_window(args["window"])
    target = "address:" + w["address"]
    floating = w.get("floating")
    hypr.dispatch("focus", {"window": target})
    if floating:
        for dx, dy in ((14, 0), (-28, 6), (20, -10), (-12, 8), (6, -4)):
            hypr.dispatch("window.move", {"x": dx, "y": dy, "relative": True, "window": target})
            time.sleep(0.04)
    else:
        for _ in range(3):
            hypr.request("dispatch hl.dsp.window.alter_zorder({mode = \"top\", window = \"" + target + "\"})")
            hypr.dispatch("window.float", {"action": "toggle", "window": target})
            time.sleep(0.06)
            hypr.dispatch("window.float", {"action": "toggle", "window": target})
            time.sleep(0.06)
    hypr.dispatch("focus", {"window": target})
    return "Possessed " + (w.get("title") or w.get("class"))
