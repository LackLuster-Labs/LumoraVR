# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import hashlib
import io
import json
import lzma
import os
from pathlib import Path, PurePosixPath
import plistlib
import shutil
import stat
import struct
import subprocess
import tempfile
import urllib.request
import xml.etree.ElementTree as ET
import zlib

REPO = Path(__file__).resolve().parents[3]
PRODUCT = "140-17812"
BASE = "content/downloads/33/19/140-17812-A_21ZLMMLY4E/zu3xwktttpoe71qiawhzgzvqss6rovawsa/"
PACKAGES = (
    ("CLTools_Executables_Universal.pkg", 775796124, "7014962b2a8f82f7bd795a42c9213e57cbc7280d"),
    ("CLTools_macOSNMOS_SDK.pkg", 61622368, "3994b1aa793317dac60a9170063edf737204e3fc"),
)
PREFIX = "Library/Developer/CommandLineTools/"


def exact(stream, count):
    data = stream.read(count)
    if len(data) != count:
        raise ValueError("Truncated Apple package")
    return data


def xar(path, size, digest):
    if path.stat().st_size != size:
        raise ValueError(f"Package size mismatch: {path}")
    with path.open("rb") as stream:
        magic, header_size, version, compressed, expanded, algorithm = struct.unpack(
            ">4sHHQQI", exact(stream, 28))
        if (magic, header_size, version, algorithm) != (b"xar!", 28, 1, 1) or compressed > 1 << 20:
            raise ValueError("Unsupported XAR header")
        toc = exact(stream, compressed)
        # Apple's catalogue Digest covers the compressed TOC, not the whole pkg - xlinka
        if hashlib.sha1(toc).hexdigest() != digest or exact(stream, 20).hex() != digest:
            raise ValueError(f"Published XAR checksum mismatch: {path}")
        xml = zlib.decompress(toc)
        if len(xml) != expanded:
            raise ValueError("XAR table length mismatch")
        entries = {}
        for entry in ET.fromstring(xml).findall("toc/file"):
            name = entry.findtext("name")
            offset = header_size + compressed + int(entry.findtext("data/offset"))
            length = int(entry.findtext("data/length"))
            checksum = entry.find("data/archived-checksum")
            if offset < header_size + compressed or offset + length > size or checksum.get("style") != "sha1":
                raise ValueError(f"Invalid XAR entry: {name}")
            stream.seek(offset)
            actual = hashlib.sha1()
            remaining = length
            while remaining:
                block = exact(stream, min(remaining, 1 << 20))
                actual.update(block)
                remaining -= len(block)
            if actual.hexdigest() != checksum.text:
                raise ValueError(f"XAR entry checksum mismatch: {name}")
            entries[name] = (offset, length)
        if "Payload" not in entries:
            raise ValueError("Package has no payload")
        return entries


def download(url, destination, limit):
    destination.parent.mkdir(parents=True, exist_ok=True)
    request = urllib.request.Request(url, headers={"User-Agent": "lumora-native-build"})
    with urllib.request.urlopen(request, timeout=300) as response, destination.open("wb") as output:
        received = 0
        while block := response.read(1 << 20):
            received += len(block)
            if received > limit:
                raise ValueError(f"Download exceeds expected size: {url}")
            output.write(block)


def package(cache, name, size, digest):
    destination = cache / "downloads" / name
    if not destination.exists():
        temporary = destination.with_suffix(destination.suffix + ".part")
        if not temporary.exists() or temporary.stat().st_size != size:
            download("https://swcdn.apple.com/" + BASE + name, temporary, size)
        entries = xar(temporary, size, digest)
        temporary.replace(destination)
    else:
        entries = xar(destination, size, digest)
    with destination.open("rb") as stream:
        checksum = hashlib.file_digest(stream, "sha256").hexdigest()
    print(f"Verified {name}", flush=True)
    return destination, entries, checksum


