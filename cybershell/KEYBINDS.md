# Keybinds Capri can trigger

| Name | Chord | What it does |
|---|---|---|
| `terminal` | `SUPER, RETURN` | Open terminal |
| `launcher` | `SUPER, SPACE` | Open app launcher |
| `file_manager` | `SUPER, E` | Open file manager |
| `radio` | `SUPER SHIFT, O` | Toggle radio player (AGS) |
| `screenshot` | `SUPER SHIFT, S` | Screenshot picker |
| `lock` | `SUPER SHIFT, L` | Lock screen |
| `kill` | `SUPER SHIFT, Q` | Kill focused window |

Capri fires any of these with `desktop.run_keybind` using the name, or sends a raw chord with `desktop.send_key`.

To add more: edit `cybershell/utils/desktop.py` `run_keybind` and `list_keybinds`, and add the chord here.
