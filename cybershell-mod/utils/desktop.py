import os, re, subprocess, time
from mcp import tool
import hypr

KEYBINDS = os.path.join(hypr.THEME, "config", "keybinds.lua")
NICKNAMES = {
    "radio": "hud.player", "music": "hud.player", "player": "hud.player", "volume": "hud.vol",
    "brightness": "hud.brt", "updates": "hud.aur", "wifi": "hud.wifi", "network": "hud.wifi",
    "bluetooth": "hud.bt", "power": "hud.pwr", "battery": "hud.bat", "weather": "hud.forecast",
    "system": "hud.sys", "keybinds": "hud.keys", "settings": "hud.settings", "hud": "hud.toggle",
    "notifications": "hud.notif", "record": "tool.rec", "screenrecord": "tool.rec", "terminal": "tool.term",
    "screenshot": "tool.shot", "overkill": "tool.kill", "kill": "tool.kill", "lock": "tool.lock",
    "clock": "hud.clock", "markets": "hud.markets", "terminal theme": "hud.termtheme",
}
PATTERN = re.compile(r'\{\s*id="([^"]+)",\s*label="([^"]+)".*?run=(sock|app)\("([^"]+)"\)')


def actions():
    found = {}
    try:
        text = open(KEYBINDS).read()
    except OSError:
        return found
    for ident, label, kind, arg in PATTERN.findall(text):
        found[ident] = {"label": label.strip(), "kind": kind, "arg": arg}
    return found


@tool("windows", "List every open window with its address, app class, title and workspace.")
def windows(args):
    return [hypr.brief(w) for w in hypr.clients()]


@tool("active_window", "Show the focused window and the current workspace.")
def active_window(args):
    return {"window": hypr.brief(hypr.query("activewindow") or {}), "workspace": hypr.query("activeworkspace").get("id")}


@tool("workspaces", "List workspaces with their window counts.")
def workspaces(args):
    return [{"id": w.get("id"), "windows": w.get("windows"), "monitor": w.get("monitor"), "last": w.get("lastwindowtitle")}
            for w in hypr.query("workspaces")]


@tool("focus", "Focus a window. window is an address, an app class or part of a title.",
      {"type": "object", "properties": {"window": {"type": "string"}}, "required": ["window"]})
def focus(args):
    w = hypr.find_window(args.get("window"))
    hypr.dispatch("focus", {"window": "address:" + w["address"]})
    return "Focused " + (w.get("title") or w.get("class") or w["address"])


@tool("close", "Close a window (address, class or title; empty means the focused one).",
      {"type": "object", "properties": {"window": {"type": "string"}}})
def close(args):
    w = hypr.find_window(args.get("window"))
    hypr.dispatch("window.close", {"window": "address:" + w["address"]})
    return "Closed " + (w.get("title") or w.get("class"))


@tool("go_workspace", "Switch the screen to workspace number 1-10.",
      {"type": "object", "properties": {"workspace": {"type": "integer"}}, "required": ["workspace"]})
def go_workspace(args):
    n = int(args["workspace"])
    script = os.path.join(hypr.THEME, "scripts", "ws")
    if os.access(script, os.X_OK):
        r = subprocess.run([script, "go", str(n)], capture_output=True, text=True, timeout=10)
        if r.returncode == 0:
            return "On workspace " + str(n)
    hypr.dispatch("focus", {"workspace": n})
    return "On workspace " + str(n)


@tool("move_window", "Move a window to workspace 1-10. follow true also switches there.",
      {"type": "object", "properties": {"window": {"type": "string"}, "workspace": {"type": "integer"}, "follow": {"type": "boolean"}},
       "required": ["workspace"]})
def move_window(args):
    w = hypr.find_window(args.get("window"))
    hypr.dispatch("window.move", {"workspace": int(args["workspace"]), "follow": bool(args.get("follow", False)), "window": "address:" + w["address"]})
    return "Moved " + (w.get("title") or w.get("class")) + " to workspace " + str(args["workspace"])


@tool("window_state", "Change a window: fullscreen, float, pin, or center.",
      {"type": "object", "properties": {"window": {"type": "string"}, "state": {"type": "string", "enum": ["fullscreen", "float", "pin", "center"]}},
       "required": ["state"]})
