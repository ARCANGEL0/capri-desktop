import os, json, glob, subprocess, pathlib, time
from mcp import tool, serve

def data_dir():
    return pathlib.Path(os.environ.get("LOCALAPPDATA", os.path.expanduser("~/.local/share"))) / "Capri"

def husk_file():
    return data_dir() / "husk-listener.json"

@tool("husk.list_sessions", "List active Claude/Codex/Ghost/Opencode agent sessions", {"type": "object", "properties": {}})
def list_sessions(args):
    f = husk_file()
    if not f.exists():
        return {"sessions": [], "note": "No husk state file yet."}
    try:
        data = json.loads(f.read_text())
        sessions = []
        if isinstance(data, dict):
            for sid, s in data.items():
                sessions.append({"session_id": sid, "source": s.get("source"), "title": s.get("session_title"), "cwd": s.get("cwd"), "last": s.get("last_assistant_message"), "status": s.get("status")})
        elif isinstance(data, list):
            for s in data:
                sessions.append({"session_id": s.get("session_id"), "source": s.get("source"), "title": s.get("session_title"), "cwd": s.get("cwd")})
        return {"sessions": sessions}
    except Exception as e:
        return {"error": str(e)}

@tool("husk.inject_prompt", "Inject a prompt into an active agent session", {"type": "object", "properties": {"session_id": {"type": "string"}, "text": {"type": "string"}, "source": {"type": "string"}}, "required": ["session_id", "text"]})
def inject_prompt(args):
    sid = args["session_id"]
    text = args["text"]
    source = args.get("source", "")
    try:
        sh = os.environ.get("HUSK_SOCKET")
        if sh:
            payload = json.dumps({"session": sid, "text": text, "source": source, "action": "inject"})
            subprocess.run(["socat", "-", "UNIX-CONNECT:" + sh], input=payload.encode(), capture_output=True, timeout=10)
            return {"injected": True, "session": sid}
        # Fallback: append to a per-session inbox the harness watches
        inbox = data_dir() / "husk-inbox"
        inbox.mkdir(parents=True, exist_ok=True)
        (inbox / sid).write_text(text)
        return {"queued": True, "session": sid, "note": "No live socket; prompt queued for the harness to pick up."}
    except Exception as e:
        return {"error": str(e)}

@tool("husk.session_status", "Get status of one agent session", {"type": "object", "properties": {"session_id": {"type": "string"}}, "required": ["session_id"]})
def session_status(args):
    f = husk_file()
    if not f.exists():
        return {"error": "No husk state."}
    try:
        data = json.loads(f.read_text())
        sid = args["session_id"]
        s = data.get(sid) if isinstance(data, dict) else None
        if s is None:
            return {"error": "Session not found: " + sid}
        return s
    except Exception as e:
        return {"error": str(e)}

@tool("husk.finish_session", "Mark an agent session finished", {"type": "object", "properties": {"session_id": {"type": "string"}, "reason": {"type": "string"}}, "required": ["session_id"]})
def finish_session(args):
    sid = args["session_id"]
    f = husk_file()
    try:
        data = json.loads(f.read_text()) if f.exists() else {}
        if isinstance(data, dict):
            data[sid] = dict(data.get(sid, {}), status="finished", reason=args.get("reason", "completed by Capri"), finished_at=time.time())
            f.parent.mkdir(parents=True, exist_ok=True)
            f.write_text(json.dumps(data, indent=2))
        return {"finished": True, "session": sid}
    except Exception as e:
        return {"error": str(e)}

if __name__ == "__main__":
    serve()
