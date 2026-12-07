# What to ask her

| Ask | Tool |
|---|---|
| What's open? / Which window is focused? | `windows`, `active_window` |
| Focus the Discord window | `focus` |
| Move Chrome to workspace 3 | `move_window` |
| Go to workspace 2 | `go_workspace` |
| Make it fullscreen / float it / pin it | `window_state` |
| Close that window | `close` |
| Open the music player / radio | `shell` radio |
| Open volume, wifi, bluetooth, power, notifications | `shell` |
| Take a screenshot | `screenshot` (saves to `~/Pictures/Capri`) |
| Record the screen | `record` |
| Open Firefox / run this in the background | `launch` |
| Press Ctrl+T in that window | `keys` |
| Type this into the terminal | `type_text` |
| Which coding agents are running? | `sessions` |
| Tell Codex to run the tests | `send_to_session` |
| Restart pipewire | `service` |
| Why did that crash? | `journal` |
| Install neovim | `packages` (asks first) |
| How's my system doing? | `system_info` |
| Read, write or edit a file | `read_file`, `write_file`, `edit_file` |
| Find my notes about X | `find_files` |
| Delete that file | `trash` (asks first, recoverable) |
| Take over that window | `possess` |

Root commands run through `pkexec`, so the password prompt shows on screen.
