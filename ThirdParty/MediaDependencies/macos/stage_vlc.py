# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
from pathlib import Path
import plistlib
import shutil
import tempfile

import common
import dmg
import macho
import toolchain

VERSION = "3.0.23"
ARCHIVES = {
    "osx-x64": ("vlc-3.0.23-intel64.dmg", "ec01530ce69d849dd057fba8876e68ac39bf279dc28de4e9c04e4aec11fc98db"),
    "osx-arm64": ("vlc-3.0.23-arm64.dmg", "fc6fac08d87f538517d44aca0c5e7a244b67c8c4cb589bf478363a7315fd5e0d"),
}
PLUGINS = ("access_imem", "filesystem", "http", "live555", "avcodec", "subsdec", "subsusf", "substx3g",
           "webvtt", "libass", "cc", "dvbsub", "scte27", "spudec", "subtitle", "freetype", "blend", "vmem", "amem")


def required(root):
    for name in ("lib/libvlc.dylib", "lib/libvlccore.dylib", "licenses/COPYING.txt", "licenses/SOURCE-libvlc.txt"):
        if not (root / name).is_file():
            raise ValueError(f"VLC bundle is missing {name}")
    for plugin in PLUGINS:
        if not (root / "plugins" / f"lib{plugin}_plugin.dylib").is_file():
            raise ValueError(f"VLC bundle is missing {plugin}")


def check(root, rid):
    required(root)
    common.check_bundle(root, rid)


def copy_frameworks(contents, stage):
    copied = set()
    while True:
        needed = set()
        for slices in macho.binaries(stage).values():
            for item in slices:
                for dependency in item.dependencies:
                    if not dependency.startswith(macho.SYSTEM_PATHS):
                        needed.update(part for part in dependency.split("/") if part.endswith(".framework"))
        needed -= copied
        if not needed:
            return
        for name in sorted(needed):
            source = contents / "Frameworks" / name
            if not source.is_dir():
                raise ValueError(f"VLC application is missing private framework {name}")
            for path in source.rglob("*"):
                if path.is_symlink() and not path.resolve().is_relative_to(contents.resolve()):
                    raise ValueError(f"VLC framework link escapes the application: {path}")
            shutil.copytree(source, stage / "Frameworks" / name, symlinks=False)
            copied.add(name)


def prepare(root, work, rid, tools):
    if tools.windows:
        tools.tool("7z")
        tools.tool("rcodesign")
        tools.install_name_tool()
    root, work = common.external(root), common.external(work)
    filename, checksum = ARCHIVES[rid]
    url = f"https://download.videolan.org/pub/videolan/vlc/{VERSION}/macosx/{filename}"
    archive = common.download(url, work / "downloads" / filename, checksum)
    destination = root / f"libvlc-{rid}"
    stage = common.stage_for(destination)
    with tempfile.TemporaryDirectory(prefix="vlc-mount-", dir=work) as mount:
        if tools.windows:
            contents = dmg.extract_app(archive, Path(mount) / "unpacked", tools.tool("7z"))
        else:
            common.run(["hdiutil", "attach", "-readonly", "-nobrowse", "-mountpoint", mount, archive])
            contents = Path(mount) / "VLC.app" / "Contents"
        try:
            info = plistlib.loads((contents / "Info.plist").read_bytes())
            if info.get("CFBundleShortVersionString") != VERSION:
                raise ValueError("Unexpected VLC application version")
            for name in ("lib", "plugins", "share"):
                # dereference within the signed app so Windows artifact extraction needs no symlink privilege - xlinka
                source = contents / "MacOS" / name
                for path in source.rglob("*"):
                    if path.is_symlink() and not path.resolve().is_relative_to(contents.resolve()):
                        raise ValueError(f"VLC link escapes the application: {path}")
                shutil.copytree(source, stage / name, symlinks=False)
            # these load the standalone player's GUI updater and Growl while our player uses the dummy interface - xlinka
            for name in ("libmacosx_plugin.dylib", "libosx_notifications_plugin.dylib"):
                (stage / "plugins" / name).unlink(missing_ok=True)
            copy_frameworks(contents, stage)
            licenses = stage / "licenses"
            licenses.mkdir()
            for path in (contents / "Resources").rglob("*"):
                if path.is_file() and any(word in path.name.lower() for word in ("copying", "license", "licence", "authors", "credits")):
                    shutil.copy2(path, licenses / path.name)
        finally:
            if not tools.windows:
                common.run(["hdiutil", "detach", mount])
    # plugins.dat belongs to the original app paths; libVLC will rescan the relocated module directory - xlinka
    for cache in stage.rglob("plugins.dat"):
        cache.unlink()
    license_url = f"https://raw.githubusercontent.com/videolan/vlc/{VERSION}/COPYING"
    shutil.copy2(common.download(license_url, work / "downloads" / f"VLC-{VERSION}-COPYING"), licenses / "COPYING.txt")
    (licenses / "SOURCE-libvlc.txt").write_text(
        f"VLC {VERSION}\nBinary {url}\nSHA256 {checksum}\n"
        f"Source https://download.videolan.org/pub/videolan/vlc/{VERSION}/vlc-{VERSION}.tar.xz\n"
        "Bundled dependency source: https://download.videolan.org/pub/videolan/contrib/\n"
        "Install names changed to bundle-relative paths; binaries signed ad hoc for staging.\n", encoding="utf-8")
    required(stage)
    common.finish(stage, destination, rid, {"url": url, "sha256": checksum}, tools)
    check(destination, rid)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Stage official VLC macOS libraries, plugins and notices.")
    parser.add_argument("--check", action="store_true")
    options = common.arguments(parser)
    if options.check:
        check(common.external(options.root) / f"libvlc-{options.rid}", options.rid)
    else:
        prepare(options.root, options.work, options.rid, toolchain.Toolchain(options, options.work))
