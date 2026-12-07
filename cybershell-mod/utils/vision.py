import os, subprocess, time
from mcp import tool
import hypr

SHOTS = os.path.expanduser("~/Pictures/Capri")


@tool("screenshot", "Save a screenshot of the whole screen, one window (address, class or title) or a region \"x,y wxh\". Returns the PNG path.",
      {"type": "object", "properties": {"window": {"type": "string"}, "region": {"type": "string"}}})
def screenshot(args):
    os.makedirs(SHOTS, exist_ok=True)
    out = os.path.join(SHOTS, time.strftime("capri-%Y%m%d-%H%M%S.png"))
    argv = ["grim"]
    if args.get("window"):
        w = hypr.find_window(args["window"])
        argv += ["-g", "%d,%d %dx%d" % (w["at"][0], w["at"][1], w["size"][0], w["size"][1])]
    elif args.get("region"):
        argv += ["-g", args["region"]]
    r = subprocess.run(argv + [out], capture_output=True, text=True, timeout=20)
    if r.returncode != 0:
        raise RuntimeError(r.stderr.strip() or "grim failed")
    return out


@tool("record", "Start or stop recording the screen with the Cyberarch recorder.",
      {"type": "object", "properties": {"action": {"type": "string", "enum": ["toggle"]}}})
def record(args):
    return hypr.spawn(os.path.join(hypr.THEME, "scripts", "screenrecord"))
