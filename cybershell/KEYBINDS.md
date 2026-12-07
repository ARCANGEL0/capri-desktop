# Shell actions she can run

`shell` takes an id from `CD.actions` in `config/keybinds.lua` or a plain name:

| Name | Id |
|---|---|
| radio, music, player | `hud.player` |
| volume | `hud.vol` |
| brightness | `hud.brt` |
| wifi, network | `hud.wifi` |
| bluetooth | `hud.bt` |
| power | `hud.pwr` |
| battery | `hud.bat` |
| system | `hud.sys` |
| notifications | `hud.notif` |
| updates | `hud.aur` |
| weather | `hud.forecast` |
| clock, markets | `hud.clock`, `hud.markets` |
| keybinds, settings, terminal theme | `hud.keys`, `hud.settings`, `hud.termtheme` |
| hud | `hud.toggle` |
| screenshot, record, terminal, overkill, lock | `tool.shot`, `tool.rec`, `tool.term`, `tool.kill`, `tool.lock` |

New actions added to `CD.actions` show up in `shell_actions` without changing the mod.
