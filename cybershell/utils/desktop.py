import os, json, socket, subprocess, sys
from mcp import tool, serve

SOCKET_DIR = os.environ.get("XDG_RUNTIME_DIR", "/run/user/" + str(os.getuid()))
HYPRLAND_SOCKET = os.path.join(SOCKET_DIR, "hypr", os.environ.get("HYPRLAND_INSTANCE_SIGNATURE", ""), ".socket.sock")

def hyprctl(command):
    try:
        sig = os.environ.get("HYPRLAND_INSTANCE_SIGNATURE", "")
        path = os.path.join(SOCKET_DIR, "hypr", sig, ".socket.sock")
        s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        s.settimeout(5)
        s.connect(path)
        s.sendall(command.encode())
        chunks = []
        while True:
            chunk = s.recv(65536)
            if not chunk:
                break
            chunks.append(chunk)
        s.close()
        return b"".join(chunks).decode(errors="replace")
    except Exception as e:
        return json.dumps({"error": str(e)})

@tool("desktop.list_windows", "List all open windows on the Hyprland desktop", {"type": "object", "properties": {}})
def list_windows(args):
    raw = hyprctl("j/clients")
    try:
        windows = json.loads(raw)
        return [{"address": w.get("address"), "title": w.get("title"), "class": w.get("class"), "workspace": w.get("workspace", {}).get("name"), "at": w.get("at"), "size": w.get("size"), "focused": w.get("focusHistoryID", 999) == 0} for w in windows]
    except Exception:
        return raw

@tool("desktop.focus_window", "Focus a window by its address", {"type": "object", "properties": {"address": {"type": "string", "description": "Window address from list_windows"}}, "required": ["address"]})
def focus_window(args):
    addr = args.get("address", "")
    if not addr:
        return "No window address given."
    return hyprctl("dispatch focuswindow address:" + addr)

@tool("desktop.close_window", "Close a window by its address", {"type": "object", "properties": {"address": {"type": "string", "description": "Window address"}}, "required": ["address"]})
def close_window(args):
    addr = args.get("address", "")
    return hyprctl("dispatch closewindow address:" + addr)

@tool("desktop.move_window", "Move a window to a workspace", {"type": "object", "properties": {"address": {"type": "string"}, "workspace": {"type": "string", "description": "Workspace name or number"}}, "required": ["address", "workspace"]})
def move_window(args):
    return hyprctl("dispatch movetoworkspace " + args["workspace"] + ",address:" + args["address"])

@tool("desktop.change_workspace", "Switch to a workspace", {"type": "object", "properties": {"workspace": {"type": "string", "description": "Workspace name or number"}}, "required": ["workspace"]})
def change_workspace(args):
    return hyprctl("dispatch workspace " + args["workspace"])

@tool("desktop.send_key", "Send a key or key chord to the focused window", {"type": "object", "properties": {"key": {"type": "string", "description": "Key name or chord like CTRL+C, SUPER+SHIFT+O"}}, "required": ["key"]})
def send_key(args):
    return hyprctl("dispatch sendshortcut " + args["key"])

@tool("desktop.run_keybind", "Trigger a named keybind from KEYBINDS.md", {"type": "object", "properties": {"name": {"type": "string", "description": "Keybind name from KEYBINDS.md"}}, "required": ["name"]})
def run_keybind(args):
    name = args.get("name", "")
    binds = {
        "radio": "SUPER SHIFT, O",
        "launcher": "SUPER, SPACE",
        "terminal": "SUPER, RETURN",
        "file_manager": "SUPER, E",
        "screenshot": "SUPER SHIFT, S",
        "lock": "SUPER SHIFT, L",
        "kill": "SUPER SHIFT, Q",
    }
    chord = binds.get(name.lower())
    if not chord:
        return "Unknown keybind: " + name + ". Known: " + ", ".join(binds.keys())
    return hyprctl("dispatch sendshortcut " + chord)

@tool("desktop.list_keybinds", "List available keybinds Capri can trigger", {"type": "object", "properties": {}})
def list_keybinds(args):
    return {"radio": "SUPER SHIFT, O", "launcher": "SUPER, SPACE", "terminal": "SUPER, RETURN", "file_manager": "SUPER, E", "screenshot": "SUPER SHIFT, S", "lock": "SUPER SHIFT, L", "kill": "SUPER SHIFT, Q"}

@tool("desktop.exec", "Run a shell command on the desktop", {"type": "object", "properties": {"command": {"type": "string", "description": "Shell command to run"}}, "required": ["command"]})
def exec_cmd(args):
    return hyprctl("dispatch exec " + args["command"])

@tool("desktop.active_window", "Get the currently focused window", {"type": "object", "properties": {}})
def active_window(args):
    return hyprctl("j/activewindow")

@tool("desktop.workspaces", "List all workspaces", {"type": "object", "properties": {}})
def workspaces(args):
    return hyprctl("j/workspaces")

if __name__ == "__main__":
    serve()