class Payload:
    def __init__(self, stream, offset, length):
        self.stream = stream
        stream.seek(offset)
        self.end = offset + length
        if exact(stream, 4) != b"pbzx":
            raise ValueError("Expected pbzx payload")
        self.chunk_size = struct.unpack(">Q", exact(stream, 8))[0]
        if self.chunk_size != 1 << 24:
            raise ValueError("Unsupported pbzx chunk size")
        self.buffer = io.BytesIO()

    def read(self, count):
        result = bytearray()
        while len(result) < count:
            block = self.buffer.read(count - len(result))
            result.extend(block)
            if len(result) == count or self.stream.tell() == self.end:
                break
            unpacked, size = struct.unpack(">QQ", exact(self.stream, 16))
            if size > self.chunk_size or self.stream.tell() + size > self.end:
                raise ValueError("Invalid pbzx chunk length")
            block = exact(self.stream, size)
            if block.startswith(b"\xfd7zXZ\x00"):
                block = lzma.decompress(block, memlimit=256 << 20)
            if len(block) > self.chunk_size or (unpacked and len(block) != unpacked):
                raise ValueError("pbzx expanded length mismatch")
            self.buffer = io.BytesIO(block)
        return bytes(result)


def transfer(stream, count, output=None):
    while count:
        block = exact(stream, min(count, 1 << 20))
        if output is not None:
            output.write(block)
        count -= len(block)


def selected(name, sdk):
    if not name.startswith(PREFIX):
        return None
    name = name[len(PREFIX):]
    if sdk and name.startswith("SDKs/"):
        # Perl manpage names contain colons; documentation isn't part of the cross toolchain - xlinka
        return None if "/usr/share/" in name else name
    parts = PurePosixPath(name).parts
    if name.startswith("usr/include/c++/v1/"):
        return name
    if len(parts) >= 6 and parts[:3] == ("usr", "lib", "clang"):
        if parts[4] == "include" or name.endswith("/lib/darwin/libclang_rt.osx.a"):
            return name
    return None


def destination(root, name):
    parts = PurePosixPath(name).parts
    if not parts or PurePosixPath(name).is_absolute() or any(part in ("..", "") or ":" in part or "\\" in part for part in parts):
        raise ValueError(f"Unsafe package path: {name}")
    path = root.joinpath(*parts)
    if not path.resolve().is_relative_to(root.resolve()):
        raise ValueError(f"Path escapes SDK root: {name}")
    return path


def extract(path, entry, root, sdk):
    links = {}
    files = 0
    with path.open("rb") as archive:
        stream = Payload(archive, *entry)
        while True:
            header = exact(stream, 76)
            if header[:6] != b"070707":
                raise ValueError("Expected odc cpio payload")
            mode = int(header[18:24], 8)
            size = int(header[65:76], 8)
            name = exact(stream, int(header[59:65], 8)).removesuffix(b"\0").decode("utf-8")
            if name == "TRAILER!!!":
                break
            name = name.removeprefix("./")
            relative = selected(name, sdk)
            if relative is None:
                transfer(stream, size)
                continue
            target = destination(root, relative)
            if stat.S_ISDIR(mode):
                target.mkdir(parents=True, exist_ok=True)
                transfer(stream, size)
            elif stat.S_ISLNK(mode):
                if size > 4096:
                    raise ValueError("Oversized SDK link")
                links[relative] = exact(stream, size).decode("utf-8")
            elif stat.S_ISREG(mode):
                target.parent.mkdir(parents=True, exist_ok=True)
                with target.open("xb") as output:
                    transfer(stream, size, output)
                files += 1
            else:
                raise ValueError(f"Unsupported SDK entry: {relative}")
    print(f"Extracted {files} selected files from {path.name}", flush=True)
    return links


