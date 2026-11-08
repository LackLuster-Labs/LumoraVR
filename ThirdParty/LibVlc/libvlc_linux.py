# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
"""Build the Linux video bundle from pinned Debian packages."""
import argparse
import hashlib
import io
import json
import lzma
import gzip
import os
from pathlib import Path
import struct
import sys
import tarfile
import time
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
LOCK = os.path.join(HERE, "libvlc_linux.lock.json")
NATIVE_ROOT = Path(os.environ.get("LUMORA_NATIVE_ROOT", Path(ROOT).parent / "LumoraBuildCache" / "native"))
OUT = str(NATIVE_ROOT / "libvlc-linux-x64")
CACHE = str(NATIVE_ROOT.parent / "cache" / "debian")

SUITE = "bullseye"
ARCHIVES = [
    # archive mirrors still carry retired releases - xlinka
    ("dists/bullseye-security/main", ["https://security.debian.org/debian-security", "https://archive.debian.org/debian-security"]),
    ("dists/bullseye-updates/main", ["https://deb.debian.org/debian", "https://archive.debian.org/debian"]),
    ("dists/bullseye/main", ["https://deb.debian.org/debian", "https://archive.debian.org/debian"]),
]
CONTENTS = ("dists/bullseye/main/Contents-amd64.gz", ["https://deb.debian.org/debian", "https://archive.debian.org/debian"])

ROOT_PACKAGES = ["libvlc5", "libvlccore9", "vlc-plugin-base", "vlc-plugin-video-output"]

# dont load a second copy of the hosts runtime or display stack - xlinka
HOST_SONAMES = {
    "libc.so.6", "libm.so.6", "libdl.so.2", "libpthread.so.0", "librt.so.1", "libresolv.so.2", "libutil.so.1",
    "libanl.so.1", "ld-linux-x86-64.so.2", "libstdc++.so.6", "libgcc_s.so.1", "libz.so.1",
    "libX11.so.6", "libX11-xcb.so.1", "libxcb.so.1", "libXau.so.6", "libXdmcp.so.6", "libXext.so.6",
    "libXfixes.so.3", "libXrender.so.1", "libXi.so.6", "libXrandr.so.2", "libXinerama.so.1", "libXcursor.so.1",
    "libXv.so.1", "libXxf86vm.so.1", "libXss.so.1", "libxshmfence.so.1",
    "libGL.so.1", "libEGL.so.1", "libGLX.so.0", "libGLdispatch.so.0", "libGLESv2.so.2", "libgbm.so.1",
    "libdrm.so.2", "libvulkan.so.1", "libwayland-client.so.0", "libwayland-egl.so.1", "libwayland-cursor.so.0",
    "libasound.so.2", "libpulse.so.0", "libpulse-simple.so.0", "libdbus-1.so.3", "libsystemd.so.0", "libudev.so.1",
}
HOST_PREFIXES = ("libxcb-",)

# * takes the category without its hardware paths - xlinka
PLUGINS = {
    # encrypted assets reach VLC through imem callbacks - xlinka
    "access": ["filesystem", "http", "https", "tcp", "idummy", "concat", "imem"],
    "audio_filter": ["audio_format", "ugly_resampler", "speex_resampler", "samplerate", "scaletempo",
                     "simple_channel_mixer", "trivial_channel_mixer", "remap"],
    "audio_mixer": ["float_mixer", "integer_mixer"],
    "audio_output": ["amem"],
    "codec": ["avcodec", "dav1d", "opus", "vorbis", "flac", "mpg123", "faad", "araw", "lpcm", "aes3", "adpcm",
              "a52", "theora", "ddummy"],
    # avformat drags in protocol libraries none of these demuxers need - xlinka
    "demux": ["mp4", "mkv", "es", "ts", "adaptive", "ogg", "playlist", "wav", "mpgv", "ps", "h26x",
              "vc1", "flacsys", "aiff", "au", "directory_demux", "xa", "voc", "nuv", "pva"],
    "keystore": ["memory_keystore"],
    "misc": ["gnutls", "xml"],
    "packetizer": ["*"],
    "stream_filter": ["cache_read", "cache_block", "prefetch", "inflate", "record", "skiptags"],
    "video_chroma": ["*"],
    "video_filter": ["deinterlace"],
    "video_output": ["vmem"],
}
CHROMA_HARDWARE = ("vaapi", "vdpau", "d3d", "cvpx", "mmal")

TRIPLET_DIRS = ("usr/lib/x86_64-linux-gnu/", "lib/x86_64-linux-gnu/")
PLUGIN_DIR = "usr/lib/x86_64-linux-gnu/vlc/plugins/"


