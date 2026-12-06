# Apps on this shell

## Hyprland

The compositor. Capri talks to it through its IPC socket (`~/.local/share/hypr/` or `$XDG_RUNTIME_DIR/hypr/`).

- `desktop.list_windows` → `j/clients`
- `desktop.focus_window` → `dispatch focuswindow`
- `desktop.change_workspace` → `dispatch workspace`
- `desktop.move_window` → `dispatch movetoworkspace`
- `desktop.exec` → `dispatch exec`
- `desktop.send_key` → `dispatch sendshortcut`

## AGS (Aylur's GTK Shell)

The bar, launcher, and widget layer. Toggle widgets via keybinds or `ags` CLI.

- Radio player: `SUPER+SHIFT+O` → `desktop.run_keybind` with `radio`
- Launcher: `SUPER+SPACE` → `desktop.run_keybind` with `launcher`
- AGS uses `/usr/bin/ags` (v2). `/usr/local/bin/ags` is v1 — don't use it.

## Terminal

Default terminal opens with `SUPER+RETURN` → `desktop.run_keybind` with `terminal`.

## File manager

Opens with `SUPER+E` → `desktop.run_keybind` with `file_manager`.

## Screenshots

`SUPER+SHIFT+S` → `desktop.run_keybind` with `screenshot`, or `vision.screenshot` / `vision.read_screen` for her own capture.

## Lock screen

`SUPER+SHIFT+L` → `desktop.run_keybind` with `lock`.

## Kill window

`SUPER+SHIFT+Q` → `desktop.run_keybind` with `kill`.

## System

- `system.systemctl` — user services (pipewire, wireplumber, etc.)
- `system.read_log` — journalctl
- `system.pkg_install` — pacman/yay (asks first)
- `system.run_command` — any shell command (root asks first)
