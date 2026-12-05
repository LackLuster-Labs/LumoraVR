# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import shlex
import shutil

import common
import toolchain

COMMIT = "1041abdc962f4cc4f394aa8de9dc5236c0c3b9e7"
VERSION = "8.1.3"
SOURCE_SHA256 = "a406fe831cbb605f5fe50e43eb566e502ae63ff3b3206bfa744e4b31b8bb73ac"
MAJORS = {"avcodec": 62, "avutil": 60, "swresample": 6, "swscale": 9}


def build(root, work, rid, jobs, tools):
    tools.build_ready()
    bash, make, nasm = tools.tool("bash"), tools.tool("make"), tools.tool("nasm")
    tools.tool("llvm-nm" if tools.windows else "nm")
    root, work = common.external(root), common.external(work)
    source, provenance = common.source(work, "FFmpeg/FFmpeg", COMMIT, SOURCE_SHA256)
    provenance["tools"] = common.tool_versions(str(make), str(nasm), env=tools.environment())
    provenance["toolchain"] = tools.provenance()
    build_dir = work / "ffmpeg" / rid
    build_dir.mkdir(parents=True, exist_ok=True)
    arch = common.ARCHES[rid]
    tools.ffmpeg_wrappers(rid)
    flags = ["--enable-cross-compile", "--target-os=darwin", f"--arch={'aarch64' if arch == 'arm64' else arch}",
             "--cc=./tools/cc", "--cxx=./tools/cxx", "--objcc=./tools/objcc", "--as=./tools/as", "--ld=./tools/ld",
             "--host-cc=./tools/hostcc", "--host-ld=./tools/hostld", "--nm=./tools/nm -g",
             "--ar=./tools/ar", "--ranlib=./tools/ranlib", "--strip=./tools/strip", "--x86asmexe=./tools/nasm",
             "--enable-shared", "--disable-static",
             "--disable-programs", "--disable-doc", "--disable-debug", "--disable-autodetect",
             "--disable-gpl", "--disable-nonfree", "--disable-version3", "--disable-avdevice",
             "--disable-avformat", "--disable-avfilter", "--disable-network", "--enable-videotoolbox",
             "--enable-audiotoolbox", "--install-name-dir=@loader_path"]
    if tools.windows:
        flags += ["--host-os=win32", "--host-extralibs=", "--ln_s=cp -f"]
    environment = tools.environment()
    # the pinned archive has no checkout and version.sh otherwise probes git - xlinka
    environment["revision"] = VERSION
    common.run([bash, "--noprofile", "--norc", (source / "configure").as_posix(), *flags], cwd=build_dir, env=environment)
    common.run([bash, "--noprofile", "--norc", "-c", "exec " + shlex.join([make.as_posix(), f"-j{max(1, jobs)}"])],
               cwd=build_dir, env=environment)
    destination = root / "ffmpeg" / rid
    stage = common.stage_for(destination)
    for name, major in MAJORS.items():
        library = f"lib{name}.{major}.dylib"
        shutil.copy2(build_dir / f"lib{name}" / library, stage / library)
    shutil.copy2(source / "COPYING.LGPLv2.1", stage / "LICENSE-ffmpeg.txt")
    (stage / "SOURCE-ffmpeg.txt").write_text(
        f"FFmpeg {VERSION}\n{provenance['url']}\nSHA256 {provenance['sha256']}\n"
        + "\n".join(flags) + "\n", encoding="utf-8")
    common.finish(stage, destination, rid, provenance, tools)


if __name__ == "__main__":
    options = common.arguments(argparse.ArgumentParser(description="Build LGPL FFmpeg shared libraries for macOS screen sharing."))
    build(options.root, options.work, options.rid, options.jobs, toolchain.Toolchain(options, options.work))
