# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import ctypes
import hashlib
import importlib.metadata
import importlib.util
import json
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import zipfile


HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
TAG = "4.8-stable"
SOURCE_SHA512 = "759ffe8910d93e2c06f32019ae88ccaf71992e06cd6da8dbad331b7213533e99e91309a8e4954850a0b56bef052ce74a6758e7ee1fe9ceae02947a77c404938f"
MOLTENVK_VERSION = "1.4.1"
MOLTENVK_SHA256 = "5ea0c259df7ded9a275444820f09cced54d6e5a7c7a31d262de62a5cdb7e15cf"
LLVM_VERSION = "23.1.5"
SDK_VERSION = "26.5"
ARCHES = {"x86_64": 0x01000007, "arm64": 0x0100000C}


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


def sha(path, algorithm="sha256"):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, algorithm).hexdigest()


def run(args, cwd=None, env=None, capture=False, monitor=None):
    print("+ " + " ".join(map(str, args)), flush=True)
    if monitor is not None:
        if capture:
            raise ValueError("Monitored builds must stream their output")
        with subprocess.Popen(list(map(str, args)), cwd=cwd, env=env,
                              creationflags=subprocess.BELOW_NORMAL_PRIORITY_CLASS) as process:
            try:
                while True:
                    try:
                        code = process.wait(timeout=15)
                        break
                    except subprocess.TimeoutExpired:
                        monitor()
            except BaseException:
                if process.poll() is None:
                    subprocess.run(["taskkill.exe", "/PID", str(process.pid), "/T", "/F"],
                                   stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT, check=False)
                process.wait(timeout=30)
                raise
            if code != 0:
                raise subprocess.CalledProcessError(code, args)
        return None
    result = subprocess.run(list(map(str, args)), cwd=cwd, env=env, check=True, text=True,
                            stdout=subprocess.PIPE if capture else None,
                            creationflags=subprocess.BELOW_NORMAL_PRIORITY_CLASS)
    return result.stdout.strip() if capture else None


def external(path):
    path = path.expanduser().resolve()
    if path.is_relative_to(REPO) or REPO.is_relative_to(path):
        raise ValueError(f"Build paths must be outside the repository: {path}")
    return path


def guard(work, building=False, allow_running_game=False):
    free = shutil.disk_usage(work).free / (1 << 30)
    if free < 15:
        raise RuntimeError(f"{work} has {free:.1f} GiB free; at least 15 GiB is required")
    if not building:
        return
    if not allow_running_game:
        processes = run(["tasklist.exe", "/FI", "IMAGENAME eq Lumora.exe", "/FO", "CSV", "/NH"], capture=True)
        if '"lumora.exe"' in processes.lower():
            raise RuntimeError("Close Lumora before compiling engine templates")

    class Memory(ctypes.Structure):
        _fields_ = [("length", ctypes.c_ulong), ("load", ctypes.c_ulong)] + [
            (field, ctypes.c_ulonglong) for field in
            ("total", "available", "total_page", "available_page", "total_virtual", "available_virtual", "extended")]

    status = Memory()
    status.length = ctypes.sizeof(status)
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
        raise ctypes.WinError()
    minimum_ram = 2 if allow_running_game else 8
    if status.available < minimum_ram << 30:
        raise RuntimeError(f"Only {status.available / (1 << 30):.1f} GiB RAM is free; at least {minimum_ram} GiB is required")
    if allow_running_game and status.available_page < 10 << 30:
        raise RuntimeError(f"Only {status.available_page / (1 << 30):.1f} GiB commit is available; at least 10 GiB is required")


