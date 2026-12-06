# Cybershell architecture

## How it fits into Capri

Capri loads the Cybershell addon as a `.capri-plugin`. No core Capri code is modified. Upstream merges stay safe.

```
Capri (unchanged core)
  └── .capri-plugin loader
        └── cybershell-mod/
              ├── .mcp.json          ← registers MCP stdio servers
              ├── .claude-plugin/
              │     └── plugin.json  ← permissions, ask list
              └── skills/
                    └── cybershell/
                          └── SKILL.md
```

## MCP tree

Each MCP server is a Python 3 stdio process speaking line-delimited JSON-RPC 2.0:

| Server | File | Tools |
|---|---|---|
| `desktop` | `utils/desktop.py` | list/focus/close/move windows, workspaces, keybinds, exec |
| `system` | `utils/system.py` | systemctl, pacman/yay, logs, disk, memory, processes, network |
| `vision` | `utils/vision.py` | screenshot, read_screen, describe_window |
| `files` | `utils/files.py` | read, write, delete, list, search |
| `husk` | `utils/husk_bridge.py` | list/inject/status/finish agent sessions |
| `possession` | `utils/possession.py` | glitch, flash, focus effects |

## ACP bridge

Husk hooks forward agent session events (Claude, Codex, Ghost, Opencode) into Capri. The bridge adds reverse direction:

```
Agent harness (Claude/Codex/Ghost/Opencode)
  → husk hook event → husk-listener.json (state)
  ← inject_prompt / finish_session ← Capri via MCP
```

`husk.inject_prompt` writes to a per-session inbox the harness reads, or to a live socket when `HUSK_SOCKET` is set.

## Security gates

Read-only tools run without asking. These go through Capri's approval step:

- `system.run_command` with `root: true`
- `system.pkg_install`
- `files.delete_file`
- `husk.inject_prompt`
- `possession.possess`

Configured in `plugin.json` `capri.ask`.

## Provider + effort

`cybershell/providers.json` holds per-model reasoning effort overrides and custom OpenAI-compatible endpoints:

```json
{
  "providers": [
    {
      "kind": "openai-compatible",
      "name": "Custom endpoint",
      "base_url": "http://127.0.0.1:11434",
      "models": [
        { "id": "capri", "effort": "low" }
      ]
    }
  ]
}
```

The addon reads this file and applies effort via Capri's existing settings mechanism — no core change needed, so upstream merges stay safe. Effort levels: `low`, `medium`, `high`, `xhigh` (applied only when the model supports it).

