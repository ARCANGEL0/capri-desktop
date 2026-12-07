import shlex, subprocess
from mcp import tool


def run(argv, timeout=60, shell=False, stdin=None):
    try:
        r = subprocess.run(argv, shell=shell, capture_output=True, text=True, timeout=timeout, input=stdin)
        out = {"code": r.returncode, "stdout": r.stdout[-6000:]}
        if r.stderr.strip():
            out["stderr"] = r.stderr[-2000:]
        return out
    except subprocess.TimeoutExpired:
        return {"code": -1, "error": "timed out after %ds" % timeout}


@tool("run", "Run a shell command and return its output. root true runs it with pkexec, which asks the user for their password on screen.",
      {"type": "object", "properties": {"command": {"type": "string"}, "root": {"type": "boolean"}, "timeout": {"type": "integer"}}, "required": ["command"]})
def run_command(args):
    timeout = max(1, min(int(args.get("timeout", 60)), 900))
    if args.get("root"):
        return run(["pkexec", "sh", "-c", args["command"]], timeout)
    return run(args["command"], timeout, shell=True)


@tool("service", "Start, stop, restart, enable, disable or check a systemd service. scope user or system.",
      {"type": "object", "properties": {"action": {"type": "string", "enum": ["start", "stop", "restart", "status", "enable", "disable"]},
                                        "unit": {"type": "string"}, "scope": {"type": "string", "enum": ["user", "system"]}}, "required": ["action", "unit"]})
def service(args):
    argv = ["systemctl", "--no-pager"]
    if args.get("scope", "user") == "user":
        argv.insert(1, "--user")
    elif args["action"] != "status":
        argv = ["pkexec"] + argv
    return run(argv + [args["action"], args["unit"]], 120)


@tool("journal", "Read recent logs. unit optional; scope user or system; grep filters lines.",
      {"type": "object", "properties": {"unit": {"type": "string"}, "scope": {"type": "string", "enum": ["user", "system"]}, "lines": {"type": "integer"},
                                        "grep": {"type": "string"}}})
def journal(args):
    argv = ["journalctl", "--no-pager", "-n", str(max(1, min(int(args.get("lines", 80)), 500)))]
    if args.get("scope", "user") == "user":
        argv.append("--user")
    if args.get("unit"):
        argv += ["-u", args["unit"]]
    if args.get("grep"):
        argv += ["-g", args["grep"]]
    return run(argv, 30)


@tool("packages", "Search, install, remove or upgrade packages. Uses yay or paru for AUR, pacman through pkexec otherwise.",
      {"type": "object", "properties": {"action": {"type": "string", "enum": ["search", "install", "remove", "upgrade", "info"]},
                                        "names": {"type": "string"}}, "required": ["action"]})
def packages(args):
    names = shlex.split(args.get("names", ""))
    helper = next((h for h in ("yay", "paru") if subprocess.run(["which", h], capture_output=True).returncode == 0), None)
    action = args["action"]
    if action == "search":
        return run([helper or "pacman", "-Ss"] + names, 60)
    if action == "info":
        return run(["pacman", "-Si"] + names, 30)
    flag = {"install": "-S", "remove": "-Rns", "upgrade": "-Syu"}[action]
    if helper and action != "remove":
        return run([helper, flag, "--noconfirm", "--sudoloop"] + names, 1800)
    return run(["pkexec", "pacman", flag, "--noconfirm"] + names, 1800)


@tool("system_info", "CPU, memory, disk, battery, network and top processes in one look.")
def system_info(args):
    return run("uptime; free -h; df -h / /home 2>/dev/null; cat /sys/class/power_supply/BAT*/capacity 2>/dev/null;"
               " ip -brief addr; ps -eo pid,pcpu,pmem,comm --sort=-pcpu | head -12", 20, shell=True)
