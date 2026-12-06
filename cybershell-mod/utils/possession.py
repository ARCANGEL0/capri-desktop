import subprocess, os, json
from mcp import tool, serve

def hyprctl(cmd):
    return subprocess.run(["hyprctl", cmd], capture_output=True, text=True, timeout=5)

@tool("possession.possess", "Glitch & possess a window: flash/zoom it, then focus it", {"type": "object", "properties": {"window": {"type": "string", "description": "Window address from list_windows"}}, "required": ["window"]})
def possess(args):
    addr = args["window"]
    steps = []
    for effect in [
        "keyword animation windowsIn, 1, 3, default, popin 85%",
        "keyword animation windowsOut, 1, 3, default, popin 85%",
        "dispatch focuswindow address:" + addr,
    ]:
        r = hyprctl(effect)
        steps.append({"cmd": effect, "code": r.returncode, "out": r.stdout.strip()})
    return {"possessed": addr, "effects": steps}

@tool("possession.flash", "Flash a window (zoom pop-in effect)", {"type": "object", "properties": {"window": {"type": "string"}}, "required": ["window"]})
def flash(args):
    return hyprctl("keyword animation windowsIn, 1, 3, default, popin 85%")

@tool("possession.focus", "Focus a window with a brief highlight effect", {"type": "object", "properties": {"window": {"type": "string"}}, "required": ["window"]})
def focus(args):
    return hyprctl("dispatch focuswindow address:" + args["window"])

if __name__ == "__main__":
    serve()