def check_inputs(args):
    if os.name != "nt" or sys.version_info < (3, 11):
        raise RuntimeError("Use Windows Python 3.11 or newer")
    for package, expected in (("scons", "4.11.1"), ("zstandard", "0.25.0")):
        if importlib.metadata.version(package) != expected:
            raise RuntimeError(f"Install {package}=={expected} in this Python environment")
    if "OSXCROSS_ROOT" in os.environ:
        raise RuntimeError("Unset OSXCROSS_ROOT before using the Windows LLVM toolchain")
    for name in ("source_archive", "llvm", "sdk", "cxx_headers", "darwin_runtime", "moltenvk_archive"):
        setattr(args, name, getattr(args, name).expanduser().resolve())
    if args.darwin_runtime.is_dir():
        args.darwin_runtime /= "libclang_rt.osx.a"
    for path in (args.source_archive, args.moltenvk_archive, args.darwin_runtime,
                 args.cxx_headers / "__config", args.cxx_headers / "vector",
                 args.sdk / "usr/lib/libSystem.tbd", args.sdk / "usr/lib/libc++.tbd",
                 args.sdk / "System/Library/Frameworks/Metal.framework/Headers/Metal.h"):
        if not path.is_file():
            raise RuntimeError(f"Required build input is missing: {path}")
    settings = args.sdk / "SDKSettings.json"
    if settings.is_file():
        sdk_version = json.loads(settings.read_text(encoding="utf-8"))["Version"]
    else:
        with (args.sdk / "SDKSettings.plist").open("rb") as stream:
            sdk_version = plistlib.load(stream)["Version"]
    if sdk_version != SDK_VERSION:
        raise RuntimeError(f"Expected macOS SDK {SDK_VERSION}; found {sdk_version}")
    for path, algorithm, expected in ((args.source_archive, "sha512", SOURCE_SHA512),
                                      (args.moltenvk_archive, "sha256", MOLTENVK_SHA256)):
        if sha(path, algorithm) != expected:
            raise RuntimeError(f"Checksum mismatch: {path}")
    for name in ("clang", "clang++", "ld.lld", "llvm-ar", "llvm-ranlib"):
        if not (args.llvm / "bin" / (name + ".exe")).is_file():
            raise RuntimeError(f"Missing LLVM executable: {name}")
    clang = run([args.llvm / "bin/clang.exe", "--version"], capture=True)
    if f"clang version {LLVM_VERSION} " not in clang:
        raise RuntimeError(f"Expected LLVM {LLVM_VERSION}; found {clang}")
    linker = run([args.llvm / "bin/ld.lld.exe", "-flavor", "darwin", "--version"], capture=True)
    return {"clang": clang, "linker": linker, "sdk": sdk_version, "scons": "4.11.1", "zstandard": "0.25.0",
            "python": sys.version, "compiler_rt_sha256": sha(args.darwin_runtime),
            "libcxx_config_sha256": sha(args.cxx_headers / "__config")}


def environment(args, work):
    tools = work / "tools"
    tools.mkdir(exist_ok=True)
    linker = tools / "ld64.lld.exe"
    original = args.llvm / "bin/ld.lld.exe"
    if not linker.exists():
        try:
            os.link(original, linker)
        except OSError:
            shutil.copy2(original, linker)
    if sha(linker) != sha(original):
        raise RuntimeError("The local Mach-O linker alias no longer matches LLVM")
    env = dict(os.environ)
    paths = [p for p in env.get("PATH", "").split(os.pathsep) if p and not (Path(p) / "git.exe").exists()]
    env.update({"PATH": os.pathsep.join([str(args.llvm / "bin"), str(tools)] + paths),
                "APPLE_LLVM_CROSS": "1", "GODOT_VERSION_STATUS": TAG.split("-", 1)[1], "BUILD_NAME": "custom_build",
                "PYTHONDONTWRITEBYTECODE": "1"})
    for name in ("CC", "CXX", "CCACHE", "CFLAGS", "CXXFLAGS", "LDFLAGS", "SDKROOT",
                 "CPATH", "C_INCLUDE_PATH", "CPLUS_INCLUDE_PATH", "LIBRARY_PATH"):
        env.pop(name, None)
    return env, linker


