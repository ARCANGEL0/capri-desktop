import json, sys, os, io
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "utils"))

def test_mcp_initialize():
    from mcp import handle
    req = {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}
    out = handle(req)
    assert out["result"]["protocolVersion"] == "2025-06-18"
    assert out["result"]["serverInfo"]["name"] == "cybershell"

def test_mcp_tools_list():
    from mcp import handle
    req = {"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}
    out = handle(req)
    tools = out["result"]["tools"]
    assert isinstance(tools, list)
    assert len(tools) > 0
    names = [t["name"] for t in tools]
    assert "desktop.list_windows" in names or "system.run_command" in names

def test_mcp_ping():
    from mcp import handle
    req = {"jsonrpc":"2.0","id":3,"method":"ping"}
    out = handle(req)
    assert out["result"] == {}

def test_mcp_unknown_method():
    from mcp import handle
    req = {"jsonrpc":"2.0","id":4,"method":"nonexistent"}
    out = handle(req)
    assert "error" in out

def test_mcp_tool_call_format():
    from mcp import handle
    req = {"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"desktop.list_windows","arguments":{}}}
    out = handle(req)
    assert "result" in out or "error" in out
    if "result" in out:
        assert "content" in out["result"]
        assert isinstance(out["result"]["content"], list)
