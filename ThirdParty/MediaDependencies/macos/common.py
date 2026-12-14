# Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
# Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import urllib.request

import macho
import signatures

REPO = Path(__file__).resolve().parents[3]
DEFAULT_ROOT = REPO.parent / "LumoraBuildCache" / "native"
ARCHES = {"osx-x64": "x86_64", "osx-arm64": "arm64"}


def external(path):
    path = Path(path).resolve()
    if path == REPO or path.is_relative_to(REPO):
        raise ValueError(f"Native files and build work must stay outside the repository: {path}")
    return path


def digest(path):
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def download(url, destination, expected=None):
    destination = Path(destination)
    destination.parent.mkdir(parents=True, exist_ok=True)
    if not destination.is_file() or (expected and digest(destination) != expected):
        temporary = destination.with_suffix(destination.suffix + ".part")
        request = urllib.request.Request(url, headers={"User-Agent": "lumora-native-build"})
        with urllib.request.urlopen(request, timeout=300) as response, temporary.open("wb") as output:
            shutil.copyfileobj(response, output, 1 << 20)
        if expected and digest(temporary) != expected:
            temporary.unlink()
            raise ValueError(f"Checksum mismatch for {url}")
        temporary.replace(destination)
    return destination


def source(work, repository, commit, expected=None):
    url = f"https://codeload.github.com/{repository}/tar.gz/{commit}"
    archive = download(url, work / "downloads" / f"{repository.split('/')[-1]}-{commit}.tar.gz", expected)
    destination = work / "sources" / f"{repository.split('/')[-1]}-{commit}"
    if not destination.exists():
        destination.parent.mkdir(parents=True, exist_ok=True)
        with tarfile.open(archive, "r:gz") as contents:
            contents.extractall(destination.parent, filter="data")
    if not destination.is_dir():
        raise ValueError(f"Source archive did not contain {destination.name}")
    return destination, {"url": url, "commit": commit, "sha256": digest(archive)}


def run(arguments, cwd=None, env=None):
    print(" ".join(map(str, arguments)), flush=True)
    subprocess.run(list(map(str, arguments)), cwd=cwd, env=env, check=True,
                   creationflags=0x00004000 if os.name == "nt" else 0)


def tool_versions(*names, env=None):
    return {name: subprocess.check_output([name, "-v" if Path(name).stem == "nasm" else "--version"],
                                         text=True, env=env).splitlines()[0] for name in names}


def stage_for(destination):
    destination = external(destination)
    if destination.exists():
        raise ValueError(f"Refusing to replace an existing bundle: {destination}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    return Path(tempfile.mkdtemp(prefix=destination.name + ".partial-", dir=destination.parent))


def finish(stage, destination, rid, provenance, tools, minimum="13.0"):
    for path, slices in macho.binaries(stage).items():
        if len(slices) > 1:
            macho.thin(path, rid)
    # install name edits invalidate signatures even when the code bytes stay the same - xlinka
    macho.relocate(stage, tools.install_name_tool())
    files = macho.validate(stage, rid, minimum)
    for path in files:
        tools.sign(path)
        signatures.verify_adhoc(path)
    macho.validate(stage, rid, minimum)
    manifest = {"rid": rid, "minimum_macos": minimum, "source": provenance, "signing": "adhoc",
                "files": {str(path.relative_to(stage)).replace(os.sep, "/"): digest(path)
                          for path in sorted(stage.rglob("*")) if path.is_file()}}
    (stage / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    stage.rename(destination)
    print("Prepared", destination)


def check_bundle(root, rid):
    root = Path(root).resolve()
    manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
    if manifest["rid"] != rid:
        raise ValueError(f"Wrong RID in {root / 'manifest.json'}")
    expected = manifest["files"]
    actual = {path.relative_to(root).as_posix() for path in root.rglob("*") if path.is_file() and path != root / "manifest.json"}
    if actual != set(expected):
        raise ValueError(f"Bundle files changed: {root}")
    for name, checksum in expected.items():
        path = (root / name).resolve()
        if not path.is_relative_to(root) or digest(path) != checksum:
            raise ValueError(f"Bundle hash mismatch: {path}")
    binaries = macho.validate(root, rid, manifest["minimum_macos"])
    if manifest.get("signing") == "adhoc":
        for path in binaries:
            signatures.verify_adhoc(path)
    return binaries


def arguments(parser):
    import toolchain

    parser.add_argument("--rid", choices=ARCHES, required=True)
    parser.add_argument("--root", type=Path, default=os.environ.get("LUMORA_NATIVE_ROOT", DEFAULT_ROOT))
    parser.add_argument("--work", type=Path, required=True)
    parser.add_argument("--jobs", type=int, default=1)
    toolchain.arguments(parser)
    return parser.parse_args()
