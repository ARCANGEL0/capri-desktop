#!/usr/bin/env bash
set -uo pipefail
SELF="$(readlink -f "${BASH_SOURCE[0]}" 2>/dev/null || printf '%s' "${BASH_SOURCE[0]}")"
if [ "$(id -u)" = 0 ]; then
  if [ -n "${SUDO_USER:-}" ] && [ -f "$SELF" ]; then
    exec runuser -u "$SUDO_USER" -- env -u SUDO_USER bash "$SELF" "$@"
  fi
  printf '\n✗ raw root shell |::| run it as your user:  bash cyber_install.sh\n\n'
  exit 1
fi

REPO="ARCANGEL0/capri-desktop"
BRANCH="cybershell-ai"
RAW="https://raw.githubusercontent.com/$REPO/$BRANCH"
CAPRI="${XDG_CONFIG_HOME:-$HOME/.config}/Capri"
APP="$CAPRI/app"
APPS="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
ICONS="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/256x256/apps"
AUTOSTART="${XDG_CONFIG_HOME:-$HOME/.config}/autostart"
HERE="$(dirname "$SELF")"
YES=0
for a in "$@"; do case "$a" in -y|--yes) YES=1 ;; esac; done

R=$'\033[0m'; B=$'\033[1m'
RED=$'\033[38;2;255;45;61m'; CYAN=$'\033[38;2;119;226;242m'
YEL=$'\033[38;2;255;214;31m'; GRN=$'\033[38;2;90;230;130m'
HOT="#ff2d3d"; ICE="#77e2f2"

step() { printf "${CYAN}▸${R} %s\n" "$1"; }
ok()   { printf "  ${GRN}✓${R} %s\n" "$1"; }
warn() { printf "  ${YEL}⚠${R} %s\n" "$1"; }
err()  { printf "  ${RED}✗${R} %s\n" "$1"; }
has()  { command -v "$1" >/dev/null 2>&1; }
gumOn() { has gum && [ -t 0 ] && [ -t 1 ]; }

