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

# rtsp only opens through the live555 module and debian stopped building it after buster. busters last build has the
# same 3.0 plugin ABI and only calls into libvlccore for things the bullseye one exports, so it comes from there with
# its own live555 libraries, kept apart under a buster prefix so nothing of bullseye gets replaced - xlinka
LIVE555_SUITE = "buster"
LIVE555_ARCHIVES = [
    ("dists/buster/updates/main", ["https://archive.debian.org/debian-security"]),
    ("dists/buster/main", ["https://archive.debian.org/debian"]),
]
LIVE555_PACKAGES = ["vlc-plugin-base", "liblivemedia64", "libgroupsock8", "libbasicusageenvironment1", "libusageenvironment3"]
LIVE555_PREFIX = "buster/"
LIVE555_PLUGIN = "access/liblive555_plugin.so"

# licence texts the debian copyright files point at, shipped beside them - xlinka
LICENCE_PACKAGE = "base-files"
LICENCE_TEXTS = ["LGPL-2.1", "LGPL-3", "GPL-2", "GPL-3"]

# subtitles are drawn with fontconfig fonts and a bare host or runtime can have none, so one sans family ships in
# fonts/ with a fonts.conf that reads the hosts own setup first - xlinka
FONT_PACKAGE = "fonts-dejavu-core"
FONT_DIR = "usr/share/fonts/truetype/dejavu/"
FONT_FILES = ["DejaVuSans.ttf", "DejaVuSans-Bold.ttf"]
FONTS_CONF = """<?xml version="1.0"?>
<!DOCTYPE fontconfig SYSTEM "urn:fontconfig:fonts.dtd">
<fontconfig>
  <include ignore_missing="yes">/etc/fonts/fonts.conf</include>
  <dir prefix="relative">.</dir>
  <cachedir prefix="xdg">fontconfig</cachedir>
</fontconfig>
"""

# what --check and the export insist on, without these a picked subtitle track shows nothing - xlinka
SUBTITLE_FILES = ["plugins/codec/libsubsdec_plugin.so", "plugins/codec/libsubsusf_plugin.so", "plugins/codec/libsubstx3g_plugin.so",
                  "plugins/codec/liblibass_plugin.so", "plugins/codec/libwebvtt_plugin.so", "plugins/codec/libcc_plugin.so",
                  "plugins/codec/libdvbsub_plugin.so", "plugins/codec/libscte27_plugin.so", "plugins/codec/libspudec_plugin.so",
                  "plugins/demux/libsubtitle_plugin.so", "plugins/text_renderer/libfreetype_plugin.so",
                  "plugins/video_filter/libblend_plugin.so", "fonts/fonts.conf", "fonts/DejaVuSans.ttf", "fonts/DejaVuSans-Bold.ttf"]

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
    # encrypted assets reach VLC through imem callbacks, the stream input is access_imem, plain imem is the old raw one
    # rtp, udp and sdp carry the live sources the windows build opens too, live555 is rtsp - xlinka
    "access": ["filesystem", "http", "https", "tcp", "idummy", "access_concat", "imem", "access_imem",
               "rtp", "udp", "sdp", "access_mms", "rist", "live555"],
    "audio_filter": ["audio_format", "ugly_resampler", "speex_resampler", "samplerate", "scaletempo",
                     "simple_channel_mixer", "trivial_channel_mixer", "remap"],
    "audio_mixer": ["float_mixer", "integer_mixer"],
    "audio_output": ["amem"],
    # subtitles, text tracks, the ass renderer, bitmap tracks, closed captions and teletext, same set as windows - xlinka
    "codec": ["avcodec", "dav1d", "opus", "vorbis", "flac", "mpg123", "faad", "araw", "lpcm", "aes3", "adpcm",
              "a52", "theora", "ddummy", "rtpvideo",
              "subsdec", "subsusf", "substx3g", "webvtt", "ttml", "libass", "cc", "dvbsub", "scte27", "spudec",
              "cvdsub", "svcdsub", "textst", "stl", "zvbi", "aribsub"],
    # avformat drags in protocol libraries none of these demuxers need - xlinka
    # asf is also what live555 hands windows media rtsp streams to, mjpeg is the plain http camera feed - xlinka
    "demux": ["mp4", "mkv", "es", "ts", "adaptive", "ogg", "playlist", "wav", "mpgv", "ps", "h26x",
              "vc1", "flacsys", "aiff", "au", "directory_demux", "xa", "voc", "nuv", "pva", "avi", "asf", "mjpeg",
              "subtitle", "vobsub", "demux_stl"],
    "keystore": ["memory_keystore"],
    "misc": ["gnutls", "xml"],
    "packetizer": ["*"],
    "stream_filter": ["cache_read", "cache_block", "prefetch", "inflate", "record", "skiptags"],
    # subtitle text is drawn by freetype and blended into the decoded picture before vmem hands it over - xlinka
    "text_renderer": ["freetype"],
    "video_chroma": ["*"],
    "video_filter": ["deinterlace", "blend", "scale"],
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


