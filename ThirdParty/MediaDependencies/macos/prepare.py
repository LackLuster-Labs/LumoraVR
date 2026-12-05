# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import os
from pathlib import Path
import sys

import build_assimp
import build_ffmpeg
import common
import stage_vlc
import toolchain

YT_TAG = "2026.12.04.232701"
DENO_TAG = "v2.9.8"


def main():
    parser = argparse.ArgumentParser(description="Prepare macOS native dependencies, or check downloaded artifacts on any host.")
    parser.add_argument("--root", type=Path, default=os.environ.get("LUMORA_NATIVE_ROOT", common.DEFAULT_ROOT))
    parser.add_argument("--work", type=Path)
    parser.add_argument("--rid", choices=common.ARCHES)
    parser.add_argument("--jobs", type=int, default=1)
    parser.add_argument("--check", action="store_true")
    toolchain.arguments(parser)
    args = parser.parse_args()
    root = common.external(args.root)
    if not args.check and args.work is None:
        parser.error("--work is required for builds")
    work = common.external(args.work) if args.work else None
    if work:
        work.mkdir(parents=True, exist_ok=True)
    tools = toolchain.Toolchain(args, work) if not args.check else None
    fetch = Path(__file__).resolve().parent.parent / "fetch.py"
    for rid in [args.rid] if args.rid else common.ARCHES:
        for component, action in (("assimp", build_assimp.build), ("ffmpeg", build_ffmpeg.build)):
            destination = root / component / rid
            if not args.check and not destination.exists():
                action(root, work, rid, args.jobs, tools)
            common.check_bundle(destination, rid)
        vlc = root / f"libvlc-{rid}"
        if not args.check and not vlc.exists():
            stage_vlc.prepare(root, work, rid, tools)
        stage_vlc.check(vlc, rid)
        command = [sys.executable, fetch, "tools", "--rid", rid, "--root", root]
        command += ["--check"] if args.check else ["--yt-tag", YT_TAG, "--deno-tag", DENO_TAG]
        common.run(command)
        common.check_bundle(root / "tools" / rid, rid)
    print("macOS native dependencies ready:", root)


if __name__ == "__main__":
    main()