def fetch(url_paths, rel, dest=None, sha256=None):
    if dest and os.path.exists(dest):
        data = open(dest, "rb").read()
        if sha256 is None or hashlib.sha256(data).hexdigest() == sha256:
            return data
    last = None
    for base in url_paths:
        url = f"{base}/{rel}"
        for attempt in range(3):
            try:
                req = urllib.request.Request(url, headers={"User-Agent": "lumora-libvlc-bundle"})
                with urllib.request.urlopen(req, timeout=120) as r:
                    data = r.read()
                if sha256 and hashlib.sha256(data).hexdigest() != sha256:
                    raise IOError(f"sha256 mismatch for {url}")
                if dest:
                    os.makedirs(os.path.dirname(dest), exist_ok=True)
                    open(dest, "wb").write(data)
                return data
            except Exception as e:
                last = e
                if getattr(e, "code", None) == 404:
                    break
                time.sleep(1 + attempt)
    raise IOError(f"could not fetch {rel}: {last}")


def parse_packages(text):
    pkgs = {}
    for stanza in text.split("\n\n"):
        fields, key = {}, None
        for line in stanza.split("\n"):
            if not line:
                continue
            if line[0] in " \t" and key:
                fields[key] += " " + line.strip()
                continue
            key, _, value = line.partition(":")
            fields[key] = value.strip()
        if "Package" in fields and "Filename" in fields:
            pkgs.setdefault(fields["Package"], fields)
    return pkgs


def load_indexes():
    merged = {}
    for dist, bases in ARCHIVES:
        try:
            raw = fetch(bases, f"{dist}/binary-amd64/Packages.xz", os.path.join(CACHE, dist.replace("/", "_") + "_Packages.xz"))
        except IOError as e:
            print(f"  no index {dist}: {e}")
            continue
        for name, fields in parse_packages(lzma.decompress(raw).decode("utf-8", "replace")).items():
            if name not in merged:
                fields["_bases"] = bases
                merged[name] = fields
    return merged


def load_contents():
    raw = fetch(CONTENTS[1], CONTENTS[0], os.path.join(CACHE, "Contents-amd64.gz"))
    owners = {}
    for line in gzip.decompress(raw).decode("utf-8", "replace").splitlines():
        if not line.startswith(TRIPLET_DIRS):
            continue
        path, _, where = line.rpartition(" ")
        path = path.strip()
        name = os.path.basename(path)
        owners.setdefault(name, where.split(",")[0].split("/")[-1])
    return owners


def read_deb(data):
    """data.tar members of a .deb: {path: bytes} for files, {path: target} for symlinks."""
    if data[:8] != b"!<arch>\n":
        raise ValueError("not a deb")
    pos, payload = 8, None
    while pos < len(data):
        name = data[pos:pos + 16].decode().strip()
        size = int(data[pos + 48:pos + 58].decode().strip())
        body = data[pos + 60:pos + 60 + size]
        pos += 60 + size + (size & 1)
        if name.startswith("data.tar"):
            payload = (name, body)
    if payload is None:
        raise ValueError("deb without data.tar")
    name, body = payload
    if name.endswith(".xz"):
        body = lzma.decompress(body)
    elif name.endswith(".gz"):
        body = gzip.decompress(body)
    elif name.endswith(".zst"):
        raise ValueError("zstd data.tar is not supported")
    files, links = {}, {}
    with tarfile.open(fileobj=io.BytesIO(body)) as tar:
        for m in tar.getmembers():
            path = m.name[2:] if m.name.startswith("./") else m.name
            if m.issym():
                links[path] = m.linkname
            elif m.isfile():
                files[path] = tar.extractfile(m).read()
    return files, links