def elf_symbols(data):
    """(defined names, unversioned undefined names, binds now) from the dynamic symbol table."""
    shoff, = struct.unpack_from("<Q", data, 0x28)
    shentsize, shnum = struct.unpack_from("<HH", data, 0x3A)
    sections = [struct.unpack_from("<IIQQQQIIQQ", data, shoff + i * shentsize) for i in range(shnum)]
    dynsym = next((s for s in sections if s[1] == 11), None)
    versym = next((s for s in sections if s[1] == 0x6fffffff), None)
    dyn = next((s for s in sections if s[1] == 6), None)
    defined, undefined, now = set(), set(), False
    if dyn is not None:
        for i in range(dyn[5] // 16):
            tag, val = struct.unpack_from("<qQ", data, dyn[4] + i * 16)
            if tag == 0:
                break
            if (tag == 30 and val & 0x8) or (tag == 0x6ffffffb and val & 0x1):
                now = True
    if dynsym is None:
        return defined, undefined, now
    strtab = sections[dynsym[6]]
    for i in range(1, dynsym[5] // 24):
        name_off, info, _, shndx = struct.unpack_from("<IBBH", data, dynsym[4] + i * 24)
        start = strtab[4] + name_off
        name = data[start:data.index(b"\0", start)].decode()
        bind, kind = info >> 4, info & 0xF
        if not name or kind in (3, 4):
            continue
        if shndx != 0:
            if bind in (1, 2):
                defined.add(name)
        elif bind == 1:
            version = struct.unpack_from("<H", data, versym[4] + i * 2)[0] & 0x7FFF if versym else 1
            if version <= 1:
                undefined.add(name)
    return defined, undefined, now


# a library can call into a sibling it never lists as needed (libtheoraenc into libtheoradec). the game loads each
# library by itself with local symbols, so such a sibling has to be loaded first and with global symbols, and a
# library that binds at load time fails outright otherwise. returns the load-time edges and every provider - xlinka
def orphan_providers(pool, libs):
    symbols = {s: elf_symbols(pool.files[p]) for s, p in libs.items()}
    needs = {s: [n for n in elf_dynamic(pool.files[p])[1] if n in libs] for s, p in libs.items()}
    def closure(s, seen):
        if s in seen:
            return seen
        seen.add(s)
        for n in needs[s]:
            closure(n, seen)
        return seen
    edges, providers = {}, set()
    for s in libs:
        reach = closure(s, set())
        have = set().union(*(symbols[r][0] for r in reach))
        for name in symbols[s][1] - have:
            for other in libs:
                if other not in reach and name in symbols[other][0]:
                    providers.add(other)
                    if symbols[s][2]:
                        edges.setdefault(s, set()).add(other)
    return edges, providers


def is_host(soname):
    return soname in HOST_SONAMES or soname.startswith(HOST_PREFIXES)


class Pool:
    def __init__(self):
        self.files, self.links, self.owner = {}, {}, {}

    def add(self, package, files, links, prefix=""):
        for p, b in files.items():
            self.files[prefix + p] = b
            self.owner[prefix + p] = package
        for p, target in links.items():
            self.links[prefix + p] = "/" + prefix + target.lstrip("/") if target.startswith("/") else target

    def resolve(self, path, depth=0):
        if path in self.files:
            return path
        if path in self.links and depth < 8:
            target = self.links[path]
            target = target if target.startswith("/") else os.path.normpath(os.path.join(os.path.dirname(path), target)).replace("\\", "/")
            return self.resolve(target.lstrip("/"), depth + 1)
        return None

    def library(self, soname):
        for d in TRIPLET_DIRS + tuple(LIVE555_PREFIX + t for t in TRIPLET_DIRS):
            real = self.resolve(d + soname)
            if real:
                return real
        return None

    # a packages doc folder can itself be a link to its source siblings folder - xlinka
    def doc(self, prefix, package, name):
        path = f"{prefix}usr/share/doc/{package}"
        target = self.links.get(path)
        if target:
            path = (target if target.startswith("/") else os.path.normpath(os.path.join(os.path.dirname(path), target)).replace("\\", "/")).lstrip("/")
        return self.resolve(f"{path}/{name}")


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
    live555 = LIVE555_PREFIX + PLUGIN_DIR + LIVE555_PLUGIN
    if live555 in pool.files:
        chosen.append(live555)
    return chosen


def plugin_rel(path):
    if path.startswith(LIVE555_PREFIX):
        path = path[len(LIVE555_PREFIX):]
    return "plugins/" + path[len(PLUGIN_DIR):]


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


def download(pool, name, fields, cache, prefix=""):
    rel = fields["Filename"]
    data = fetch(fields["_bases"], rel, os.path.join(cache, os.path.basename(rel)), fields["SHA256"])
    files, links = read_deb(data)
    pool.add(name, files, links, prefix)


def load_live555(pool):
    merged = {}
    for dist, bases in LIVE555_ARCHIVES:
        raw = fetch(bases, f"{dist}/binary-amd64/Packages.xz", os.path.join(CACHE, dist.replace("/", "_") + "_Packages.xz"))
        for name, fields in parse_packages(lzma.decompress(raw).decode("utf-8", "replace")).items():
            if name in LIVE555_PACKAGES and name not in merged:
                fields["_bases"] = bases
                merged[name] = fields
    for name in LIVE555_PACKAGES:
        if name not in merged:
            raise SystemExit(f"package {name} is not in the {LIVE555_SUITE} indexes")
        print(f"  + {LIVE555_SUITE} {name} {merged[name]['Version']}")
        download(pool, name, merged[name], CACHE, LIVE555_PREFIX)
    return merged


def resolve_packages(indexes, owners):
    pool, have = Pool(), set()
    todo = list(ROOT_PACKAGES) + [LICENCE_PACKAGE, FONT_PACKAGE]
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


def topo_order(pool, libs, edges):
    deps = {s: [n for n in elf_dynamic(pool.files[p])[1] if n in libs] for s, p in libs.items()}
    for s, providers in edges.items():
        deps[s] += sorted(providers)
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
    at = {s: i for i, s in enumerate(order)}
    for s, providers in edges.items():
        for p in providers:
            if at[p] > at[s]:
                raise SystemExit(f"{s} binds at load time against {p}, which needs it in turn; no load order works")
    return order


def select(pool, quiet=False):
    libvlc = pool.resolve("usr/lib/x86_64-linux-gnu/libvlc.so.5")
    core = pool.resolve("usr/lib/x86_64-linux-gnu/libvlccore.so.9")
    if not libvlc or not core:
        raise SystemExit("libvlc or libvlccore missing from the packages")
    plugins = wanted_plugins(pool)
    kept = []
    for p in plugins:
        _, missing = close_over(pool, [p])
        if missing:
            if not quiet:
                print(f"  - {plugin_rel(p)} needs {', '.join(sorted(missing))}; left out")
        else:
            kept.append(p)
    libs, missing = close_over(pool, [libvlc, core] + kept)
    if missing:
        raise SystemExit(f"libvlc itself needs libraries that are not in the bundle: {sorted(missing)}")
    libs["libvlc.so.5"] = libvlc
    libs["libvlccore.so.9"] = core
    fonts = [pool.resolve(FONT_DIR + name) for name in FONT_FILES]
    if None in fonts:
        raise SystemExit(f"{FONT_PACKAGE} is missing {FONT_FILES}")
    shipped = sorted({(LIVE555_PREFIX if p.startswith(LIVE555_PREFIX) else "", pool.owner[p]) for p in list(libs.values()) + kept + fonts})
    return libs, kept, shipped


# packages whose doc folder only links to another packages folder, that package carries the copyright file - xlinka
def doc_packages(pool, shipped):
    wanted = set()
    for prefix, package in shipped:
        if pool.doc(prefix, package, "copyright") is None:
            target = pool.links.get(f"{prefix}usr/share/doc/{package}")
            if prefix or not target:
                raise SystemExit(f"no copyright file for {package}")
            wanted.add(os.path.basename(target.rstrip("/")))
    return wanted


def build(pool, lock):
    libs, kept, shipped = select(pool)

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
        rel = plugin_rel(p)
        dest = os.path.join(OUT, *rel.split("/"))
        os.makedirs(os.path.dirname(dest), exist_ok=True)
        data = pool.files[p]
        open(dest, "wb").write(data)
        manifest[rel] = hashlib.sha256(data).hexdigest()
        total += len(data)
    os.makedirs(os.path.join(OUT, "fonts"))
    for name in FONT_FILES:
        data = pool.files[pool.resolve(FONT_DIR + name)]
        open(os.path.join(OUT, "fonts", name), "wb").write(data)
        manifest[f"fonts/{name}"] = hashlib.sha256(data).hexdigest()
        total += len(data)
    data = FONTS_CONF.encode()
    open(os.path.join(OUT, "fonts", "fonts.conf"), "wb").write(data)
    manifest["fonts/fonts.conf"] = hashlib.sha256(data).hexdigest()

    # each shipped packages own copyright file plus the licence texts those files point at - xlinka
    os.makedirs(os.path.join(OUT, "licenses"))
    for prefix, package in shipped:
        found = pool.doc(prefix, package, "copyright")
        if found is None:
            raise SystemExit(f"no copyright file for {package}")
        rel = f"licenses/{package}{'-' + LIVE555_SUITE if prefix else ''}.copyright"
        data = pool.files[found]
        open(os.path.join(OUT, *rel.split("/")), "wb").write(data)
        manifest[rel] = hashlib.sha256(data).hexdigest()
    for name in LICENCE_TEXTS:
        found = pool.resolve(f"usr/share/common-licenses/{name}")
        if found is None:
            raise SystemExit(f"no {name} text in {LICENCE_PACKAGE}")
        rel = f"licenses/{name}.txt"
        data = pool.files[found]
        open(os.path.join(OUT, *rel.split("/")), "wb").write(data)
        manifest[rel] = hashlib.sha256(data).hexdigest()
    versions = {(LIVE555_PREFIX, p["name"]): p["version"] for p in lock.get("live555", {}).get("packages", [])}
    versions.update({("", p["name"]): p["version"] for p in lock["packages"]})
    lines = ["Unmodified binaries from these Debian packages. The source of each is in the Debian archive under",
             "the same package version, https://snapshot.debian.org", ""]
    lines += [f"{package} {versions.get((prefix, package), '?')} ({LIVE555_SUITE if prefix else SUITE})" for prefix, package in shipped]
    data = ("\n".join(lines) + "\n").encode()
    open(os.path.join(OUT, "licenses", "SOURCE-libvlc.txt"), "wb").write(data)
    manifest["licenses/SOURCE-libvlc.txt"] = hashlib.sha256(data).hexdigest()
    edges, providers = orphan_providers(pool, libs)
    order = topo_order(pool, libs, edges)
    open(os.path.join(OUT, "lib", "load-order.txt"), "w", newline="\n").write("\n".join(order) + "\n")
    open(os.path.join(OUT, "lib", "global.txt"), "w", newline="\n").write("".join(f"{s}\n" for s in order if s in providers))
    json.dump({"files": manifest}, open(os.path.join(OUT, "manifest.json"), "w", newline="\n"), indent=1, sort_keys=True)
    print(f"bundle: {len(libs)} libraries ({len(providers)} global: {', '.join(sorted(providers))}), {len(kept)} plugins, {total / 1e6:.1f} MB -> {OUT}")


def check():
    """On a Linux x86_64 machine: load the bundle the way LibVlcRuntime does and start libVLC from it."""
    import ctypes
    if not sys.platform.startswith("linux"):
        raise SystemExit("--check runs on Linux only")
    lib = os.path.join(OUT, "lib")
    # NativeLibrary.Load is a lazy local dlopen and ctypes always binds now, so this goes through dlopen itself - xlinka
    libdl = ctypes.CDLL("libdl.so.2")
    libdl.dlopen.restype = ctypes.c_void_p
    libdl.dlopen.argtypes = [ctypes.c_char_p, ctypes.c_int]
    libdl.dlerror.restype = ctypes.c_char_p
    listed = os.path.join(lib, "global.txt")
    shared = set(open(listed).read().split()) if os.path.exists(listed) else set()
    unloaded = []
    for soname in open(os.path.join(lib, "load-order.txt")).read().split():
        if not libdl.dlopen(os.path.join(lib, soname).encode(), 0x1 | (0x100 if soname in shared else 0)):
            unloaded.append(libdl.dlerror().decode(errors="replace"))
    if unloaded:
        raise SystemExit("bundled libraries that do not load:\n  " + "\n  ".join(unloaded))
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
    if not os.path.exists(os.path.join(plugins, *LIVE555_PLUGIN.split("/"))):
        raise SystemExit("the bundle has no rtsp module, the lock is missing its live555 packages")
    lacking = [p for p in SUBTITLE_FILES if not os.path.exists(os.path.join(OUT, *p.split("/")))]
    if lacking:
        raise SystemExit("the bundle cannot draw subtitles, missing " + ", ".join(lacking))
    os.environ["VLC_PLUGIN_PATH"] = plugins
    os.environ["FONTCONFIG_FILE"] = os.path.join(OUT, "fonts", "fonts.conf")
    vlc = ctypes.CDLL(os.path.join(lib, "libvlc.so.5"))
    vlc.libvlc_new.restype = ctypes.c_void_p
    vlc.libvlc_get_version.restype = ctypes.c_char_p
    argv = (ctypes.c_char_p * 2)(b"--intf=dummy", b"--no-plugins-cache")
    instance = vlc.libvlc_new(2, argv)
    if not instance:
        raise SystemExit("libvlc_new failed")

    class Output(ctypes.Structure):
        pass
    Output._fields_ = [("name", ctypes.c_char_p), ("description", ctypes.c_char_p), ("next", ctypes.POINTER(Output))]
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

    def pinned(fields):
        return {"name": fields["Package"], "version": fields["Version"], "filename": fields["Filename"],
                "sha256": fields["SHA256"], "bases": fields["_bases"]}

    if args.update or not os.path.exists(LOCK):
        print(f"resolving from Debian {SUITE}")
        indexes = load_indexes()
        owners = load_contents()
        pool, names = resolve_packages(indexes, owners)
        live555 = load_live555(pool)
        for name in sorted(doc_packages(pool, select(pool, quiet=True)[2]) - set(names)):
            if name not in indexes:
                raise SystemExit(f"package {name} is not in the {SUITE} indexes")
            print(f"  + {name} {indexes[name]['Version']} (copyright)")
            download(pool, name, indexes[name], CACHE)
            names.append(name)
        names.sort()
        lock = {"suite": SUITE, "packages": [pinned(indexes[n]) for n in names],
                "live555": {"suite": LIVE555_SUITE, "packages": [pinned(live555[n]) for n in LIVE555_PACKAGES]}}
        json.dump(lock, open(LOCK, "w", newline="\n"), indent=1)
        print(f"lock written: {len(names)} packages, {len(LIVE555_PACKAGES)} from {LIVE555_SUITE}")
    else:
        lock = json.load(open(LOCK))
        pool = Pool()
        for p in lock["packages"]:
            download(pool, p["name"], {"Filename": p["filename"], "SHA256": p["sha256"], "_bases": p["bases"]}, CACHE)
        extra = lock.get("live555", {}).get("packages", [])
        for p in extra:
            download(pool, p["name"], {"Filename": p["filename"], "SHA256": p["sha256"], "_bases": p["bases"]}, CACHE, LIVE555_PREFIX)
        print(f"fetched {len(lock['packages'])} pinned packages, {len(extra)} from {LIVE555_SUITE}")
    build(pool, lock)


if __name__ == "__main__":
    sys.exit(main())
