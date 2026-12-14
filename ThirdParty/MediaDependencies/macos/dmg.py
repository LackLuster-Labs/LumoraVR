# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
from pathlib import Path, PurePosixPath
import posixpath
import shutil
import subprocess


def extract_app(archive, destination, sevenzip):
    destination = Path(destination).resolve()
    if Path(archive).suffix.lower() == ".dmg":
        listing = subprocess.check_output([str(sevenzip), "l", "-tDmg", "-slt", "-ba", str(archive)], text=True)
        images = [line.removeprefix("Path = ") for line in listing.splitlines()
                  if line.startswith("Path = ") and line.endswith((".hfs", ".apfs"))]
        if len(images) != 1 or Path(images[0]).name != images[0]:
            raise ValueError(f"Expected one filesystem image in {archive}")
        image_directory = destination.parent / "image"
        image_directory.mkdir()
        subprocess.run([str(sevenzip), "x", "-tDmg", "-y", "-sns-", "-bso0", "-bsp0", str(archive),
                        images[0], "-o" + str(image_directory)], check=True)
        archive = image_directory / images[0]
    listing = subprocess.check_output([str(sevenzip), "l", "-slt", "-ba", "-sccUTF-8", str(archive)], encoding="utf-8")
    entries = {}
    for block in listing.split("\n\n"):
        entry = dict(line.split(" = ", 1) for line in block.splitlines() if " = " in line)
        if "Path" in entry:
            entries[entry["Path"].replace("\\", "/")] = entry
    roots = [name.removesuffix("/Contents/Info.plist") for name in entries if name.endswith("/VLC.app/Contents/Info.plist")]
    if len(roots) != 1:
        raise ValueError(f"Expected one VLC application in {archive}")
    root = roots[0]
    selected = {name: item for name, item in entries.items() if name.startswith(root + "/")}
    for name in selected:
        parts = PurePosixPath(name).parts
        if name.startswith("/") or ".." in parts or any(character in name for character in ("\r", "\n", ":")):
            raise ValueError(f"Unsafe disk-image path: {name}")
    links = {}
    regular = []
    for name, item in selected.items():
        if item.get("Mode", "").startswith("l"):
            value = subprocess.check_output([str(sevenzip), "x", "-so", "-spd", str(archive), name])
            if len(value) > 4096:
                raise ValueError(f"Oversized disk-image link: {name}")
            links[name] = value.decode("utf-8").replace("\\", "/")
        elif item.get("Folder") != "+" and item.get("Alternate Stream") != "+":
            regular.append(name)
    destination.mkdir(parents=True, exist_ok=True)
    list_file = destination.parent / (destination.name + ".files")
    list_file.write_text("\n".join(regular) + "\n", encoding="utf-8", newline="\n")
    try:
        # extracting links normally needs Windows symlink privileges so copy their validated targets instead - xlinka
        subprocess.run([str(sevenzip), "x", "-y", "-spd", "-sns-", "-scsUTF-8", "-bso0", "-bsp0",
                        str(archive), "@" + str(list_file), "-o" + str(destination)], check=True)
    finally:
        list_file.unlink()
    for name, item in selected.items():
        if item.get("Folder") == "+":
            (destination / name).mkdir(parents=True, exist_ok=True)

    def resolve(name):
        seen = set()
        while True:
            if name in seen:
                raise ValueError(f"Circular disk-image link: {name}")
            seen.add(name)
            match = next((link for link in links if name == link or name.startswith(link + "/")), None)
            if match is None:
                return name
            value = links[match]
            if value.startswith("/") or ":" in value:
                raise ValueError(f"Absolute disk-image link: {match}")
            name = posixpath.normpath(posixpath.join(posixpath.dirname(match), value) + name[len(match):])
            if not name.startswith(root + "/"):
                raise ValueError(f"Disk-image link escapes application: {match}")

    complete, visiting = set(), set()

    def materialize(name):
        if name in complete:
            return
        if name in visiting:
            raise ValueError(f"Recursive disk-image directory link: {name}")
        visiting.add(name)
        resolved = resolve(name)
        source = destination / resolved
        target = destination / name
        if source.is_dir():
            for child in links:
                if child.startswith(resolved + "/"):
                    materialize(child)
            shutil.copytree(source, target)
        elif source.is_file():
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source, target)
        else:
            raise ValueError(f"Missing disk-image link target: {name} -> {resolved}")
        visiting.remove(name)
        complete.add(name)

    for name in links:
        materialize(name)
    return destination / root / "Contents"