def elf_dynamic(data):
    """(soname, [needed]) of an x86_64 ELF shared object."""
    if data[:4] != b"\x7fELF" or data[4] != 2:
        return None, []
    shoff, = struct.unpack_from("<Q", data, 0x28)
    shentsize, shnum = struct.unpack_from("<HH", data, 0x3A)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, shoff + i * shentsize) for i in range(shnum)]
    dyn = next((s for s in sections if s[1] == 6), None)
    if dyn is None:
        return None, []
    strtab = sections[dyn[6]]
    def string(off):
        start = strtab[4] + off
        return data[start:data.index(b"\0", start)].decode()
    soname, needed = None, []
    for i in range(dyn[5] // 16):
        tag, val = struct.unpack_from("<qQ", data, dyn[4] + i * 16)
        if tag == 0:
            break
        if tag == 1:
            needed.append(string(val))
        elif tag == 14:
            soname = string(val)
    return soname, needed


def is_host(soname):
    return soname in HOST_SONAMES or soname.startswith(HOST_PREFIXES)


class Pool:
    def __init__(self):
        self.files, self.links, self.owner = {}, {}, {}

    def add(self, package, files, links):
        for p, b in files.items():
            self.files[p] = b
            self.owner[p] = package
        self.links.update(links)

    def resolve(self, path, depth=0):
        if path in self.files:
            return path
        if path in self.links and depth < 8:
            target = self.links[path]
            target = target if target.startswith("/") else os.path.normpath(os.path.join(os.path.dirname(path), target)).replace("\\", "/")
            return self.resolve(target.lstrip("/"), depth + 1)
        return None

    def library(self, soname):
        for d in TRIPLET_DIRS:
            real = self.resolve(d + soname)
            if real:
                return real
        return None


def wanted_plugins(pool):
    chosen = []
    for path in sorted(pool.files):
        if not path.startswith(PLUGIN_DIR) or not path.endswith("_plugin.so"):
            continue
        category, _, file = path[len(PLUGIN_DIR):].partition("/")
        name = file[3:-len("_plugin.so")]
        allow = PLUGINS.get(category)
        if not allow:
            continue
        if "*" in allow:
            if any(h in name for h in CHROMA_HARDWARE):
                continue
        elif name not in allow:
            continue
        chosen.append(path)
    return chosen


def close_over(pool, roots):
    """Libraries the roots need, by SONAME; returns (needed sonames -> pool path, missing sonames)."""
    found, missing, queue = {}, set(), list(roots)
    while queue:
        path = queue.pop()
        for soname in elf_dynamic(pool.files[path])[1]:
            if is_host(soname) or soname in found or soname in missing:
                continue
            real = pool.library(soname)
            if real is None:
                missing.add(soname)
                continue
            found[soname] = real
            queue.append(real)
    return found, missing


def download(pool, name, fields, cache):
    rel = fields["Filename"]
    data = fetch(fields["_bases"], rel, os.path.join(cache, os.path.basename(rel)), fields["SHA256"])
    files, links = read_deb(data)
    pool.add(name, files, links)


def resolve_packages(indexes, owners):
    pool, have = Pool(), set()
    todo = list(ROOT_PACKAGES)
    while todo:
        for name in todo:
            if name in have:
                continue
            if name not in indexes:
                raise SystemExit(f"package {name} is not in the {SUITE} indexes")
            print(f"  + {name} {indexes[name]['Version']}")
            download(pool, name, indexes[name], CACHE)
            have.add(name)
        roots = [p for p in ("usr/lib/x86_64-linux-gnu/libvlc.so.5", "usr/lib/x86_64-linux-gnu/libvlccore.so.9") if pool.resolve(p)]
        roots = [pool.resolve(p) for p in roots] + wanted_plugins(pool)
        _, missing = close_over(pool, roots)
        todo = sorted({owners[s] for s in missing if s in owners} - have)
    return pool, sorted(have)


def topo_order(pool, libs):
    deps = {s: [n for n in elf_dynamic(pool.files[p])[1] if n in libs] for s, p in libs.items()}
    order, state = [], {}
    def visit(s):
        if state.get(s) == 2:
            return
        if state.get(s) == 1:
            return
        state[s] = 1
        for d in deps[s]:
            visit(d)
        state[s] = 2
        order.append(s)
    for s in sorted(libs):
        visit(s)
    return order


def build(pool):
    libvlc = pool.resolve("usr/lib/x86_64-linux-gnu/libvlc.so.5")
    core = pool.resolve("usr/lib/x86_64-linux-gnu/libvlccore.so.9")
    if not libvlc or not core:
        raise SystemExit("libvlc or libvlccore missing from the packages")
    plugins = wanted_plugins(pool)
    kept = []
    for p in plugins:
        _, missing = close_over(pool, [p])
        if missing:
            print(f"  - {p[len(PLUGIN_DIR):]} needs {', '.join(sorted(missing))}; left out")
        else:
            kept.append(p)
    libs, missing = close_over(pool, [libvlc, core] + kept)
    if missing:
        raise SystemExit(f"libvlc itself needs libraries that are not in the bundle: {sorted(missing)}")
    libs["libvlc.so.5"] = libvlc
    libs["libvlccore.so.9"] = core

    if os.path.isdir(OUT):
        import shutil
        shutil.rmtree(OUT)
    os.makedirs(os.path.join(OUT, "lib"))
    manifest, total = {}, 0
    for soname, path in libs.items():
        data = pool.files[path]
        open(os.path.join(OUT, "lib", soname), "wb").write(data)
        manifest[f"lib/{soname}"] = hashlib.sha256(data).hexdigest()
        total += len(data)
    for p in kept:
        rel = "plugins/" + p[len(PLUGIN_DIR):]
        dest = os.path.join(OUT, *rel.split("/"))
        os.makedirs(os.path.dirname(dest), exist_ok=True)
        data = pool.files[p]
        open(dest, "wb").write(data)
        manifest[rel] = hashlib.sha256(data).hexdigest()
        total += len(data)
    order = topo_order(pool, libs)
    open(os.path.join(OUT, "lib", "load-order.txt"), "w", newline="\n").write("\n".join(order) + "\n")
    json.dump({"files": manifest}, open(os.path.join(OUT, "manifest.json"), "w", newline="\n"), indent=1, sort_keys=True)
    print(f"bundle: {len(libs)} libraries, {len(kept)} plugins, {total / 1e6:.1f} MB -> {OUT}")


def check():
    """On a Linux x86_64 machine: load the bundle the way LibVlcRuntime does and start libVLC from it."""
    import ctypes
    if not sys.platform.startswith("linux"):
        raise SystemExit("--check runs on Linux only")
    lib = os.path.join(OUT, "lib")
    for soname in open(os.path.join(lib, "load-order.txt")).read().split():
        ctypes.CDLL(os.path.join(lib, soname))
    failed = []
    plugins = os.path.join(OUT, "plugins")
    for dirpath, _, names in os.walk(plugins):
        for n in names:
            if n.endswith("_plugin.so"):
                try:
                    ctypes.CDLL(os.path.join(dirpath, n))
                except OSError as e:
                    failed.append(str(e))
    if failed:
        raise SystemExit("plugins that do not load:\n  " + "\n  ".join(failed))
    os.environ["VLC_PLUGIN_PATH"] = plugins
    vlc = ctypes.CDLL(os.path.join(lib, "libvlc.so.5"))
    vlc.libvlc_new.restype = ctypes.c_void_p
    vlc.libvlc_get_version.restype = ctypes.c_char_p
    argv = (ctypes.c_char_p * 2)(b"--intf=dummy", b"--no-plugins-cache")
    instance = vlc.libvlc_new(2, argv)
    if not instance:
        raise SystemExit("libvlc_new failed")

    class Output(ctypes.Structure):
        pass
    Output._fields_ = [("next", ctypes.POINTER(Output)), ("name", ctypes.c_char_p), ("description", ctypes.c_char_p)]
    vlc.libvlc_audio_output_list_get.restype = ctypes.POINTER(Output)
    vlc.libvlc_audio_output_list_get.argtypes = [ctypes.c_void_p]
    names, node = [], vlc.libvlc_audio_output_list_get(instance)
    while node:
        names.append(node.contents.name.decode())
        node = node.contents.next
    if "amem" not in names:
        raise SystemExit(f"libVLC started but did not find the bundled plugins (audio outputs: {names})")
    print(f"libVLC {vlc.libvlc_get_version().decode()} starts from the bundle; all plugins load")


def main():
    global OUT, CACHE
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--update", action="store_true", help="re-resolve from the Debian indexes and rewrite the lock")
    ap.add_argument("--check", action="store_true", help="Linux only: load the built bundle and start libVLC from it")
    ap.add_argument("--root", type=Path, default=NATIVE_ROOT, help="external native dependency directory")
    ap.add_argument("--cache", type=Path, help="download cache; defaults beside the native directory")
    args = ap.parse_args()
    native_root = args.root.resolve()
    cache = (args.cache or native_root.parent / "cache" / "debian").resolve()
    repo = Path(ROOT).resolve()
    if native_root.is_relative_to(repo) or cache.is_relative_to(repo):
        ap.error("Native dependencies and their cache must be outside the repository.")
    OUT = str(native_root / "libvlc-linux-x64")
    CACHE = str(cache)
    if args.check:
        return check()

    if args.update or not os.path.exists(LOCK):
        print(f"resolving from Debian {SUITE}")
        indexes = load_indexes()
        owners = load_contents()
        pool, names = resolve_packages(indexes, owners)
        lock = {"suite": SUITE, "packages": [
            {"name": n, "version": indexes[n]["Version"], "filename": indexes[n]["Filename"],
             "sha256": indexes[n]["SHA256"], "bases": indexes[n]["_bases"]} for n in names]}
        json.dump(lock, open(LOCK, "w", newline="\n"), indent=1)
        print(f"lock written: {len(names)} packages")
    else:
        lock = json.load(open(LOCK))
        pool = Pool()
        for p in lock["packages"]:
            download(pool, p["name"], {"Filename": p["filename"], "SHA256": p["sha256"], "_bases": p["bases"]}, CACHE)
        print(f"fetched {len(lock['packages'])} pinned packages")
    build(pool)


if __name__ == "__main__":
    sys.exit(main())
