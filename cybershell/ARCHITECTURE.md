# Cybershell architecture

Cybershell turns Capri into the agent of a Cyberarch Hyprland desktop. It has two halves.

## The mod

`cybershell-mod/` packs into `cybershell.capri-plugin`. Capri unpacks it to `~/.config/Capri/plugins/cybershell/` once its hash is in `~/.config/Capri/mods/approved.txt`, and runs one MCP stdio server:

```
cybershell-mod/
  .claude-plugin/plugin.json   permissions; packages and trash ask first
  .mcp.json                    python3 utils/cybershell_server.py
  skills/cybershell/SKILL.md
  utils/
    mcp.py          line-delimited JSON-RPC 2.0, tool registry
    hypr.py         Hyprland socket, Lua dispatchers, AGS socket, clipboard
    desktop.py      windows, workspaces, shell widgets, keys, typing
    sessions.py     coding-agent sessions in terminals, prompt injection
    system.py       commands, services, journal, packages, system info
    files.py        read, write, edit, list, find, trash
    vision.py       screenshots, screen recording
    possession.py   glitch a window and take focus
```

Each tool reaches her brain as `cybershell_<tool>` through Capri's `mod` tool.

## Hyprland

This Hyprland runs the Lua config, so dispatches are Lua calls over the socket: `dispatch hl.dsp.focus({window = "address:0x…"})`. The old string form (`dispatch focuswindow …`) fails. A reply other than `ok` is an error.

Shell widgets come from `CD.actions` in `config/keybinds.lua`: `sock(...)` actions are written to `$XDG_RUNTIME_DIR/astal/cyberpunk.sock`, `app(...)` actions run the theme script.

## Sessions

`sessions` walks each window's process tree for claude, codex, opencode, cline, ghost, dsh and friends, and reads their folder from `/proc`. `send_to_session` copies the prompt, focuses the window, pastes, presses Return, then gives focus and the clipboard back. Wayland only hands the clipboard to the focused window, so the focus hop is required.

## Capri changes

- Linux builds now let her brain work jobs out with every tool (`Brain.OwnSteps`).
- Small plug-ins list their tools by name instead of behind a discovery step.
- Her prompt says which model she runs on, and that she drives this desktop through Cybershell.
- "Open the music player" and the other shell widget names go to `cybershell_shell`.
- Reasoning effort Default/Off/Low/Medium/High/XHigh, set per model in Change her brain.
