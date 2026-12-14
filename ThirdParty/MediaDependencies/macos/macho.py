# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
from dataclasses import dataclass, field
import os
from pathlib import Path
import struct
import subprocess

ARCHES = {"osx-x64": 0x01000007, "osx-arm64": 0x0100000C}
DYLIB_COMMANDS = {0xC, 0x18 | 0x80000000, 0x1F | 0x80000000, 0x23 | 0x80000000}
SYSTEM_PATHS = ("/usr/lib/", "/System/Library/")
THIN_HEADERS = {b"\xcf\xfa\xed\xfe": ("<", 32), b"\xfe\xed\xfa\xcf": (">", 32),
                b"\xce\xfa\xed\xfe": ("<", 28), b"\xfe\xed\xfa\xce": (">", 28)}


@dataclass
class Slice:
    cpu: int
    offset: int = 0
    size: int = 0
    dependencies: list[str] = field(default_factory=list)
    rpaths: list[str] = field(default_factory=list)
    identity: str = ""
    minimum: tuple[int, int, int] = (0, 0, 0)
    signature: tuple[int, int] = (0, 0)


def version(value):
    return value >> 16, (value >> 8) & 255, value & 255


def read(path):
    with Path(path).open("rb") as stream:
        size = os.fstat(stream.fileno()).st_size
        magic = stream.read(4)
        if magic in (b"\xca\xfe\xba\xbe", b"\xca\xfe\xba\xbf", b"\xbe\xba\xfe\xca", b"\xbf\xba\xfe\xca"):
            endian = ">" if magic[:1] == b"\xca" else "<"
            wide = magic in (b"\xca\xfe\xba\xbf", b"\xbf\xba\xfe\xca")
            count_data = stream.read(4)
            if len(count_data) != 4:
                raise ValueError(f"Truncated Mach-O header: {path}")
            count = struct.unpack(endian + "I", count_data)[0]
            entry_size = 32 if wide else 20
            if count > 32 or 8 + count * entry_size > size:
                raise ValueError(f"Invalid Mach-O architecture table: {path}")
            spans = []
            for _ in range(count):
                entry = stream.read(entry_size)
                offset, length = struct.unpack_from(endian + ("QQ" if wide else "II"), entry, 8)
                if offset < 8 + count * entry_size or offset + length > size:
                    raise ValueError(f"Invalid Mach-O slice: {path}")
                spans.append((offset, length))
        elif magic in THIN_HEADERS:
            spans = [(0, size)]
        else:
            return []
        slices = []
        for offset, length in spans:
            stream.seek(offset)
            header = stream.read(32)
            if header[:4] not in THIN_HEADERS:
                raise ValueError(f"Invalid Mach-O slice: {path}")
            endian, header_size = THIN_HEADERS[header[:4]]
            if len(header) < header_size or length < header_size:
                raise ValueError(f"Truncated Mach-O slice: {path}")
            cpu, _, _, count, command_size = struct.unpack_from(endian + "IIIII", header, 4)
            if command_size > min(length - header_size, 16 << 20) or count > command_size // 8:
                raise ValueError(f"Invalid Mach-O load commands: {path}")
            stream.seek(offset + header_size)
            commands = stream.read(command_size)
            item, cursor = Slice(cpu, offset, length), 0
            for _ in range(count):
                if cursor + 8 > len(commands):
                    raise ValueError(f"Truncated Mach-O command: {path}")
                command, size_command = struct.unpack_from(endian + "II", commands, cursor)
                if size_command < 8 or cursor + size_command > len(commands):
                    raise ValueError(f"Invalid Mach-O command length: {path}")
                body = commands[cursor:cursor + size_command]
                if command in DYLIB_COMMANDS or command in (0xD, 0x1C | 0x80000000):
                    if size_command < 12:
                        raise ValueError(f"Truncated Mach-O path: {path}")
                    start = struct.unpack_from(endian + "I", body, 8)[0]
                    if start < 12 or start >= len(body) or b"\0" not in body[start:]:
                        raise ValueError(f"Invalid Mach-O path offset: {path}")
                    text = body[start:].split(b"\0", 1)[0].decode("utf-8")
                    if command == 0xD:
                        item.identity = text
                    elif command == 0x1C | 0x80000000:
                        item.rpaths.append(text)
                    else:
                        item.dependencies.append(text)
                elif command == 0x24 and size_command >= 16:
                    item.minimum = version(struct.unpack_from(endian + "I", body, 8)[0])
                elif command == 0x32 and size_command >= 24:
                    platform, minimum = struct.unpack_from(endian + "II", body, 8)
                    if platform != 1:
                        raise ValueError(f"Non-macOS Mach-O platform {platform}: {path}")
                    item.minimum = version(minimum)
                elif command == 0x1D and size_command >= 16:
                    item.signature = struct.unpack_from(endian + "II", body, 8)
                    if item.signature[0] + item.signature[1] > length:
                        raise ValueError(f"Invalid Mach-O signature range: {path}")
                cursor += size_command
            if cursor != len(commands):
                raise ValueError(f"Unaccounted Mach-O load commands: {path}")
            slices.append(item)
        return slices


