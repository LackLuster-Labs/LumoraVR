# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import shutil

import common
import toolchain

COMMIT = "e0b52347c6e52de2827ec957a9ebf00ce3c54f79"
VERSION = "6.0.4"
SOURCE_SHA256 = "00e4bf0b9d9d8e9b346fa3dd859c3ce5f3438451822d5933c07f65a76fc04745"


def build(root, work, rid, jobs, tools):
    tools.build_ready()
    cmake, ninja = tools.tool("cmake"), tools.tool("ninja")
    root, work = common.external(root), common.external(work)
    source, provenance = common.source(work, "assimp/assimp", COMMIT, SOURCE_SHA256)
    provenance["tools"] = common.tool_versions(str(cmake), str(ninja), env=tools.environment())
    provenance["toolchain"] = tools.provenance()
    build_dir = work / "assimp" / rid
    build_dir.mkdir(parents=True, exist_ok=True)
    flags = ["-DCMAKE_BUILD_TYPE=Release", "-DBUILD_SHARED_LIBS=ON", "-DASSIMP_BUILD_TESTS=OFF",
             "-DASSIMP_BUILD_ASSIMP_TOOLS=OFF", "-DASSIMP_WARNINGS_AS_ERRORS=OFF",
             "-DASSIMP_IGNORE_GIT_HASH=ON", "-DASSIMP_BUILD_USE_CCACHE=OFF",
             "-DASSIMP_BUILD_ZLIB=OFF", "-DASSIMP_BUILD_MINIZIP=ON",
             f"-DZLIB_INCLUDE_DIR={tools.sdk.as_posix()}/usr/include",
             f"-DZLIB_LIBRARY={tools.sdk.as_posix()}/usr/lib/libz.tbd",
             "-DASSIMP_BUILD_DRACO=OFF", "-DASSIMP_BUILD_USD_IMPORTER=OFF",
             "-DCMAKE_MACOSX_RPATH=ON", "-DCMAKE_INSTALL_NAME_DIR=@rpath",
             "-DCMAKE_OSX_DEPLOYMENT_TARGET=13.0", f"-DCMAKE_OSX_SYSROOT={tools.sdk.as_posix()}",
             f"-DCMAKE_OSX_ARCHITECTURES={common.ARCHES[rid]}",
             "-DCMAKE_SYSTEM_NAME=Darwin", f"-DCMAKE_SYSTEM_PROCESSOR={common.ARCHES[rid]}",
             f"-DCMAKE_C_COMPILER={tools.tool('clang').as_posix()}",
             f"-DCMAKE_CXX_COMPILER={tools.tool('clang++').as_posix()}",
             f"-DCMAKE_C_COMPILER_TARGET={common.ARCHES[rid]}-apple-macos13.0",
             f"-DCMAKE_CXX_COMPILER_TARGET={common.ARCHES[rid]}-apple-macos13.0",
             f"-DCMAKE_MAKE_PROGRAM={ninja.as_posix()}"]
    if tools.windows:
        flags += ["-DCMAKE_PLATFORM_NO_VERSIONED_SONAME=ON",
                  f"-DCMAKE_AR={tools.tool('llvm-ar').as_posix()}",
                  f"-DCMAKE_RANLIB={tools.tool('llvm-ranlib').as_posix()}",
                  f"-DCMAKE_INSTALL_NAME_TOOL={tools.install_name_tool().as_posix()}",
                  f"-DCMAKE_CXX_FLAGS=-nostdinc++ -isystem \"{tools.cxx_headers.as_posix()}\""]
    link_flags = " ".join('"' + value + '"' if ' ' in value else value for value in tools.link_flags())
    flags += [f"-DCMAKE_SHARED_LINKER_FLAGS={link_flags}", f"-DCMAKE_EXE_LINKER_FLAGS={link_flags}"]
    common.run([cmake, "-S", source, "-B", build_dir, "-G", "Ninja", *flags], env=tools.environment())
    common.run([cmake, "--build", build_dir, "--parallel", max(1, jobs), "--target", "assimp"], env=tools.environment())
    library = build_dir / "bin" / ("libassimp.dylib" if tools.windows else f"libassimp.{VERSION}.dylib")
    if not library.is_file():
        raise ValueError(f"Assimp output missing: {library}")
    destination = root / "assimp" / rid
    stage = common.stage_for(destination)
    shutil.copy2(library, stage / "libassimp.dylib")
    shutil.copy2(source / "LICENSE", stage / "LICENSE-assimp.txt")
    (stage / "SOURCE-assimp.txt").write_text(
        f"Assimp {VERSION}\n{provenance['url']}\nSHA256 {provenance['sha256']}\n"
        + "\n".join(flags) + "\n", encoding="utf-8")
    common.finish(stage, destination, rid, provenance, tools)


if __name__ == "__main__":
    options = common.arguments(argparse.ArgumentParser(description="Build portable Assimp 6.0.4 with Apple's system C++ runtime."))
    build(options.root, options.work, options.rid, options.jobs, toolchain.Toolchain(options, options.work))
