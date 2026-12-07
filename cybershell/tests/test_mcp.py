import os, sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "..", "cybershell-mod", "utils"))

import mcp


def call(method, params=None):
    return mcp.handle({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}})


def test_initialize():
    out = call("initialize")
    assert out["result"]["serverInfo"]["name"] == "cybershell"


def test_tools_listed():
    names = [t["name"] for t in call("tools/list")["result"]["tools"]]
    for name in ("windows", "shell", "sessions", "send_to_session", "run", "screenshot", "possess"):
        assert name in names


def test_unknown_method():
    assert "error" in call("nonexistent")


def test_unknown_tool():
    assert "error" in call("tools/call", {"name": "nope", "arguments": {}})


def test_lua_values():
    import hypr
    assert hypr.lua({"workspace": 3, "follow": False, "window": "address:0x1"}) == '{workspace = 3, follow = false, window = "address:0x1"}'


def test_shell_actions_parse():
    import desktop
    table = desktop.actions()
    if table:
        assert "hud.player" in table and table["hud.player"]["kind"] == "sock"


def test_agent_names():
    import sessions
    assert sessions.agent_of(["/usr/local/bin/ghost", "resume"]) == "ghost"
    assert sessions.agent_of(["claude", "--resume", "x"]) == "claude"
    assert sessions.agent_of(["bash"]) is None
