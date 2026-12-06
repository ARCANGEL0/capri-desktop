import os, json, pathlib, shutil
from mcp import tool, serve

@tool("files.read_file", "Read a file's contents", {"type": "object", "properties": {"path": {"type": "string"}}, "required": ["path"]})
def read_file(args):
    p = pathlib.Path(args["path"]).expanduser().resolve()
    if not p.is_file():
        return "Not a file: " + str(p)
    try:
        return p.read_text(errors="replace")[-8000:]
    except Exception as e:
        return str(e)

@tool("files.write_file", "Write or overwrite a file", {"type": "object", "properties": {"path": {"type": "string"}, "content": {"type": "string"}}, "required": ["path", "content"]})
def write_file(args):
    p = pathlib.Path(args["path"]).expanduser().resolve()
    try:
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(args["content"])
        return "Wrote " + str(p) + " (" + str(len(args["content"])) + " bytes)"
    except Exception as e:
        return str(e)

@tool("files.delete_file", "Delete a file (requires approval)", {"type": "object", "properties": {"path": {"type": "string"}}, "required": ["path"]})
def delete_file(args):
    p = pathlib.Path(args["path"]).expanduser().resolve()
    if not p.exists():
        return "Doesn't exist: " + str(p)
    try:
        if p.is_dir():
            shutil.rmtree(str(p))
        else:
            p.unlink()
        return "Deleted " + str(p)
    except Exception as e:
        return str(e)

@tool("files.list_dir", "List a directory's contents", {"type": "object", "properties": {"path": {"type": "string"}}, "required": ["path"]})
def list_dir(args):
    p = pathlib.Path(args["path"]).expanduser().resolve()
    if not p.is_dir():
        return "Not a directory: " + str(p)
    try:
        entries = []
        for child in sorted(p.iterdir()):
            entries.append({"name": child.name, "dir": child.is_dir(), "size": child.stat().st_size if child.is_file() else 0})
        return entries
    except Exception as e:
        return str(e)

@tool("files.search", "Search for files by name pattern", {"type": "object", "properties": {"path": {"type": "string"}, "pattern": {"type": "string"}}, "required": ["path", "pattern"]})
def search(args):
    p = pathlib.Path(args["path"]).expanduser().resolve()
    pattern = args["pattern"]
    try:
        found = [str(f) for f in p.rglob(pattern)][:50]
        return found
    except Exception as e:
        return str(e)

if __name__ == "__main__":
    serve()
