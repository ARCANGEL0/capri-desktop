import subprocess, os, json
from mcp import tool, serve

def run(cmd, timeout=30):
    try:
        r = subprocess.run(cmd, shell=True, capture_output=True, text=True, timeout=timeout)
        return {"stdout": r.stdout[-4000:], "stderr": r.stderr[-2000:], "code": r.returncode}
    except subprocess.TimeoutExpired:
        return {"error": "Command timed out", "code": -1}
    except Exception as e:
        return {"error": str(e), "code": -1}

@tool("system.run_command", "Run a shell command (requires approval for destructive/root ops)", {"type": "object", "properties": {"command": {"type": "string"}, "root": {"type": "boolean", "description": "Run with sudo"}}, "required": ["command"]})
def run_command(args):
    cmd = args["command"]
    if args.get("root"):
        cmd = "sudo " + cmd
    return run(cmd)

@tool("system.systemctl", "Control a systemd service", {"type": "object", "properties": {"action": {"type": "string", "enum": ["start", "stop", "restart", "status", "enable", "disable"]}, "unit": {"type": "string"}}, "required": ["action", "unit"]})
def systemctl(args):
    return run("systemctl --user " + args["action"] + " " + args["unit"])

@tool("system.pkg_install", "Install a package with pacman or yay", {"type": "object", "properties": {"package": {"type": "string"}, "manager": {"type": "string", "enum": ["pacman", "yay", "paru"]}}, "required": ["package"]})
def pkg_install(args):
    mgr = args.get("manager", "yay")
    return run(mgr + " -S --noconfirm " + args["package"], timeout=300)

@tool("system.pkg_search", "Search for a package", {"type": "object", "properties": {"query": {"type": "string"}}, "required": ["query"]})
def pkg_search(args):
    return run("yay -Ss " + args["query"])

@tool("system.read_log", "Read recent journalctl logs", {"type": "object", "properties": {"unit": {"type": "string"}, "lines": {"type": "integer"}}, "required": ["unit"]})
def read_log(args):
    lines = args.get("lines", 50)
    return run("journalctl --user -u " + args["unit"] + " -n " + str(lines) + " --no-pager")

@tool("system.list_services", "List running systemd user services", {"type": "object", "properties": {}})
def list_services(args):
    return run("systemctl --user list-units --type=service --state=running --no-pager")

@tool("system.disk_usage", "Show disk usage", {"type": "object", "properties": {}})
def disk_usage(args):
    return run("df -h / /home")

@tool("system.memory", "Show memory usage", {"type": "object", "properties": {}})
def memory(args):
    return run("free -h")

@tool("system.processes", "List top processes by CPU", {"type": "object", "properties": {"count": {"type": "integer"}}})
def processes(args):
    n = args.get("count", 15)
    return run("ps aux --sort=-%cpu | head -" + str(n + 1))

@tool("system.network", "Show network status", {"type": "object", "properties": {}})
def network(args):
    return run("ip addr show | grep -E 'inet |UP|DOWN'")

if __name__ == "__main__":
    serve()
