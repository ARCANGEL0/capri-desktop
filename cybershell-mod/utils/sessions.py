import os
from mcp import tool
import hypr
from desktop import paste_into

AGENTS = ("claude", "codex", "opencode", "cline", "ghost", "dsh", "gemini", "aider", "crush", "hermes", "goose")


def children():
    tree = {}
    for pid in os.listdir("/proc"):
        if not pid.isdigit():
            continue
        try:
            with open("/proc/" + pid + "/stat") as f:
                stat = f.read()
            parent = int(stat[stat.rindex(")") + 2:].split()[1])
        except (OSError, ValueError, IndexError):
            continue
        tree.setdefault(parent, []).append(int(pid))
    return tree


def command(pid):
    try:
        with open("/proc/%d/cmdline" % pid, "rb") as f:
            return [p.decode(errors="replace") for p in f.read().split(b"\0") if p]
    except OSError:
        return []


def agent_of(argv):
    for part in argv[:3]:
        name = os.path.basename(part).lower()
        for agent in AGENTS:
            if name == agent or name.startswith(agent + "-") or name.startswith(agent + "."):
                return agent
    return None


def find_agent(pid, tree, depth=0):
    if depth > 8:
        return None
    for child in tree.get(pid, []):
        agent = agent_of(command(child))
        if agent:
            return child, agent
        found = find_agent(child, tree, depth + 1)
        if found:
            return found
    return None


def listing():
    tree = children()
    found = []
    for w in hypr.clients():
        hit = find_agent(w.get("pid", -1), tree)
        if not hit:
            continue
        pid, agent = hit
        try:
            cwd = os.readlink("/proc/%d/cwd" % pid)
        except OSError:
            cwd = None
        found.append({"agent": agent, "window": w.get("address"), "title": w.get("title"), "workspace": (w.get("workspace") or {}).get("id"),
                      "cwd": cwd, "pid": pid, "command": " ".join(command(pid))[:160]})
    return found


@tool("sessions", "List the coding-agent sessions running in terminal windows (Claude, Codex, OpenCode, Cline, Ghost, dsh...), with their window, folder and workspace.")
def sessions(args):
    return listing() or "No agent sessions are open in terminal windows."


@tool("send_to_session", "Send a prompt to a coding-agent session and submit it. session is its window address, agent name or folder name. Pick from sessions.",
      {"type": "object", "properties": {"session": {"type": "string"}, "prompt": {"type": "string"}, "submit": {"type": "boolean"}}, "required": ["session", "prompt"]})
def send_to_session(args):
    wanted = (args.get("session") or "").strip().lower()
    found = listing()
    pick = None
    for s in found:
        if wanted in (s["window"].lower(), s["agent"]) or wanted == os.path.basename(s["cwd"] or "").lower():
            pick = s
            break
    if pick is None:
        for s in found:
            if wanted and (wanted in (s["title"] or "").lower() or wanted in (s["cwd"] or "").lower()):
                pick = s
                break
    if pick is None:
        raise RuntimeError("No agent session matches " + repr(wanted) + ". Open ones: " +
                           ", ".join(s["agent"] + " " + s["window"] + " in " + str(s["cwd"]) for s in found))
    paste_into(hypr.find_window(pick["window"]), args["prompt"], args.get("submit", True))
    return "Sent to " + pick["agent"] + " in " + str(pick["cwd"])
