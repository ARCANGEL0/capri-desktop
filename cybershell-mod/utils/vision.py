import subprocess, os, base64, tempfile, json
from mcp import tool, serve

def capture(target=None):
    out = tempfile.mktemp(suffix=".png")
    try:
        if target:
            r = subprocess.run(["hyprshot", "--output", out, "--manner", "window", "--target", target], capture_output=True, text=True, timeout=30)
        else:
            r = subprocess.run(["grim", "-t", "png", out], capture_output=True, text=True, timeout=30)
        if r.returncode != 0:
            return {"error": (r.stderr or r.stdout or "capture failed").strip()}
        with open(out, "rb") as f:
            data = f.read()
        return {"png": base64.b64encode(data).decode(), "size": len(data), "format": "png"}
    finally:
        try: os.remove(out)
        except OSError: pass

@tool("vision.screenshot", "Capture a screenshot of the whole screen or a window", {"type": "object", "properties": {"window": {"type": "string", "description": "Window address or title to capture; omitted captures whole screen"}}, "required": []})
def screenshot(args):
    return capture(args.get("window"))

@tool("vision.read_screen", "Capture the screen so her vision brain can read it", {"type": "object", "properties": {"window": {"type": "string"}}})
def read_screen(args):
    return capture(args.get("window"))

@tool("vision.describe_window", "Capture and describe what's in a window", {"type": "object", "properties": {"window": {"type": "string", "description": "Window address or title"}}, "required": ["window"]})
def describe_window(args):
    result = capture(args["window"])
    if "error" in result:
        return result
    return {"captured": True, "size": result["size"], "note": "The screen capture is ready for her vision brain to read. Use the image data to describe what's on screen."}

if __name__ == "__main__":
    serve()
