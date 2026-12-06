# Cybershell skill

Capri can control your Hyprland/cyberarch desktop shell. Use these tools when they ask for:

- Opening/focusing/moving/closing windows and workspaces (`desktop.*`)
- Running keybinds like the radio player (`desktop.run_keybind`)
- Systemctl, package install, logs, disk/memory/network (`system.*`)
- Screenshots and reading what's on screen (`vision.*`)
- Reading/writing/deleting files (`files.*`)
- Injecting prompts into Claude/Codex/Ghost/Opencode sessions (`husk.inject_prompt`)
- Glitch/flash effects on windows (`possession.*`)

Read-only tools run immediately. Destructive ones (delete, root commands, installs, session injection) go through Capri's approval step first.
