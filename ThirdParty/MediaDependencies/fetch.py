# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
"""Prepare the media executables and shared libraries copied into desktop builds."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
import stat
import sys
import tarfile
import urllib.error
import urllib.request
import zipfile

REPO = Path(__file__).resolve().parents[2]
DEFAULT_ROOT = REPO.parent / "LumoraBuildCache" / "native"

# LGPL shared build with the majors FFmpeg.AutoGen expects - xlinka
FFMPEG_REPO = "BtbN/FFmpeg-Builds"
FFMPEG_TAG = "autobuild-2026-11-26-12-56"
FFMPEG_BUILDS = {
    "win-x64": ("ffmpeg-n8.1.3-41-ga8029b6528-win64-lgpl-shared-8.1.zip",
                "372016b1248544b4ffc290ae41c9c57e6441bd0da32068ea18032a25b7b36e08"),
    "linux-x64": ("ffmpeg-n8.1.3-41-ga8029b6528-linux64-lgpl-shared-8.1.tar.xz",
                  "a8b42082934142810b98d18b3d9c36b012fc55e75dfafff61f81a139af3a399d"),
}
FFMPEG_LIBS = ("avutil", "swresample", "swscale", "avcodec")
FFMPEG_MAJORS = {"avutil": 60, "swresample": 6, "swscale": 9, "avcodec": 62}
AGENT = {"User-Agent": "lumora-build"}
YT = "yt-dlp/yt-dlp-nightly-builds"
DENO = "denoland/deno"
PLATFORMS = {
    "win-x64": ("yt-dlp.exe", "yt-dlp.exe", "deno-x86_64-pc-windows-msvc.zip", "deno.exe"),
    "linux-x64": ("yt-dlp_linux", "yt-dlp", "deno-x86_64-unknown-linux-gnu.zip", "deno"),
    "linux-arm64": ("yt-dlp_linux_aarch64", "yt-dlp", "deno-aarch64-unknown-linux-gnu.zip", "deno"),
    "osx-x64": ("yt-dlp_macos", "yt-dlp", "deno-x86_64-apple-darwin.zip", "deno"),
    "osx-arm64": ("yt-dlp_macos", "yt-dlp", "deno-aarch64-apple-darwin.zip", "deno"),
}


def get(url):
    request = urllib.request.Request(url, headers=AGENT)
    with urllib.request.urlopen(request, timeout=300) as response:
        return response.read()


def latest(repo, tag=None):
    endpoint = f"tags/{tag}" if tag else "latest"
    release = json.loads(get(f"https://api.github.com/repos/{repo}/releases/{endpoint}"))
    return release["tag_name"], {a["name"]: a["browser_download_url"] for a in release["assets"]}


def check(data, want, name):
    got = hashlib.sha256(data).hexdigest()
    if got != want.lower():
        sys.exit(f"CHECKSUM MISMATCH on {name}: {got} is not {want}")
    print(f"  {name}: {len(data) >> 20} MB, sha256 ok")


def fetch_tools(rids, root, yt_tag=None, deno_tag=None):
    yt_tag, yt = latest(YT, yt_tag)
    deno_tag, deno = latest(DENO, deno_tag)
    print("yt-dlp", yt_tag, " deno", deno_tag)
    sums = {}
    for line in get(yt["SHA2-256SUMS"]).decode("utf-8").splitlines():
        parts = line.split()
        if len(parts) >= 2:
            sums[parts[-1].lstrip("*")] = parts[0]
    notices = {
        "LICENSE-yt-dlp.txt": get(f"https://raw.githubusercontent.com/{YT.replace('-nightly-builds', '')}/master/LICENSE"),
        "LICENSE-deno.md": get(f"https://raw.githubusercontent.com/{DENO}/{deno_tag}/LICENSE.md"),
    }
    if "THIRD_PARTY_LICENSES.txt" in yt:
        notices["THIRD_PARTY_LICENSES-yt-dlp.txt"] = get(yt["THIRD_PARTY_LICENSES.txt"])
    for rid in rids:
        yt_asset, yt_name, deno_asset, deno_name = PLATFORMS[rid]
        print(rid)
        folder = os.path.join(root, "tools", rid)
        os.makedirs(folder, exist_ok=True)
        data = get(yt[yt_asset])
        check(data, sums[yt_asset], yt_asset)
        with open(os.path.join(folder, yt_name), "wb") as f:
            f.write(data)
        with open(os.path.join(folder, "yt-dlp.version"), "w", encoding="ascii") as f:
            f.write(yt_tag)
        zipped = get(deno[deno_asset])
        check(zipped, re.search(r"[0-9a-fA-F]{64}", get(deno[deno_asset + ".sha256sum"]).decode("utf-8")).group(), deno_asset)
        with zipfile.ZipFile(io.BytesIO(zipped)) as z:
            with open(os.path.join(folder, deno_name), "wb") as f:
                f.write(z.read(deno_name))
        for name, text in notices.items():
            with open(os.path.join(folder, name), "wb") as f:
                f.write(text)
        for name in (yt_name, deno_name):
            path = os.path.join(folder, name)
            os.chmod(path, os.stat(path).st_mode | stat.S_IEXEC)
        if rid.startswith("osx-"):
            manifest = {
                "rid": rid, "minimum_macos": "13.0",
                "source": {"yt-dlp": {"tag": yt_tag, "url": yt[yt_asset], "sha256": sums[yt_asset]},
                           "deno": {"tag": deno_tag, "url": deno[deno_asset], "sha256": hashlib.sha256(zipped).hexdigest()}},
                "files": {p.name: hashlib.sha256(p.read_bytes()).hexdigest()
                          for p in sorted(Path(folder).iterdir()) if p.is_file() and p.name != "manifest.json"},
            }
            (Path(folder) / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print("done")


def ffmpeg_archive(asset, want, cache):
    os.makedirs(cache, exist_ok=True)
    cached = os.path.join(cache, asset)
    if os.path.exists(cached):
        with open(cached, "rb") as f:
            data = f.read()
        if hashlib.sha256(data).hexdigest() == want:
            print(f"  {asset}: cached, sha256 ok")
            return data
    url = f"https://github.com/{FFMPEG_REPO}/releases/download/{FFMPEG_TAG}/{asset}"
    try:
        data = get(url)
    except urllib.error.HTTPError as ex:
        sys.exit(f"{asset} is gone from {FFMPEG_TAG} ({ex.code}), pin a newer autobuild at the top of this script")
    check(data, want, asset)
    with open(cached, "wb") as f:
        f.write(data)
    return data


# linux loads the SONAME not the filename behind the symlink - xlinka
def ffmpeg_pick(rid, data):
    kept = {}
    if rid.startswith("win"):
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            for info in z.infolist():
                base = info.filename.rsplit("/", 1)[-1]
                for lib in FFMPEG_LIBS:
                    if re.fullmatch(lib + r"-\d+\.dll", base):
                        kept[base] = z.read(info)
                if base == "LICENSE.txt":
                    kept["LICENSE-ffmpeg.txt"] = z.read(info)
        return kept
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:xz") as t:
        members = {m.name: m for m in t.getmembers()}
        for name, member in members.items():
            base = name.rsplit("/", 1)[-1]
            if base == "LICENSE.txt":
                kept["LICENSE-ffmpeg.txt"] = t.extractfile(member).read()
            for lib in FFMPEG_LIBS:
                if not re.fullmatch("lib" + lib + r"\.so\.\d+", base):
                    continue
                target = member
                for _ in range(8):
                    if not target.issym():
                        break
                    link = os.path.normpath(os.path.join(os.path.dirname(target.name), target.linkname)).replace("\\", "/")
                    target = members[link]
                kept[base] = t.extractfile(target).read()
    return kept


def fetch_ffmpeg(rids, root, cache):
    print("ffmpeg", FFMPEG_TAG)
    for rid in rids:
        asset, want = FFMPEG_BUILDS[rid]
        print(rid)
        kept = ffmpeg_pick(rid, ffmpeg_archive(asset, want, cache))
        libs = [name for name in kept if not name.startswith("LICENSE")]
        if len(libs) != len(FFMPEG_LIBS):
            sys.exit(f"{asset} is missing a library, found {sorted(libs)}")
        folder = os.path.join(root, "ffmpeg", rid)
        os.makedirs(folder, exist_ok=True)
        for old in os.listdir(folder):
            os.remove(os.path.join(folder, old))
        total = 0
        for name, body in kept.items():
            with open(os.path.join(folder, name), "wb") as f:
                f.write(body)
            total += len(body)
        with open(os.path.join(folder, "SOURCE-ffmpeg.txt"), "w", encoding="ascii", newline="\n") as f:
            f.write(f"FFmpeg {asset}\n")
            f.write(f"build https://github.com/{FFMPEG_REPO}/releases/tag/{FFMPEG_TAG}\n")
            f.write(f"build scripts https://github.com/{FFMPEG_REPO}\n")
            f.write("source https://git.ffmpeg.org/ffmpeg.git (commit in the archive name after the g)\n")
            f.write("licence LGPL, version in LICENSE-ffmpeg.txt\n")
        print(f"  kept {sorted(kept)}, {total >> 20} MB")
    print("done")


def verify(root, tool_rids, ffmpeg_rids):
    missing = []
    for rid in tool_rids:
        _, yt_name, _, deno_name = PLATFORMS[rid]
        for name in (yt_name, deno_name, "yt-dlp.version", "LICENSE-yt-dlp.txt", "LICENSE-deno.md"):
            path = root / "tools" / rid / name
            if not path.is_file() or path.stat().st_size == 0:
                missing.append(str(path))
    for rid in ffmpeg_rids:
        names = [f"{lib}-{major}.dll" if rid.startswith("win") else f"lib{lib}.so.{major}"
                 for lib, major in FFMPEG_MAJORS.items()]
        for name in names + ["LICENSE-ffmpeg.txt", "SOURCE-ffmpeg.txt"]:
            path = root / "ffmpeg" / rid / name
            if not path.is_file() or path.stat().st_size == 0:
                missing.append(str(path))
    if missing:
        raise SystemExit("Missing media dependencies:\n  " + "\n  ".join(missing))
    print("Media dependencies ready:", root)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("component", nargs="?", choices=("all", "tools", "ffmpeg"), default="all")
    parser.add_argument("--rid", choices=sorted(PLATFORMS), help="prepare only this platform")
    parser.add_argument("--root", type=Path, default=os.environ.get("LUMORA_NATIVE_ROOT", DEFAULT_ROOT),
                        help="external native dependency directory")
    parser.add_argument("--cache", type=Path, help="download cache; defaults beside the native directory")
    parser.add_argument("--check", action="store_true", help="check existing files without downloading")
    parser.add_argument("--yt-tag", help="use a specific yt-dlp nightly release")
    parser.add_argument("--deno-tag", help="use a specific Deno release")
    args = parser.parse_args()
    root = args.root.resolve()
    cache = (args.cache or root.parent / "cache" / "ffmpeg").resolve()
    if root.is_relative_to(REPO) or cache.is_relative_to(REPO):
        parser.error("Native dependencies and their cache must be outside the repository.")
    tool_rids = ([args.rid] if args.rid else list(PLATFORMS)) if args.component != "ffmpeg" else []
    ffmpeg_rids = ([args.rid] if args.rid else list(FFMPEG_BUILDS)) if args.component != "tools" else []
    if any(rid not in FFMPEG_BUILDS for rid in ffmpeg_rids):
        parser.error("There is no pinned FFmpeg bundle for this platform. Use 'tools' to prepare its executables only.")
    if not args.check:
        if tool_rids:
            fetch_tools(tool_rids, root, args.yt_tag, args.deno_tag)
        if ffmpeg_rids:
            fetch_ffmpeg(ffmpeg_rids, root, cache)
    verify(root, tool_rids, ffmpeg_rids)


if __name__ == "__main__":
    main()
