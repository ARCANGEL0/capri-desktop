# Cybershell AI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Ship a Cybershell Capri Mod addon + `cybershell/` reference pack on the `cybershell-ai` branch, giving Capri full desktop/shell control and bidirectional agent-session control without rewriting core Capri code.

**Architecture:** Everything shell-specific lives in the addon (`cybershell-mod/` as a `.capri-plugin`) and the `cybershell/` reference folder. Core Capri code stays mergeable with upstream. MCP servers (stdio python helpers) expose desktop, system, vision, files, husk-bridge, and possession tools through Capri's built-in plugin loader.

**Tech Stack:** C# (Capri core, unchanged), Python 3 (MCP stdio servers), JSON (`.mcp.json`), Markdown (skills/docs).

**Spec:** In-chat design approved 2026-12-06. Sections 1–5 approved by user.

## Global Constraints

- CONTRIBUTING.md: no code comments, plain names, upstream-style commits.
- API keys read from files only, never on command line or printed.
- Destructive/root/send/delete tools go through Capri's existing `Security.Asks()` approval gate.
- No changes to `cyberpunk-hyprland` repo.
- No credentials in commits.
- Commits as `-c user.name=arcxlo -c user.email=henry@arcangelo.net`, no co-author trailers.

## Review Focus

- MCP server startup: does Capri's plugin loader actually spawn the python helper and list its tools?
- Root/system tools: does the ask-step gate actually block unapproved destructive calls?
- Husk bridge: can Capri inject a prompt into a live Claude Code session without corrupting it?
- Possession visual: does the Hyprland effect actually fire on the target window?
- Provider effort override: does the addon's effort setting reach the request body without touching core?

---

### Task 1: cybershell/ reference folder

**Files:**
- Create: `cybershell/GUIDES.md`, `ARCHITECTURE.md`, `APPS.md`, `KEYBINDS.md`
- Create: `cybershell/utils/desktop.py`, `system.py`, `vision.py`, `files.py`, `husk_bridge.py`, `possession.py`

**Interfaces:**
- Each `utils/*.py` is a stdio MCP server (JSON-RPC over stdin/stdout) exposing typed tools.
- `desktop.py`: `list_windows()`, `focus_window(id)`, `send_key(chord)`, `change_workspace(n)`, `run_keybind(name)`, `list_keybinds()`
- `system.py`: `run_command(cmd, root)`, `systemctl(action, unit)`, `pkg_install(pkg)`, `read_log(unit, lines)`, `list_services()`
- `vision.py`: `screenshot(window?)`, `read_screen()` — returns image bytes for her vision brain
- `files.py`: `read_file(path)`, `write_file(path, content)`, `delete_file(path)`, `list_dir(path)`
- `husk_bridge.py`: `list_sessions()`, `inject_prompt(session_id, text)`, `session_status(session_id)`, `finish_session(session_id)`
- `possession.py`: `possess(window_id)` — glitch/zoom/flash effect + focus

**Steps:**
1. Write `cybershell/GUIDES.md` — what she can do, example commands.
2. Write `cybershell/ARCHITECTURE.md` — addon wiring, MCP tree, ACP bridge flow, security gates.
3. Write `cybershell/APPS.md` — shell apps (AGS radio on SUPER+SHIFT+O, Hyprland, bar, launcher), how Capri opens each.
4. Write `cybershell/KEYBINDS.md` — keybinds and how Capri fires them.
5. Implement `utils/desktop.py` as MCP stdio server wrapping Hyprland IPC (`j/clients`, `dispatch`, `focuswindow`, `movetoworkspace`).
6. Implement `utils/system.py` — systemctl, pacman/yay, journalctl; root ops gated.
7. Implement `utils/vision.py` — grim/hyprshot capture.
8. Implement `utils/files.py` — file ops; delete gated.
9. Implement `utils/husk_bridge.py` — reads husk state, exposes inject_prompt via agent harness stdin/socket.
10. Implement `utils/possession.py` — Hyprland zoom/flash effect on window.

### Task 2: cybershell-mod addon

**Files:**
- Create: `cybershell-mod/.claude-plugin/plugin.json`
- Create: `cybershell-mod/.mcp.json`
- Create: `cybershell-mod/skills/cybershell/SKILL.md`

**Interfaces:**
- `.mcp.json` registers `desktop`, `system`, `vision`, `files`, `husk`, `possession` as stdio servers running `python3 ${CLAUDE_PLUGIN_ROOT}/../cybershell/utils/<name>.py`.
- `plugin.json` declares permissions: `["apps", "files", "network", "accounts"]`, ask: `["system.run_command", "system.pkg_install", "files.delete_file", "husk.inject_prompt"]`.

**Steps:**
1. Write `plugin.json` with name `cybershell`, version, permissions, ask list.
2. Write `.mcp.json` registering all six stdio servers.
3. Write `skills/cybershell/SKILL.md` — know-how she reads when controlling the shell.

### Task 3: Provider effort + custom endpoints (addon-level, no core change)

**Files:**
- Create: `cybershell/providers.json` — user-editable provider/effort overrides.
- Modify: `cybershell/utils/providers.py` — reads providers.json, exposes effort per model via addon settings.

**Steps:**
1. Define providers.json schema: `[{ "kind": "openai-compatible", "name": "...", "base_url": "...", "models": [{ "id": "...", "effort": "low|medium|high|xhigh" }] }]`.
2. Document in ARCHITECTURE.md how effort overrides reach requests without core changes (addon writes to the same settings files Capri reads).

### Task 4: Build and verify

**Steps:**
1. `dotnet build cross/Capri.Cross.csproj -c Release -o out/cross`
2. Run smoke test: `out/cross/Capri --smoke out/cross-smoke` — every line PASS.
3. Verify MCP servers start: `python3 cybershell/utils/desktop.py --list-tools` returns tool list.
4. Commit all new files as `arcxlo`.

### Task 5: Reload Capri

**Steps:**
1. Kill current build94 process.
2. Build cybershell-ai to `~/.cache/capri-dev/build-cybershell`.
3. Start new build with setsid.
4. Verify she's running and name listening is up.
