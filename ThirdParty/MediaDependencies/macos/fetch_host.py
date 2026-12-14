# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tarfile
import urllib.request
import zipfile

REPO = Path(__file__).resolve().parents[3]
PACKAGES = (
    ("https://mirror.msys2.org/msys/x86_64/make-4.4.1-3-x86_64.pkg.tar.zst",
     "af0bdba17f06fe037f0194069adaa31a8fe45f1a11381501896aea1fae37bd5d",
     "usr/bin/make.exe", "make"),
    ("https://mirror.msys2.org/mingw/mingw64/mingw-w64-x86_64-nasm-3.02-1-any.pkg.tar.zst",
     "63493c3f1ee2ea71727acfc338c53a6f5a18d1c2c21cdb5d39dea227756e2fe4",
     "mingw64/bin/nasm.exe", "nasm"),
)
SIGNER_URL = "https://github.com/indygreg/apple-platform-rs/releases/download/apple-codesign%2F0.29.0/apple-codesign-0.29.0-i686-pc-windows-msvc.zip"
SIGNER_SHA256 = "fd5aeb908f1d3be60f7e372003772f52a6ce4148106d3aaf22aec6861f5d8a5e"
LLVM_PACKAGE = "clang+llvm-23.1.5-x86_64-pc-windows-msvc"
LLVM_URL = "https://github.com/llvm/llvm-project/releases/download/llvmorg-23.1.5/clang%2Bllvm-23.1.5-x86_64-pc-windows-msvc.tar.zst"
LLVM_SHA256 = "b2be33385ddc86e83511417a060de927ae8b09d1f3017cc3cdce5c73cd5029d7"
LLVM_LICENSE_URL = "https://raw.githubusercontent.com/llvm/llvm-project/llvmorg-23.1.5/llvm/LICENSE.TXT"
LLVM_LICENSE_SHA256 = "8d85c1057d742e597985c7d4e6320b015a9139385cff4cbae06ffc0ebe89afee"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def write_file(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.exists():
        if path.read_bytes() != data:
            raise ValueError(f"Refusing to replace a different tool: {path}")
    else:
        path.write_bytes(data)


def download(url, checksum, path):
    if not path.exists():
        temporary = path.with_suffix(path.suffix + ".part")
        request = urllib.request.Request(url, headers={"User-Agent": "Lumora-build"})
        actual = hashlib.sha256()
        with urllib.request.urlopen(request, timeout=120) as response, temporary.open("wb") as output:
            while block := response.read(1 << 20):
                actual.update(block)
                output.write(block)
        if actual.hexdigest() != checksum:
            raise ValueError(f"Checksum mismatch: {url}")
        temporary.replace(path)
    if digest(path) != checksum:
        raise ValueError(f"Cached package checksum mismatch: {path}")


def stage_llvm_nm(root, downloads, seven_zip):
    archive = downloads / (LLVM_PACKAGE + ".tar.zst")
    download(LLVM_URL, LLVM_SHA256, archive)
    decoder = subprocess.Popen([str(seven_zip), "x", "-so", str(archive)], stdout=subprocess.PIPE)
    executable = None
    try:
        # stream the tar so one missing tool doesn't unpack the whole LLVM installation - xlinka
        with tarfile.open(fileobj=decoder.stdout, mode="r|") as package:
            for item in package:
                if item.name == LLVM_PACKAGE + "/bin/llvm-nm.exe":
                    if not item.isfile():
                        raise ValueError("Expected a regular llvm-nm executable")
                    with package.extractfile(item) as stream:
                        executable = stream.read()
        decoder.stdout.close()
        if decoder.wait() != 0:
            raise ValueError("LLVM archive decompression failed")
    finally:
        decoder.stdout.close()
        if decoder.poll() is None:
            decoder.terminate()
            decoder.wait()
    if executable is None:
        raise ValueError("LLVM archive did not contain llvm-nm.exe")
    license_path = downloads / "LLVM-23.1.5-LICENSE.TXT"
    download(LLVM_LICENSE_URL, LLVM_LICENSE_SHA256, license_path)
    tool = root / "bin/llvm-nm.exe"
    write_file(tool, executable)
    write_file(root / "licenses/llvm/LICENSE.TXT", license_path.read_bytes())
    result = subprocess.run([str(tool), "--version"], text=True, capture_output=True, check=True)
    version = next((line.strip() for line in result.stdout.splitlines() if "LLVM version " in line), "")
    if version != "LLVM version 23.1.5":
        raise ValueError(f"Unexpected llvm-nm version: {result.stdout}")
    print(version)
    return {"url": LLVM_URL, "package_sha256": LLVM_SHA256, "executable_sha256": digest(tool),
            "license_url": LLVM_LICENSE_URL, "license_sha256": LLVM_LICENSE_SHA256, "version": version}


def main():
    parser = argparse.ArgumentParser(description="Stage GNU make, NASM, llvm-nm and ad-hoc signing tools for local Windows cross-builds.")
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--downloads", type=Path, help="package cache; defaults to ROOT/downloads")
    parser.add_argument("--seven-zip", type=Path, default=Path("C:/Program Files/7-Zip/7z.exe"))
    parser.add_argument("--git-root", type=Path, default=Path("C:/Program Files/Git"))
    args = parser.parse_args()
    root = args.root.resolve()
    if root == REPO or root.is_relative_to(REPO):
        parser.error("Build tools belong in an external cache.")
    downloads = args.downloads.resolve() if args.downloads else root / "downloads"
    if downloads == REPO or downloads.is_relative_to(REPO):
        parser.error("Package downloads belong in an external cache.")
    downloads.mkdir(parents=True, exist_ok=True)
    report = {}
    for url, checksum, executable, name in PACKAGES:
        archive = downloads / url.rsplit("/", 1)[-1]
        download(url, checksum, archive)
        unpacked = archive.with_suffix("")
        with unpacked.open("wb") as output:
            subprocess.run([str(args.seven_zip), "x", "-so", str(archive)], stdout=output, check=True)
        with tarfile.open(unpacked) as package:
            member = package.getmember(executable)
            if not member.isfile():
                raise ValueError(f"Expected a regular executable: {executable}")
            with package.extractfile(member) as stream:
                write_file(root / "bin" / Path(executable).name, stream.read())
            for item in package.getmembers():
                if item.isfile() and f"share/licenses/{name}/" in item.name:
                    with package.extractfile(item) as stream:
                        write_file(root / "licenses" / name / Path(item.name).name, stream.read())
        report[name] = {"url": url, "package_sha256": checksum,
                        "executable_sha256": digest(root / "bin" / Path(executable).name)}

    signer_archive = downloads / SIGNER_URL.rsplit("/", 1)[-1]
    download(SIGNER_URL, SIGNER_SHA256, signer_archive)
    with zipfile.ZipFile(signer_archive) as package:
        prefix = "apple-codesign-0.29.0-i686-pc-windows-msvc/"
        write_file(root / "bin/rcodesign.exe", package.read(prefix + "rcodesign.exe"))
        write_file(root / "licenses/apple-codesign/COPYING", package.read(prefix + "COPYING"))
    report["rcodesign"] = {"url": SIGNER_URL, "package_sha256": SIGNER_SHA256,
                           "executable_sha256": digest(root / "bin/rcodesign.exe")}
    report["llvm-nm"] = stage_llvm_nm(root, downloads, args.seven_zip)

    # use Git's existing MSYS runtime without changing its installation - xlinka
    environment = os.environ.copy()
    search = [root / "bin", args.git_root / "usr/bin", args.git_root / "mingw64/bin"]
    environment["PATH"] = os.pathsep.join(map(str, search)) + os.pathsep + environment.get("PATH", "")
    for name in ("make", "nasm", "rcodesign"):
        result = subprocess.run([str(root / "bin" / f"{name}.exe"), "-v" if name == "nasm" else "--version"],
                                env=environment, text=True, capture_output=True, check=True)
        report[name]["version"] = result.stdout.splitlines()[0]
        print(report[name]["version"])
    (root / "host-tools.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print("Tools:", root / "bin")


if __name__ == "__main__":
    main()