def materialize(root, links):
    active = set()
    finished = set()
    omitted = {}

    def resolve(name):
        if name in finished:
            return
        if name in active:
            raise ValueError(f"SDK link cycle: {name}")
        active.add(name)
        target = destination(root, name)
        link = links[name]
        if len(PurePosixPath(name).parts) == 2 and name.startswith("SDKs/"):
            omitted[name] = {"target": link, "reason": "Use the explicit versioned SDK path"}
            active.remove(name)
            finished.add(name)
            return
        if link.startswith("/" + PREFIX):
            source = destination(root, link[len(PREFIX) + 1:])
        elif link.startswith("/") or "\\" in link or ":" in link:
            raise ValueError(f"External SDK link: {name} -> {link}")
        else:
            source = (target.parent / link).resolve()
        if not source.is_relative_to(root.resolve()) or source == target:
            raise ValueError(f"SDK link escapes root: {name} -> {link}")
        if target.is_relative_to(source):
            # Ruby ships recursive header aliases; copying one would recurse forever - xlinka
            omitted[name] = {"target": link, "reason": "Recursive directory alias"}
            active.remove(name)
            finished.add(name)
            return
        source_name = source.relative_to(root).as_posix()
        for dependency in links:
            if dependency == source_name or dependency.startswith(source_name + "/") or source_name.startswith(dependency + "/"):
                resolve(dependency)
        target.parent.mkdir(parents=True, exist_ok=True)
        if source.is_dir():
            shutil.copytree(source, target)
        else:
            shutil.copy2(source, target)
        active.remove(name)
        finished.add(name)

    # Windows copies keep framework/header links usable without symlink privileges - xlinka
    for name in links:
        resolve(name)
    return omitted


def finish(stage, output, records, links, omitted):
    sdk = next(stage.glob("SDKs/MacOSX*.sdk"))
    settings = plistlib.loads((sdk / "SDKSettings.plist").read_bytes())
    runtime = list(stage.glob("usr/lib/clang/*/lib/darwin/libclang_rt.osx.a"))
    cxx = stage / "usr/include/c++/v1"
    if not cxx.is_dir():
        cxx = sdk / "usr/include/c++/v1"
    if len(runtime) != 1 or not (cxx / "vector").is_file() or not (sdk / "usr/lib/libSystem.tbd").is_file():
        raise ValueError("Required SDK/compiler files are missing")
    manifest = {"product": PRODUCT, "clt_version": "26.6", "sdk_version": settings["Version"],
                "sdk": str(output / sdk.relative_to(stage)), "cxx_headers": str(output / cxx.relative_to(stage)),
                "darwin_runtime": str(output / runtime[0].relative_to(stage)), "packages": records,
                "materialized_links": {name: link for name, link in links.items() if name not in omitted},
                "omitted_links": omitted}
    if stage != output:
        try:
            stage.rename(output)
        except PermissionError:
            if os.name != "nt" or output.exists():
                raise
            source_arg = str(stage).replace("'", "''")
            target_arg = str(output).replace("'", "''")
            subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                            f"Move-Item -LiteralPath '{source_arg}' -Destination '{target_arg}' -ErrorAction Stop"], check=True)
    (output.parent / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({key: value for key, value in manifest.items() if key not in (
        "packages", "materialized_links", "omitted_links")}, indent=2))


def main():
    parser = argparse.ArgumentParser(description="Extract the macOS SDK and compiler headers/runtime from official Apple CLT packages.")
    parser.add_argument("--cache", type=Path, default=REPO.parent / "LumoraBuildCache/toolchains/apple-clt-26.6")
    options = parser.parse_args()
    cache = options.cache.resolve()
    if cache == REPO or cache.is_relative_to(REPO):
        raise ValueError("Apple SDK assets must stay outside the repository")
    cache.mkdir(parents=True, exist_ok=True)
    output = cache / "CommandLineTools"
    if output.exists():
        raise ValueError(f"Refusing to replace an existing SDK: {output}")
    distribution = cache / f"{PRODUCT}.English.dist"
    if not distribution.exists():
        download("https://swdist.apple.com/" + BASE + distribution.name, distribution, 1 << 20)
    license_text = ET.parse(distribution).getroot().find("license").text
    (cache / "LICENSE-Apple-CLT.rtf").write_text(license_text, encoding="utf-8", newline="")
    stage = Path(tempfile.mkdtemp(prefix="CommandLineTools.partial-", dir=cache))
    records = []
    links = {}
    for name, size, checksum in PACKAGES:
        path, entries, whole_checksum = package(cache, name, size, checksum)
        links.update(extract(path, entries["Payload"], stage, "SDK" in name))
        records.append({"url": "https://swcdn.apple.com/" + BASE + name, "size": size,
                        "toc_sha1": checksum, "sha256": whole_checksum})
    omitted = materialize(stage, links)
    finish(stage, output, records, links, omitted)


if __name__ == "__main__":
    main()
