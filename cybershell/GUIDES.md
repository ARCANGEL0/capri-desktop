# Cybershell — what Capri can do on your desktop

Capri controls your Hyprland/cyberarch shell through a set of MCP tools. Ask her naturally — she picks the right tool.

## Windows

- "List my windows" → `desktop.list_windows`
- "Focus the terminal" → `desktop.focus_window` (by address)
- "Move Firefox to workspace 3" → `desktop.move_window`
- "Go to workspace 2" → `desktop.change_workspace`
- "Close that window" → `desktop.close_window`
- "Possess that window" → `possession.possess` (glitch/zoom effect + focus)

## Keybinds

- "Open the radio player" → `desktop.run_keybind` with `radio` (SUPER+SHIFT+O)
- "Open the launcher" → `desktop.run_keybind` with `launcher` (SUPER+SPACE)
- "Open a terminal" → `desktop.run_keybind` with `terminal` (SUPER+RETURN)
- "Open the file manager" → `desktop.run_keybind` with `file_manager` (SUPER+E)
- "Take a screenshot" → `desktop.run_keybind` with `screenshot` (SUPER+SHIFT+S)
- "Lock the screen" → `desktop.run_keybind` with `lock` (SUPER+SHIFT+L)
- "Send Ctrl+C" → `desktop.send_key`

## System

- "Restart pipewire" → `system.systemctl` restart pipewire
- "Show me the last 50 lines of pipewire logs" → `system.read_log`
- "Install neovim" → `system.pkg_install` (asks first)
- "How much disk space do I have?" → `system.disk_usage`
- "Show memory usage" → `system.memory`
- "What's eating my CPU?" → `system.processes`
- "Show network status" → `system.network`
- "Run this command" → `system.run_command` (root ops ask first)

## Files

- "Read my Hyprland config" → `files.read_file`
- "Write this to a file" → `files.write_file`
- "Delete that file" → `files.delete_file` (asks first)
- "What's in my Downloads?" → `files.list_dir`
- "Find all .conf files" → `files.search`

## Vision

- "Take a screenshot" → `vision.screenshot`
- "What's on my screen?" → `vision.read_screen` — her vision brain reads the capture
- "Describe that window" → `vision.describe_window`

## Agent sessions (ACP bridge)

- "What Claude sessions are running?" → `husk.list_sessions`
- "Tell Claude to refactor the auth module" → `husk.inject_prompt` into the active session
- "Check on that session" → `husk.session_status`
- "Mark that session done" → `husk.finish_session`

## Security

Read-only tools run immediately. Destructive operations (delete, root commands, package installs, prompt injection into agent sessions) go through Capri's approval step first.