def check_binary(path, arch, macho):
    slices = macho.read(path)
    if len(slices) != 1 or slices[0].cpu != ARCHES[arch]:
        raise RuntimeError(f"Unexpected Mach-O architecture: {path}")
    item = slices[0]
    if not (11, 0, 0) <= item.minimum <= (13, 0, 0):
        raise RuntimeError(f"Unexpected minimum macOS version in {path}: {item.minimum}")
    for dependency in item.dependencies:
        if not dependency.startswith(("/usr/lib/", "/System/Library/")):
            raise RuntimeError(f"Unbundled dependency in {path}: {dependency}")
    with path.open("rb") as stream:
        if (TAG.replace("-", ".") + ".mono.").encode() not in stream.read():
            raise RuntimeError(f"Missing .NET Godot {TAG} version marker: {path}")
    return {"arch": arch, "minimum_macos": item.minimum,
            "dependencies": item.dependencies, "sha256": sha(path)}


def package(source, destination, binaries):
    destination.parent.mkdir(parents=True, exist_ok=True)
    prefix = "macos_template.app/"
    with zipfile.ZipFile(destination, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        template = source / "misc/dist/macos_template.app"
        for path in sorted(template.rglob("*")):
            if path.is_file():
                archive.write(path, prefix + path.relative_to(template).as_posix())
        for name, binary in binaries.items():
            entry = zipfile.ZipInfo(prefix + "Contents/MacOS/" + name)
            entry.create_system = 3
            entry.external_attr = 0o100755 << 16
            entry.compress_type = zipfile.ZIP_DEFLATED
            with binary.open("rb") as src, archive.open(entry, "w", force_zip64=True) as dst:
                shutil.copyfileobj(src, dst, 1 << 20)
    with zipfile.ZipFile(destination) as archive:
        if archive.testzip() is not None or prefix + "Contents/Info.plist" not in archive.namelist():
            raise RuntimeError("Invalid macOS template ZIP")
        for name, binary in binaries.items():
            entry = archive.getinfo(prefix + "Contents/MacOS/" + name)
            with archive.open(entry) as stream:
                digest = hashlib.file_digest(stream, "sha256").hexdigest()
            if digest != sha(binary) or not (entry.external_attr >> 16) & 0o111:
                raise RuntimeError(f"Template ZIP changed or lost executable permissions: {name}")


def main():
    parser = argparse.ArgumentParser()
    for name in ("work", "lock", "source-archive", "llvm", "sdk", "moltenvk-archive"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--cxx-headers", "--libcxx", type=Path, required=True)
    parser.add_argument("--darwin-runtime", "--compiler-rt", type=Path, required=True)
    parser.add_argument("--jobs", type=int, default=1, choices=range(1, 5))
    parser.add_argument("--allow-running-game", action="store_true")
    parser.add_argument("--prepare-only", action="store_true")
    parser.add_argument("--resume", action="store_true")
    args = parser.parse_args()
    if args.allow_running_game and args.jobs != 1:
        parser.error("--allow-running-game requires --jobs=1")
    sys.dont_write_bytecode = True
    work, lock = external(args.work), external(args.lock)
    tools = check_inputs(args)
    if work.exists() and not args.resume:
        raise RuntimeError("--work already exists; use --resume with the same inputs")
    if args.resume and not (work / "build-inputs.json").is_file():
        raise RuntimeError("No recorded build inputs in --work")
    if (work / f"out-{TAG}").exists():
        raise RuntimeError("Refusing to overwrite existing build outputs")
    work.mkdir(parents=True, exist_ok=True)
    guard(work, not args.prepare_only, args.allow_running_game)
    inputs = {"godot": TAG, "source_sha512": SOURCE_SHA512, "moltenvk": MOLTENVK_VERSION,
              "moltenvk_sha256": MOLTENVK_SHA256, "tools": tools,
              "paths": {key: str(getattr(args, key)) for key in
                        ("source_archive", "llvm", "sdk", "cxx_headers", "darwin_runtime", "moltenvk_archive")},
              "patches": {p.name: sha(p) for p in sorted((HERE / "patches").glob("*.gdpatch"))}}
    record = work / "build-inputs.json"
    if record.exists() and json.loads(record.read_text(encoding="utf-8")) != inputs:
        raise RuntimeError("Build inputs changed; use a new work directory")
    lock.parent.mkdir(parents=True, exist_ok=True)
    with lock.open("x", encoding="utf-8") as held:
        held.write(json.dumps({"pid": os.getpid(), "work": str(work)}))
        held.flush()
        try:
            record.write_text(json.dumps(inputs, indent=2) + "\n", encoding="utf-8")
            build = load("godot_build", HERE / "build.py")
            source = work / f"godot-{TAG}"
            if not source.exists():
                build.unpack(str(args.source_archive), str(source), lambda name: True)
                (source / ".archive-complete").write_text(SOURCE_SHA512, encoding="ascii")
            if not (source / ".archive-complete").is_file():
                raise RuntimeError("Source extraction was interrupted; use a new work directory")
            molten = work / "moltenvk"
            if not molten.exists():
                build.unpack(str(args.moltenvk_archive), str(molten), lambda name: True)
                (molten / ".archive-complete").write_text(MOLTENVK_SHA256, encoding="ascii")
            if not (molten / ".archive-complete").is_file():
                raise RuntimeError("MoltenVK extraction was interrupted; use a new work directory")
            libraries = list(molten.rglob("macos-arm64_x86_64/libMoltenVK.a"))
            if len(libraries) != 1:
                raise RuntimeError("Expected one universal static MoltenVK library")
            env, linker = environment(args, work)
            run([sys.executable, "-I", HERE / "patcher.py", "--source", source], env=env)
            run([sys.executable, "-I", HERE / "patcher.py", "--source", source, "--check"], env=env)
            if args.prepare_only:
                print(f"Prepared {source}; no compilation was run")
                return
            common = ["platform=macos", "module_mono_enabled=yes", "accesskit=no", "angle=no", "tests=no",
                      "debug_symbols=no", "lto=none", "generate_bundle=no", "use_volk=no", "vulkan=yes",
                      f"linkflags=-Wl,--threads={args.jobs}",
                      f"vulkan_sdk_path={libraries[0].parent.parent.as_posix()}",
                      f"MACOS_SDK_PATH={args.sdk.as_posix()}", f"apple_cxx_headers={args.cxx_headers.as_posix()}",
                      f"apple_runtime={args.darwin_runtime.as_posix()}", f"apple_linker={linker.as_posix()}"]
            macho = load("macho", HERE.parent / "MediaDependencies/macos/macho.py")
            binaries, checks = {}, {}
            for arch in ARCHES:
                for kind in ("debug", "release"):
                    guard(work, True, args.allow_running_game)
                    run([sys.executable, "-m", "SCons", *common, f"target=template_{kind}", f"arch={arch}",
                         f"-j{args.jobs}"], cwd=source, env=env,
                        monitor=lambda: guard(work, True, args.allow_running_game))
                    binary = source / "bin" / f"godot.macos.template_{kind}.{arch}.mono"
                    checks[binary.name] = check_binary(binary, arch, macho)
                    binaries[f"godot_macos_{kind}.{arch}"] = binary
            out = work / f"out-{TAG}"
            package(source, out / "templates/macos.zip", binaries)
            licenses = out / "licenses"
            licenses.mkdir()
            for name in ("LICENSE.txt", "COPYRIGHT.txt"):
                shutil.copy2(source / name, licenses / ("Godot-" + name))
            notices = [p for p in molten.rglob("*") if p.is_file() and
                       (p.name.upper().startswith(("LICENSE", "NOTICE")) or "acknowledgement" in p.name.lower())]
            if not notices:
                raise RuntimeError("MoltenVK license files are missing")
            for notice in notices:
                target = licenses / "MoltenVK" / notice.relative_to(molten)
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(notice, target)
            report = {**inputs, "binaries": checks, "managed_bindings": "not generated or replaced",
                      "files": {p.relative_to(out).as_posix(): sha(p) for p in sorted(out.rglob("*")) if p.is_file()}}
            (out / "build.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
            print(f"Native .NET export templates: {out}. Managed bindings were not generated or replaced.")
        finally:
            held.close()
            lock.unlink()


if __name__ == "__main__":
    main()

