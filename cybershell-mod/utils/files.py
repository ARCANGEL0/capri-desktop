import os, pathlib, shutil, subprocess
from mcp import tool


def path(value):
    return pathlib.Path(os.path.expandvars(value)).expanduser().resolve()


@tool("read_file", "Read a text file. start and length pick a slice in characters.",
      {"type": "object", "properties": {"path": {"type": "string"}, "start": {"type": "integer"}, "length": {"type": "integer"}}, "required": ["path"]})
def read_file(args):
    p = path(args["path"])
    text = p.read_text(errors="replace")
    start = max(0, int(args.get("start", 0)))
    return text[start:start + max(1, min(int(args.get("length", 9000)), 9000))]


@tool("write_file", "Create or overwrite a file. append true adds to the end.",
      {"type": "object", "properties": {"path": {"type": "string"}, "content": {"type": "string"}, "append": {"type": "boolean"}}, "required": ["path", "content"]})
def write_file(args):
    p = path(args["path"])
    p.parent.mkdir(parents=True, exist_ok=True)
    with open(p, "a" if args.get("append") else "w") as f:
        f.write(args["content"])
    return "Wrote %d characters to %s" % (len(args["content"]), p)


@tool("edit_file", "Replace one exact piece of text in a file.",
      {"type": "object", "properties": {"path": {"type": "string"}, "old": {"type": "string"}, "new": {"type": "string"}}, "required": ["path", "old", "new"]})
def edit_file(args):
    p = path(args["path"])
    text = p.read_text()
    count = text.count(args["old"])
    if count != 1:
        raise RuntimeError("The text to replace appears %d times; it must appear once." % count)
    p.write_text(text.replace(args["old"], args["new"]))
    return "Edited " + str(p)


@tool("trash", "Move a file or folder to the trash (recoverable).",
      {"type": "object", "properties": {"path": {"type": "string"}}, "required": ["path"]})
def trash(args):
    p = path(args["path"])
    if not p.exists():
        raise RuntimeError("Nothing at " + str(p))
    if subprocess.run(["gio", "trash", str(p)], capture_output=True).returncode == 0:
        return "Trashed " + str(p)
    bin_dir = pathlib.Path.home() / ".local/share/Trash/files"
    bin_dir.mkdir(parents=True, exist_ok=True)
    shutil.move(str(p), str(bin_dir / p.name))
    return "Trashed " + str(p)


@tool("list_dir", "List a folder.", {"type": "object", "properties": {"path": {"type": "string"}}, "required": ["path"]})
def list_dir(args):
    p = path(args["path"])
    return [{"name": c.name + ("/" if c.is_dir() else ""), "size": c.stat().st_size if c.is_file() else None}
            for c in sorted(p.iterdir())[:300]]


@tool("find_files", "Find files under a folder by name pattern like *.md, or by text inside with contains.",
      {"type": "object", "properties": {"path": {"type": "string"}, "pattern": {"type": "string"}, "contains": {"type": "string"}}, "required": ["path"]})
def find_files(args):
    root = str(path(args["path"]))
    if args.get("contains"):
        r = subprocess.run(["rg", "-l", "--max-count", "1", args["contains"], root] + (["-g", args["pattern"]] if args.get("pattern") else []),
                           capture_output=True, text=True, timeout=60)
        return r.stdout.splitlines()[:100]
    return [str(f) for f in pathlib.Path(root).rglob(args.get("pattern") or "*")][:100]