def window_state(args):
    w = hypr.find_window(args.get("window"))
    target = "address:" + w["address"]
    state = args["state"]
    if state == "fullscreen":
        hypr.dispatch("window.fullscreen", {"mode": "fullscreen", "window": target})
    elif state == "float":
        hypr.dispatch("window.float", {"action": "toggle", "window": target})
    elif state == "pin":
        hypr.dispatch("window.pin", {"window": target})
    else:
        hypr.dispatch("window.center", {"window": target})
    return state + " applied to " + (w.get("title") or w.get("class"))


@tool("launch", "Open an app or run a desktop command detached, like firefox, rio, nautilus or a shell line.",
      {"type": "object", "properties": {"command": {"type": "string"}}, "required": ["command"]})
def launch(args):
    return hypr.spawn(args["command"])


@tool("shell_actions", "List the Cyberarch shell widgets and tools she can open (music player, volume, wifi, screenshot, record...).")
def shell_actions(args):
    return {ident: a["label"] for ident, a in actions().items()}


@tool("shell", "Open or toggle a Cyberarch shell widget or tool by id or plain name: radio/music player, volume, brightness, wifi, bluetooth, power, battery, system, notifications, updates, weather, clock, markets, keybinds, settings, terminal theme, hud, screenshot, record, terminal, overkill, lock.",
      {"type": "object", "properties": {"action": {"type": "string"}}, "required": ["action"]})
def shell(args):
    wanted = (args.get("action") or "").strip().lower()
    table = actions()
    ident = wanted if wanted in table else NICKNAMES.get(wanted)
    if ident is None:
        for key, a in table.items():
            if wanted and wanted in a["label"].lower():
                ident = key
                break
    if ident is None or ident not in table:
        raise RuntimeError("No shell action " + repr(wanted) + ". Known: " + ", ".join(sorted(table)))
    a = table[ident]
    if a["kind"] == "sock":
        hypr.shell_message(a["arg"])
    else:
        hypr.spawn(os.path.join(hypr.THEME, a["arg"]))
    return a["label"] + " done"


@tool("keys", "Press a shortcut in a window without stealing focus. mods like \"CTRL SHIFT\" or \"\", key like \"T\", \"Return\", \"Escape\".",
      {"type": "object", "properties": {"mods": {"type": "string"}, "key": {"type": "string"}, "window": {"type": "string"}}, "required": ["key"]})
def keys(args):
    w = hypr.find_window(args.get("window"))
    hypr.dispatch("send_shortcut", {"mods": args.get("mods", ""), "key": args["key"], "window": "address:" + w["address"]})
    return "Pressed " + (args.get("mods", "") + " " + args["key"]).strip()


def paste_into(w, text, enter):
    saved = hypr.clipboard()
    hypr.set_clipboard(text.encode())
    workspace = hypr.query("activeworkspace").get("id")
    others = sorted((c for c in hypr.clients() if c.get("address") != w["address"] and not (c.get("class") or "").startswith("Capri")
                     and (c.get("workspace") or {}).get("id") == workspace), key=lambda c: c.get("focusHistoryID", 999))
    before = others[0]["address"] if others else None
    target = "address:" + w["address"]
    hypr.dispatch("focus", {"window": target})
    time.sleep(0.25)
    terminal = any(t in (w.get("class") or "").lower() for t in ("rio", "kitty", "alacritty", "foot", "ghostty", "wezterm", "konsole", "terminal"))
    hypr.dispatch("send_shortcut", {"mods": "CTRL SHIFT" if terminal else "CTRL", "key": "V", "window": target})
    if enter:
        time.sleep(0.25)
        hypr.dispatch("send_shortcut", {"mods": "", "key": "Return", "window": target})
    time.sleep(0.3)
    try:
        if before:
            hypr.dispatch("focus", {"window": "address:" + before})
        elif workspace and workspace != (w.get("workspace") or {}).get("id"):
            hypr.dispatch("focus", {"workspace": workspace})
    except RuntimeError:
        pass
    if saved is not None:
        hypr.set_clipboard(saved)


@tool("type_text", "Type text into a window by pasting it. enter true also presses Return.",
      {"type": "object", "properties": {"text": {"type": "string"}, "window": {"type": "string"}, "enter": {"type": "boolean"}}, "required": ["text"]})
def type_text(args):
    w = hypr.find_window(args.get("window"))
    paste_into(w, args["text"], bool(args.get("enter", False)))
    return "Typed into " + (w.get("title") or w.get("class"))