def thin(path, rid):
    path = Path(path)
    matches = [item for item in read(path) if item.cpu == ARCHES[rid]]
    if len(matches) != 1:
        raise ValueError(f"Missing or duplicate {rid} slice: {path}")
    selected = matches[0]
    if selected.offset == 0:
        return
    temporary = path.with_name(path.name + ".thin")
    with path.open("rb") as source, temporary.open("wb") as output:
        source.seek(selected.offset)
        left = selected.size
        while left:
            block = source.read(min(left, 1 << 20))
            if not block:
                raise ValueError(f"Truncated Mach-O slice: {path}")
            output.write(block)
            left -= len(block)
    temporary.chmod(path.stat().st_mode)
    temporary.replace(path)


def binaries(root):
    result = {}
    for path in sorted(Path(root).rglob("*")):
        if path.is_file():
            if not path.resolve().is_relative_to(Path(root).resolve()):
                raise ValueError(f"Bundle link escapes its directory: {path}")
            slices = read(path)
            if slices:
                result[path] = slices
    return result


def validate(root, rid, minimum="13.0"):
    root = Path(root).resolve()
    target = tuple((list(map(int, minimum.split("."))) + [0, 0])[:3])
    found = binaries(root)
    if not found:
        raise ValueError(f"No Mach-O binaries in {root}")
    for path, slices in found.items():
        matching = [item for item in slices if item.cpu == ARCHES[rid]]
        if len(matching) != 1:
            raise ValueError(f"Missing or duplicate {rid} slice: {path}")
        item = matching[0]
        if item.minimum > target:
            raise ValueError(f"{path} needs macOS {item.minimum}, above {minimum}")
        if item.identity and not item.identity.startswith(("@rpath/", "@loader_path/")):
            raise ValueError(f"Nonportable install name {item.identity}: {path}")
        for rpath in item.rpaths:
            if not rpath.startswith(("@loader_path", "@executable_path") + SYSTEM_PATHS):
                raise ValueError(f"Nonportable rpath {rpath}: {path}")
        for dependency in item.dependencies:
            if dependency.startswith(SYSTEM_PATHS):
                continue
            if not dependency.startswith("@loader_path/"):
                raise ValueError(f"Unresolved dependency {dependency}: {path}")
            target_path = (path.parent / dependency[len("@loader_path/"):]).resolve()
            if not target_path.is_relative_to(root) or target_path not in found:
                raise ValueError(f"Missing bundled dependency {dependency}: {path}")
            if not any(part.cpu == item.cpu for part in found[target_path]):
                raise ValueError(f"Wrong architecture for {dependency}: {path}")
    return found


def relocate(root, install_name_tool):
    root = Path(root).resolve()
    found = binaries(root)
    for path, slices in found.items():
        args = []
        dependencies = set(dep for item in slices for dep in item.dependencies)
        for dependency in sorted(dependencies):
            if dependency.startswith(SYSTEM_PATHS):
                continue
            candidates = []
            if dependency.startswith("@loader_path/"):
                direct = (path.parent / dependency[len("@loader_path/"):]).resolve()
                if direct in found:
                    candidates = [direct]
            if not candidates:
                parts = dependency.split("/")
                framework = next((index for index, part in enumerate(parts) if part.endswith(".framework")), None)
                suffix = "/".join(parts[framework:]) if framework is not None else Path(dependency).name
                candidates = [other for other in found if other.as_posix().endswith("/" + suffix)]
            if len(candidates) != 1:
                raise ValueError(f"Cannot resolve {dependency} from {path}: {candidates}")
            replacement = "@loader_path/" + os.path.relpath(candidates[0], path.parent).replace(os.sep, "/")
            if replacement != dependency:
                args += ["-change", dependency, replacement]
        if any(item.identity for item in slices):
            args += ["-id", "@rpath/" + path.name]
        for rpath in sorted(set(value for item in slices for value in item.rpaths)):
            if not rpath.startswith(("@loader_path", "@executable_path") + SYSTEM_PATHS):
                args += ["-delete_rpath", rpath]
        if args:
            subprocess.run([str(install_name_tool), *args, str(path)], check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Check macOS binary architectures and bundled dependencies without loading them.")
    parser.add_argument("root", type=Path)
    parser.add_argument("--rid", choices=ARCHES, required=True)
    parser.add_argument("--minimum", default="13.0")
    options = parser.parse_args()
    print(f"Checked {len(validate(options.root, options.rid, options.minimum))} Mach-O files")
