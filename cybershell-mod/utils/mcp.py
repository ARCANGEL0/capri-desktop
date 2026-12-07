import json, sys, os, io, traceback

TOOLS = {}
_loaded = False

def _load():
    global _loaded
    if _loaded:
        return
    _loaded = True
    for name in ("desktop", "sessions", "system", "vision", "files", "possession"):
        try:
            __import__(name)
        except Exception as error:
            sys.stderr.write("cybershell: " + name + " failed to load: " + str(error) + "\n")

def tool(name, description, schema=None):
    def decorator(fn):
        TOOLS[name] = {"name": name, "description": description, "inputSchema": schema or {"type": "object", "properties": {}}, "fn": fn}
        return fn
    return decorator

def handle(req):
    method = req.get("method", "")
    rid = req.get("id")
    if method == "initialize":
        return {"jsonrpc": "2.0", "id": rid, "result": {"protocolVersion": "2025-06-18", "capabilities": {"tools": {"listChanged": False}}, "serverInfo": {"name": "cybershell", "version": "1.0.0"}}}
    if method == "notifications/initialized":
        return None
    if method == "ping":
        return {"jsonrpc": "2.0", "id": rid, "result": {}}
    if method == "tools/list":
        _load()
        tools = [{"name": t["name"], "description": t["description"], "inputSchema": t["inputSchema"]} for t in TOOLS.values()]
        return {"jsonrpc": "2.0", "id": rid, "result": {"tools": tools}}
    if method == "tools/call":
        _load()
        params = req.get("params", {})
        name = params.get("name", "")
        args = params.get("arguments", {})
        if name not in TOOLS:
            return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32601, "message": "Unknown tool: " + name}}
        try:
            result = TOOLS[name]["fn"](args)
            text = result if isinstance(result, str) else json.dumps(result, ensure_ascii=False, default=str)
            return {"jsonrpc": "2.0", "id": rid, "result": {"content": [{"type": "text", "text": text}], "isError": False}}
        except Exception as e:
            return {"jsonrpc": "2.0", "id": rid, "result": {"content": [{"type": "text", "text": str(e)}], "isError": True}}
    return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32601, "message": "Unknown method: " + method}}

def serve():
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
        except json.JSONDecodeError:
            continue
        resp = handle(req)
        if resp is not None:
            sys.stdout.write(json.dumps(resp, default=str) + "\n")
            sys.stdout.flush()

if __name__ == "__main__":
    serve()
