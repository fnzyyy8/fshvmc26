# Folder paket satu proyek: di folder proyek, di volume Docker, atau di dalam image.
# Argumen: "daftar" <folder proyek> <kunci terakhir>, atau "ambil" <folder proyek> dengan daftar path di stdin.
# Dijalankan sebagai root, karena volume Docker hanya bisa dibaca root. Tidak menulis apa pun.
import filecmp, hashlib, io, json, os, stat, subprocess, sys, tarfile

mode, root = sys.argv[1], sys.argv[2].rstrip("/")
MANIFEST = {"node_modules": ["package.json"], "vendor": ["composer.json"],
            ".venv": ["requirements.txt", "pyproject.toml"], "venv": ["requirements.txt", "pyproject.toml"]}
NOISE = {".cache", ".vite", ".vite-temp", "__pycache__"}  # berubah terus dan tidak dibaca IDE
join = os.path.join


def filled(d):
    try:
        with os.scandir(d) as it:
            return any(True for _ in it)
    except OSError:
        return False


def plain(base, path):
    """Folder di dalam container, atau None jika lewat tautan: tujuannya bisa di luar container."""
    d = base
    for part in path.strip("/").split("/"):
        d = join(d, part)
        if part == ".." or os.path.islink(d):
            return None
    return d if os.path.isdir(d) else None


def local():
    found, manifests = {}, {}
    for d, subs, files in os.walk(root):
        rel = os.path.relpath(d, root)
        rel = "" if rel == "." else rel + "/"
        for f in files:
            if f in ("package.json", "composer.json", "requirements.txt", "pyproject.toml"):
                manifests.setdefault(f, []).append(rel)
        for n in list(subs):
            if n == ".git":
                subs.remove(n)
            elif n == "node_modules" or n == "vendor" and "composer.json" in files or n in (".venv", "venv") and os.path.isfile(join(d, n, "pyvenv.cfg")):
                subs.remove(n)
                if not os.path.islink(join(d, n)):
                    found[rel + n] = join(d, n)
    return found, manifests


def containers():
    try:
        label = "com.docker.compose.project.working_dir"
        ids = subprocess.run(["docker", "ps", "-aq", "--filter", "label=" + label], capture_output=True, text=True, timeout=25).stdout.split()
        if not ids:
            return []
        every = json.loads(subprocess.run(["docker", "inspect"] + ids, capture_output=True, text=True, timeout=25).stdout or "[]")
        mine = [c for c in every if (c["Config"]["Labels"].get(label, "") + "/").startswith(root + "/")]
        return sorted(mine, key=lambda c: (not c["State"]["Running"], c["Name"]))
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError):
        return []


def sources():
    found, manifests = local()
    inside = {}
    for c in containers():
        mounts = c.get("Mounts") or []
        binds = [(m["Destination"].rstrip("/"), os.path.relpath(m["Source"], root)) for m in mounts
                 if m["Type"] == "bind" and (m["Source"] + "/").startswith(root + "/")]
        binds.sort(key=lambda b: -len(b[0]))

        def project_path(path):
            for to, rel in binds:
                if (path + "/").startswith(to + "/"):
                    return os.path.normpath(join(rel, path[len(to):].strip("/")))
            return None

        for m in mounts:
            at = m["Destination"].rstrip("/")
            rel = project_path(at) if m["Type"] == "volume" and os.path.basename(at) in MANIFEST else None
            if rel and not rel.startswith("..") and filled(m["Source"]):
                inside.setdefault(rel, m["Source"])
        # Kodenya disalin ke image saat build, jadi folder kerjanya dikenali dari file daftar paket yang isinya sama.
        work = c["Config"].get("WorkingDir") or ""
        pid = c["State"].get("Pid") or 0
        if pid and work.strip("/") and project_path(work) is None:
            base = "/proc/%d/root" % pid
            for name, files in MANIFEST.items():
                d = plain(base, work + "/" + name)
                if not d or not filled(d):
                    continue
                for f in files:
                    theirs = join(os.path.dirname(d), f)
                    if not os.path.isfile(theirs) or os.path.islink(theirs):
                        continue
                    for rel in manifests.get(f, []):
                        try:
                            if filecmp.cmp(theirs, join(root, rel, f), False):
                                inside.setdefault(rel + name, d)
                        except OSError:
                            pass
    found = {rel: src for rel, src in found.items() if filled(src)}
    found.update(inside)
    # Folder paket di dalam folder paket lain sudah termasuk induknya.
    return {rel: src for rel, src in found.items() if not any(rel.startswith(o + "/") for o in found)}


def place(found, rel):
    for r, src in found.items():
        if rel == r or rel.startswith(r + "/"):
            return src + rel[len(r):]
    return None


def scan(found):
    for top, src in sorted(found.items()):
        yield ("d", 0, "0", top, "")
        stack = [(top, src)]
        while stack:
            rel, d = stack.pop()
            try:
                entries = sorted(os.scandir(d), key=lambda e: e.name)
            except OSError:
                continue
            for e in entries:
                name = rel + "/" + e.name
                try:
                    if e.is_symlink():
                        to = os.readlink(e.path)
                        to = None if to.startswith("/") else os.path.normpath(join(rel, to))
                        if to and to != "." and not to.startswith("..") and not name.startswith(to + "/") and os.path.isdir(place(found, to) or join(root, to)):
                            yield ("l", 0, "0", name, to)
                    elif e.is_dir(follow_symlinks=False):
                        if e.name not in NOISE:
                            stack.append((name, e.path))
                    elif e.is_file(follow_symlinks=False):
                        s = e.stat(follow_symlinks=False)
                        yield ("f", s.st_size, "%d.%09d" % (s.st_mtime_ns // 10**9, s.st_mtime_ns % 10**9), name, "")
                except OSError:
                    pass


found = sources()
out = sys.stdout.buffer
if mode == "daftar":
    rows = [os.fsencode("%s\t%s\t%s\t%s\t%s" % r) for r in scan(found)]
    key = hashlib.sha1(b"\0".join(rows)).hexdigest()
    out.write(key.encode() + b"\0")
    if key == (sys.argv[3] if len(sys.argv) > 3 else ""):
        out.write(b"SAMA\0")
    else:
        out.write(b"".join(r + b"\0" for r in rows))
    out.write(b"@@END\0")
else:
    wanted = [os.fsdecode(x) for x in sys.stdin.buffer.read().split(b"\0") if x]
    with tarfile.open(fileobj=out, mode="w|", format=tarfile.PAX_FORMAT, bufsize=1 << 18) as tar:
        for rel in wanted:
            path = place(found, rel)
            if path is None or ".." in rel.split("/"):
                continue
            try:
                with open(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), "rb") as f:
                    s = os.fstat(f.fileno())
                    if not stat.S_ISREG(s.st_mode):
                        continue
                    info = tarfile.TarInfo("./" + rel)
                    info.mtime = s.st_mtime_ns / 1e9
                    data = f.read()
            except OSError:
                continue
            info.size = len(data)
            tar.addfile(info, io.BytesIO(data))
