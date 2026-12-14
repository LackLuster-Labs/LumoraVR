# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import os
import json
from pathlib import Path
import shlex
import shutil
import subprocess
import sys

import common


def arguments(parser):
    parser.add_argument("--sdk", type=Path, default=os.environ.get("MACOS_SDK_PATH"))
    parser.add_argument("--darwin-runtime", "--compiler-rt", type=Path, help="libclang_rt.osx.a or its directory")
    parser.add_argument("--cxx-headers", "--libcxx", type=Path, help="Apple libc++ include/c++/v1 directory")
    parser.add_argument("--llvm", type=Path, help="LLVM installation or its bin directory")
    parser.add_argument("--tools", type=Path, action="append", default=[], help="extra build-tool directory; repeat if needed")


class Toolchain:
    def __init__(self, options, work):
        self.windows = sys.platform == "win32"
        if sys.platform not in ("win32", "darwin"):
            raise ValueError("Use the Windows cross toolchain or a local macOS toolchain")
        self.work = common.external(work)
        self.paths = [path.resolve() for path in options.tools]
        self.llvm = options.llvm.resolve() if options.llvm else None
        if self.llvm and (self.llvm / "bin").is_dir():
            self.llvm /= "bin"
        if self.llvm:
            self.paths.insert(0, self.llvm)
        if self.windows:
            git = Path(os.environ.get("ProgramFiles", "C:/Program Files")) / "Git"
            self.paths += [path for path in (git / "usr/bin", git / "mingw64/bin") if path.is_dir()]
        self.sdk = options.sdk.resolve() if options.sdk else None
        self.runtime = options.darwin_runtime.resolve() if options.darwin_runtime else None
        if self.runtime and self.runtime.is_file():
            self.runtime = self.runtime.parent
        self.cxx_headers = options.cxx_headers.resolve() if options.cxx_headers else None
        if not self.windows and not self.sdk:
            self.sdk = Path(subprocess.check_output(
                ["xcrun", "--sdk", "macosx", "--show-sdk-path"], text=True).strip())
        if not self.windows and not self.llvm:
            self.paths.insert(0, Path(subprocess.check_output(["xcrun", "--find", "clang"], text=True).strip()).parent)

    def tool(self, name):
        for directory in self.paths:
            for suffix in (".exe", "") if self.windows else ("",):
                path = directory / (name + suffix)
                if path.is_file():
                    return path
        located = shutil.which(name)
        if located:
            return Path(located)
        if self.windows:
            program_files = Path(os.environ.get("ProgramFiles", "C:/Program Files"))
            defaults = {"7z": program_files / "7-Zip/7z.exe",
                        "bash": program_files / "Git/usr/bin/bash.exe",
                        "cmake": program_files / "CMake/bin/cmake.exe"}
            if name in defaults and defaults[name].is_file():
                return defaults[name]
        raise ValueError(f"Missing {name}; add its directory with --tools")

    def build_ready(self):
        if not self.sdk or not (self.sdk / "usr/lib/libSystem.tbd").is_file():
            raise ValueError("--sdk must point to a macOS SDK containing usr/lib/libSystem.tbd")
        if self.windows:
            if not self.llvm:
                raise ValueError("Windows cross builds require --llvm")
            if not self.runtime or not (self.runtime / "libclang_rt.osx.a").is_file():
                raise ValueError("Windows cross builds require --darwin-runtime with libclang_rt.osx.a")
            if not self.cxx_headers or not (self.cxx_headers / "vector").is_file():
                raise ValueError("Windows cross builds require --cxx-headers pointing to Apple's include/c++/v1")
        for name in ("clang", "clang++"):
            self.tool(name)
        if self.windows:
            self.tool("rcodesign")

    def environment(self):
        environment = os.environ.copy()
        for name in ("CC", "CXX", "AS", "AR", "RANLIB", "STRIP", "CFLAGS", "CXXFLAGS", "CPPFLAGS",
                     "OBJCFLAGS", "LDFLAGS", "CPATH", "C_INCLUDE_PATH", "CPLUS_INCLUDE_PATH", "LIBRARY_PATH"):
            environment.pop(name, None)
        environment["PATH"] = os.pathsep.join(map(str, self.paths)) + os.pathsep + environment.get("PATH", "")
        if self.sdk:
            environment["SDKROOT"] = str(self.sdk)
        environment["MACOSX_DEPLOYMENT_TARGET"] = "13.0"
        if self.windows:
            environment.pop("MSYS2_ARG_CONV_EXCL", None)
            environment.pop("MSYS_NO_PATHCONV", None)
        return environment

    def aliases(self):
        destination = self.work / "tool-aliases"
        destination.mkdir(parents=True, exist_ok=True)
        for name, source in (("ld64.lld", "ld.lld"), ("lld-link", "ld.lld"), ("llvm-install-name-tool", "llvm-objcopy")):
            target = destination / (name + ".exe")
            original = self.tool(source)
            if not target.exists() or common.digest(target) != common.digest(original):
                shutil.copy2(original, target)
        return destination

    def compiler_flags(self, rid, cxx=False):
        arch = common.ARCHES[rid]
        flags = [f"--target={arch}-apple-macos13.0", "-isysroot", self.sdk.as_posix()]
        if cxx and self.cxx_headers:
            flags += ["-nostdinc++", "-isystem", self.cxx_headers.as_posix()]
        return flags

    def link_flags(self):
        if not self.windows:
            return ["-Wl,-headerpad_max_install_names"]
        linker = self.aliases() / "ld64.lld.exe"
        return [f"--ld-path={linker.as_posix()}", "-Wl,-headerpad_max_install_names",
                "-L" + self.runtime.as_posix(), "-lclang_rt.osx"]

    def ffmpeg_wrappers(self, rid):
        # configure stores compiler commands unquoted so keep its wrapper paths relative - xlinka
        destination = self.work / "ffmpeg" / rid / "tools"
        destination.mkdir(parents=True, exist_ok=True)
        tools = {"cc": "clang", "cxx": "clang++", "objcc": "clang", "as": "clang", "ld": "clang",
                 "hostcc": "clang", "hostld": "clang", "nm": "llvm-nm" if self.windows else "nm",
                 "ar": "llvm-ar" if self.windows else "ar",
                 "ranlib": "llvm-ranlib" if self.windows else "ranlib",
                 "strip": "llvm-strip" if self.windows else "strip", "nasm": "nasm"}
        for name, executable in tools.items():
            command = [self.tool(executable).as_posix()]
            if name in ("cc", "cxx", "objcc", "as", "ld"):
                command += self.compiler_flags(rid, name == "cxx")
            if name == "ld":
                command += self.link_flags()
            if self.windows and name in ("hostcc", "hostld"):
                command += ["--target=x86_64-pc-windows-msvc"]
                if name == "hostld":
                    command += ["-fuse-ld=lld", "-B" + self.aliases().as_posix()]
            path = destination / name
            path.write_text("#!/bin/sh\nexec " + shlex.join(command) + ' "$@"\n', encoding="utf-8", newline="\n")
            path.chmod(0o755)
        return destination

    def sign(self, path):
        if self.windows:
            config = self.work / "adhoc-signing.toml"
            config.write_text("", encoding="utf-8")
            common.run([self.tool("rcodesign"), "--config-file", config, "sign", path])
        else:
            common.run(["/usr/bin/codesign", "--force", "--sign", "-", path])
            common.run(["/usr/bin/codesign", "--verify", "--strict", path])

    def install_name_tool(self):
        return self.aliases() / "llvm-install-name-tool.exe" if self.windows else Path("/usr/bin/install_name_tool")

    def provenance(self):
        result = {"host": sys.platform, "sdk": str(self.sdk), "llvm": str(self.llvm),
                  "darwin_runtime": str(self.runtime), "cxx_headers": str(self.cxx_headers),
                  "clang": subprocess.check_output([self.tool("clang"), "--version"], text=True).splitlines()[0]}
        settings = self.sdk / "SDKSettings.json"
        if settings.is_file():
            result["sdk_version"] = json.loads(settings.read_text(encoding="utf-8"))["Version"]
        if self.runtime:
            result["darwin_runtime_sha256"] = common.digest(self.runtime / "libclang_rt.osx.a")
        if self.cxx_headers:
            result["libcxx_config_sha256"] = common.digest(self.cxx_headers / "__config")
        return result