box() {
  if gumOn; then
    gum style --border double --border-foreground "$HOT" --foreground "$ICE" --padding "1 3" --margin "1 1" "$@"
  else
    local w=0 l bar
    for l in "$@"; do [ ${#l} -gt $w ] && w=${#l}; done
    bar="$(printf '━%.0s' $(seq $((w + 4))))"
    printf "\n${RED}${B}  ┏%s┓${R}\n" "$bar"
    for l in "$@"; do printf "${CYAN}    %-${w}s${R}\n" "$l"; done
    printf "${RED}${B}  ┗%s┛${R}\n\n" "$bar"
  fi
}

title() {
  if gumOn; then gum style --foreground "$HOT" --bold --margin "1 1 0 1" "▓▒░  $1  ░▒▓"
  else printf "\n${RED}${B}  ▓▒░  %s  ░▒▓${R}\n" "$1"; fi
}

ask() {
  local q="$1" def="${2:-n}"
  if [ "$YES" = 1 ]; then [ "$def" = y ]; return; fi
  if gumOn; then
    local d=(); [ "$def" = y ] || d=(--default=false)
    gum confirm "${d[@]}" --prompt.foreground "$ICE" --selected.background "$HOT" --affirmative "Yes" --negative "No" "$q"
    return
  fi
  local hint="(y/N)"; [ "$def" = y ] && hint="(Y/n)"
  printf "${CYAN}[?]${R} %s %s " "$q" "$hint"
  local ans; read -r ans </dev/tty || ans=""
  [ -z "$ans" ] && ans="$def"
  [ "$ans" = y ] || [ "$ans" = Y ]
}

spin() {
  local t="$1"; shift
  if gumOn; then gum spin --spinner minidot --spinner.foreground "$HOT" --title.foreground "$ICE" --title "$t" --show-error -- "$@"
  else step "$t"; "$@"; fi
}

fail() {
  box "✗ $1" "" "Nothing else was changed." "Fix the above, then run cyber_install.sh again."
  exit 1
}

logo() {
  local img="$HERE/assets/capri.png" tmp=""
  if [ ! -s "$img" ]; then
    tmp="$(mktemp --suffix=.png)"; img="$tmp"
    curl -fsSL -o "$img" "$RAW/assets/capri.png" 2>/dev/null || img=""
  fi
  local shown=1
  if [ -n "$img" ] && [ -s "$img" ]; then
    if [ -n "${KITTY_WINDOW_ID:-}" ] && has kitten && kitten icat --align left --scale-up=no --place 34x17@2x1 "$img" 2>/dev/null; then
      printf '\n%.0s' $(seq 17)
    elif has chafa && chafa --size 34x17 "$img" 2>/dev/null; then :
    else shown=0; fi
  else shown=0; fi
  [ -n "$tmp" ] && rm -f "$tmp"
  if [ "$shown" = 0 ]; then
    printf "${RED}${B}"
    printf '%s\n' "   █▀▀ ▄▀█ █▀█ █▀█ █" "   █▄▄ █▀█ █▀▀ █▀▄ █"
    printf "${R}"
  fi
}

needs() {
  local miss=() p
  for p in "$@"; do pacman -Qq "$p" >/dev/null 2>&1 || miss+=("$p"); done
  [ ${#miss[@]} -eq 0 ] || printf '%s\n' "${miss[@]}"
}

pacmanGet() {
  local what="$1"; shift
  [ $# -eq 0 ] && return 0
  step "installing $what: $*"
  sudo pacman -S --needed --noconfirm "$@" || return 1
  ok "$what installed"
}

if has pacman; then
  mapfile -t tui < <(needs gum chafa)
  if [ ${#tui[@]} -gt 0 ]; then
    printf "${CYAN}▸${R} the installer draws itself with ${B}%s${R} — installing (sudo asks for your password)\n" "${tui[*]}"
    pacmanGet "installer tools" "${tui[@]}" || warn "couldn't install ${tui[*]} |::| using the plain look"
  fi
fi

clear 2>/dev/null || true
logo
box "C A P R I   //   C Y B E R A R C H" \
    "" \
    "Capri is a personal construct for your cyber linux desktop." \
    "She manages your files, talks with you on holocall," \
    "looks at your screen when you ask, and can drive your computer for you." \
    "" \
    "She installs into  ${CAPRI/#$HOME/\~}/app" \
    "Her settings and memories stay in  ${CAPRI/#$HOME/\~}"

UPDATE=0
[ -x "$APP/Capri" ] && UPDATE=1
if [ "$UPDATE" = 1 ]; then
  ask "Capri is already installed. Update her to the newest release?" y || { ok "left Capri as she is"; exit 0; }
else
  ask "Install Capri?" y || { ok "skipped Capri"; exit 0; }
fi

title "SYSTEM CHECK"
[ "$(getconf LONG_BIT)" = 64 ] || fail "Capri needs a 64-bit system."
case "$(uname -m)" in
  x86_64) ARCH=x64 ;;
  aarch64|arm64) ARCH=arm64 ;;
  *) fail "Capri runs on 64-bit x86 or arm linux, not $(uname -m)." ;;
esac
ok "linux-$ARCH"

RUNTIME=(python wayland libxkbcommon libxcb fontconfig freetype2 libx11 libice libsm libxrandr libxext icu openssl glib2 libpulse libarchive bubblewrap pipewire ffmpeg python-dbus python-gobject grim jq curl tar)
if has pacman; then
  mapfile -t miss < <(needs "${RUNTIME[@]}")
  if [ ${#miss[@]} -gt 0 ]; then
    printf "  ${CYAN}missing:${R} %s\n" "${miss[*]}"
    if ask "Install the packages Capri needs?" y; then
      pacmanGet "Capri's runtime" "${miss[@]}" || fail "pacman couldn't install: ${miss[*]}"
    else warn "skipped |::| Capri may not start without them"; fi
  else ok "every package Capri needs is here"; fi
else
  warn "no pacman |::| install her runtime yourself (see LINUX.md): ${RUNTIME[*]}"
fi
for t in curl tar jq sha256sum; do has "$t" || fail "$t is missing."; done

title "DOWNLOAD"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
spin "asking GitHub for her newest release…" curl -fsSL -o "$WORK/releases.json" "https://api.github.com/repos/$REPO/releases?per_page=30" \
  || fail "couldn't reach GitHub."
TAG="$(jq -r '[.[] | select(.draft | not) | select(.tag_name | startswith("cybershell-v"))][0].tag_name // empty' "$WORK/releases.json")"
[ -n "$TAG" ] || fail "there is no Capri release for CyberArch yet."
TARBALL="Capri-linux-$ARCH.tar.gz"
asset() { jq -r --arg t "$TAG" --arg n "$1" '.[] | select(.tag_name == $t) | .assets[] | select(.name == $n) | .browser_download_url' "$WORK/releases.json"; }
URL="$(asset "$TARBALL")"; SUMS="$(asset SHA256SUMS.txt)"
[ -n "$URL" ] && [ -n "$SUMS" ] || fail "release $TAG has no $TARBALL."
ok "release ${TAG#cybershell-}"
spin "downloading Capri ${TAG#cybershell-} for linux-$ARCH…" curl -fsSL --retry 3 -o "$WORK/$TARBALL" "$URL" || fail "the download stopped."
curl -fsSL --retry 3 -o "$WORK/SHA256SUMS.txt" "$SUMS" || fail "couldn't download the checksums."
WANT="$(awk -v n="$TARBALL" '$2 == n || $2 == "*" n {print $1}' "$WORK/SHA256SUMS.txt")"
GOT="$(sha256sum "$WORK/$TARBALL" | cut -d' ' -f1)"
[ -n "$WANT" ] && [ "$WANT" = "$GOT" ] || fail "the download doesn't match its checksum."
ok "checksum matches"

title "INSTALL"
if pgrep -x Capri >/dev/null 2>&1; then
  if ask "Capri is running. Close her so she can be updated?" y; then
    kill $(pgrep -x Capri) 2>/dev/null
    for _ in $(seq 40); do pgrep -x Capri >/dev/null 2>&1 || break; sleep 0.25; done
    pgrep -x Capri >/dev/null 2>&1 && fail "Capri didn't close. Quit her from her menu, then run this again."
    ok "closed Capri"
  else fail "Capri has to be closed to update her."; fi
fi
mkdir -p "$CAPRI"
rm -rf "$APP.new" "$APP.old"
mkdir -p "$APP.new"
spin "unpacking…" tar -xzf "$WORK/$TARBALL" -C "$APP.new" --strip-components=1 || fail "couldn't unpack $TARBALL."
[ -x "$APP.new/Capri" ] || fail "the release has no Capri program inside."
[ -d "$APP" ] && mv "$APP" "$APP.old"
mv "$APP.new" "$APP" || { [ -d "$APP.old" ] && mv "$APP.old" "$APP"; fail "couldn't move Capri into place."; }
rm -rf "$APP.old"
printf '%s\n' "$TAG" > "$APP/.release"
ok "Capri ${TAG#cybershell-} → ${APP/#$HOME/\~}"

mkdir -p "$APPS" "$ICONS"
if [ -s "$HERE/cross/icon.png" ]; then cp "$HERE/cross/icon.png" "$ICONS/capri.png"
else curl -fsSL -o "$ICONS/capri.png" "$RAW/cross/icon.png" 2>/dev/null || true; fi
entry() {
  printf '%s\n' "[Desktop Entry]" "Type=Application" "Name=Capri" "Comment=Capri, your desktop companion" \
    "Exec=\"$APP/Capri\"" "Icon=capri" "Terminal=false" "Categories=Utility;" "$@"
}
entry > "$APPS/capri.desktop"
has update-desktop-database && update-desktop-database "$APPS" 2>/dev/null
ok "added Capri to your app menu"

if ask "Start Capri when you log in?" n; then
  mkdir -p "$AUTOSTART"
  entry "X-GNOME-Autostart-enabled=true" > "$AUTOSTART/capri.desktop"
  ok "Capri starts with your session"
fi

box "✓ Capri is installed." \
    "" \
    "Open her from your app menu, or press your CyberArch modkey + SPACE."

if ask "Launch her now?" n; then
  setsid -f "$APP/Capri" >/dev/null 2>&1 </dev/null
  ok "Capri is waking up"
fi
