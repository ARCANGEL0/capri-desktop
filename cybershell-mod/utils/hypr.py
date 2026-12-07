import glob, json, os, socket, subprocess

RUNTIME = os.environ.get("XDG_RUNTIME_DIR", "/run/user/" + str(os.getuid()))
THEME = os.path.expanduser(os.environ.get("CYBERSHELL_THEME", "~/.config/hypr/themes/cyberpunk"))
SHELL_SOCK = os.path.join(RUNTIME, "astal", "cyberpunk.sock")


def sockets():
    sig = os.environ.get("HYPRLAND_INSTANCE_SIGNATURE", "")
    found = []
    if sig:
        found.append(os.path.join(RUNTIME, "hypr", sig, ".socket.sock"))
    found += sorted(glob.glob(os.path.join(RUNTIME, "hypr", "*", ".socket.sock")), key=os.path.getmtime, reverse=True)
    return [p for i, p in enumerate(found) if p not in found[:i] and os.path.exists(p)]


def request(command):
    last = None
    for path in sockets():
        try:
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
        except OSError as error:
            last = error
    raise RuntimeError("Hyprland isn't reachable: " + str(last or "no socket"))


def query(name):
    return json.loads(request("j/" + name))


def lua(value):
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, (int, float)):
        return str(value)
    if isinstance(value, dict):
        return "{" + ", ".join(k + " = " + lua(v) for k, v in value.items()) + "}"
    return json.dumps(str(value))


def dispatch(name, args=None):
    reply = request("dispatch hl.dsp." + name + "(" + ("" if args is None else lua(args)) + ")").strip()
    if reply != "ok":
        raise RuntimeError(reply.splitlines()[0] if reply else "Hyprland refused " + name)
    return "ok"


def clients():
    return [c for c in query("clients") if c.get("mapped", True)]


def find_window(target):
    target = (target or "").strip()
    windows = clients()
    if not target:
        active = query("activewindow")
        if active and active.get("address"):
            return active
        raise RuntimeError("No window is focused.")
    if target.startswith("address:"):
        target = target[8:]
    for w in windows:
        if w.get("address") == target:
            return w
    low = target.lower()
    for key in ("class", "initialClass", "title"):
        for w in windows:
            if (w.get(key) or "").lower() == low:
                return w
    for w in windows:
        if low in (w.get("title") or "").lower() or low in (w.get("class") or "").lower():
            return w
    raise RuntimeError("No window matches " + repr(target) + ". Call windows to see what's open.")


def brief(w):
    return {"address": w.get("address"), "class": w.get("class"), "title": w.get("title"),
            "workspace": (w.get("workspace") or {}).get("id"), "pid": w.get("pid"),
            "floating": w.get("floating"), "fullscreen": w.get("fullscreen"),
            "at": w.get("at"), "size": w.get("size"), "focused": w.get("focusHistoryID") == 0}


def shell_message(message):
    if not os.path.exists(SHELL_SOCK):
        raise RuntimeError("The Cyberarch shell (AGS) isn't running.")
    s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    s.settimeout(5)
    s.connect(SHELL_SOCK)
    s.sendall(message.encode() + b"\n")
    s.shutdown(socket.SHUT_WR)
    try:
        reply = s.recv(4096).decode(errors="replace").strip()
    except OSError:
        reply = ""
    s.close()
    return reply or "sent"


def spawn(command):
    subprocess.Popen(["setsid", "-f", "sh", "-c", command], stdin=subprocess.DEVNULL,
                     stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)
    return "launched"


def clipboard():
    try:
        return subprocess.run(["wl-paste", "--no-newline"], capture_output=True, timeout=3).stdout
    except (OSError, subprocess.TimeoutExpired):
        return None


def set_clipboard(data):
    subprocess.run(["wl-copy"], input=data, timeout=3)
