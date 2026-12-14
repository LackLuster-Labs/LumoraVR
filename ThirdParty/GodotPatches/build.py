# custom templates stay under --work so installed Godot templates keep their own files - xlinka
import argparse, hashlib, os, re, shutil, subprocess, sys, tarfile, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
PRESETS = os.path.join(REPO, "LumoraGodot", "export_presets.cfg")
BELOW_NORMAL = 0x00004000
MIN_FREE_GB = 10
COMMON = ["platform=windows", "module_mono_enabled=yes", "d3d12=no", "accesskit=no", "tests=no", "debug_symbols=no"]
LINUX_COMMON = ["platform=linuxbsd", "module_mono_enabled=yes", "accesskit=no", "tests=no", "debug_symbols=no"]

LLVM = ("clang+llvm-23.1.5-x86_64-pc-windows-msvc",
        "https://github.com/llvm/llvm-project/releases/download/llvmorg-23.1.5/%s.tar.xz",
        "62fdada7f6fa2b73856486dfbbdba3d2c1882991621615bcb55c60207611c6d4")
LLVM_TOOLS = ["clang.exe", "clang++.exe", "ld.lld.exe", "llvm-ar.exe", "llvm-ranlib.exe", "llvm-readelf.exe",
              "llvm-objdump.exe", "llvm-objcopy.exe", "llvm-strip.exe"]
SDK_TAG = "godot-2026.05.x-1"
SDK_URL = "https://github.com/godotengine/buildroot/releases/download/%s/%s.tar.bz2"
SDKS = {
    "x86_64": ("x86_64-godot-linux-gnu", "9ecde61f7d500ffbd8cffddef3149a01984802c033ca19935d25e28293f34bb8"),
    "arm64": ("aarch64-godot-linux-gnu", "2550952e511548d636fadce1ef09c7017a123f077918dac2a838975f4a2a43c3"),
}
ELF_MACHINE = {"x86_64": 62, "arm64": 183}


def free_gb(path):
    return shutil.disk_usage(path).free / (1 << 30)


def guard(work, what):
    gb = free_gb(work)
    print("== %s (%.1f GB free)" % (what, gb), flush=True)
    if gb < MIN_FREE_GB:
        sys.exit("stopping, under %d GB free on the work drive" % MIN_FREE_GB)


def status_of(tag):
    # archive version.py omits the beta number needed to match the .NET packages - xlinka
    return tag.split("-", 1)[1] if "-" in tag else "stable"


def run(cmd, cwd, log, env=None):
    print("   " + (cmd if isinstance(cmd, str) else " ".join(cmd)), flush=True)
    with open(log, "a", encoding="utf-8") as f:
        p = subprocess.run(cmd, cwd=cwd, stdout=f, stderr=subprocess.STDOUT, env=env, creationflags=BELOW_NORMAL, shell=isinstance(cmd, str))
    if p.returncode != 0:
        sys.exit("failed (%d), see %s" % (p.returncode, log))


def vcvars():
    vswhere = os.path.join(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)"), "Microsoft Visual Studio", "Installer", "vswhere.exe")
    vs = subprocess.run([vswhere, "-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                         "-property", "installationPath"], capture_output=True, text=True).stdout.strip()
    if not vs:
        sys.exit("no Visual Studio C++ tools found")
    return os.path.join(vs, "VC", "Auxiliary", "Build", "vcvars64.bat")


def venv(work):
    py = os.path.join(work, "pyenv", "Scripts", "python.exe")
    if not os.path.exists(py):
        subprocess.run([sys.executable, "-m", "venv", os.path.join(work, "pyenv")], check=True)
        subprocess.run([py, "-m", "pip", "install", "--quiet", "scons", "zstandard"], check=True)
    return py


def scons(work, src, py, target, jobs, log):
    cmd = '"%s" > nul && "%s" -m SCons %s target=%s -j%d' % (vcvars(), py, " ".join(COMMON), target, jobs)
    run(cmd, src, log)


def fetch_patched(work, tag, log):
    guard(work, "fetch and patch")
    run([sys.executable, "-I", os.path.join(HERE, "patcher.py"), "--tag", tag, "--work", work], work, log)


def clean(src):
    shutil.rmtree(src, ignore_errors=True)
    print("removed", src)


def windows(a):
    work = os.path.abspath(a.work)
    os.makedirs(work, exist_ok=True)
    os.environ["GODOT_VERSION_STATUS"] = status_of(a.tag)
    steps = (a.steps or "fetch,editor,glue,templates,copy").split(",")
    src = os.path.join(work, "godot-%s" % a.tag)
    log = os.path.join(work, "build-%s.log" % a.tag)
    out = os.path.join(work, "out-%s" % a.tag)
    if "fetch" in steps:
        fetch_patched(work, a.tag, log)
    py = venv(work)
    exe = os.path.join(src, "bin", "godot.windows.editor.x86_64.mono.exe")
    if "editor" in steps:
        guard(work, "editor")
        scons(work, src, py, "editor", a.jobs, log)
        # scons can reuse objects with the previous version string - xlinka
        ver = subprocess.run([exe.replace(".exe", ".console.exe"), "--headless", "--version"], capture_output=True, text=True).stdout.strip()
        print("   built", ver, flush=True)
        if (".%s." % status_of(a.tag)) not in ver:
            sys.exit("version says %s not %s, delete bin/obj and build again" % (ver, status_of(a.tag)))
    if "glue" in steps:
        guard(work, ".NET glue and assemblies")
        run([exe, "--headless", "--generate-mono-glue", os.path.join("modules", "mono", "glue")], src, log)
        run([py, os.path.join("modules", "mono", "build_scripts", "build_assemblies.py"), "--godot-output-dir=bin", "--godot-platform=windows"], src, log)
    for target in ("template_release", "template_debug"):
        if "templates" in steps or target in steps:
            guard(work, target)
            scons(work, src, py, target, a.jobs, log)
            built = os.path.join(src, "bin", "godot.windows.%s.x86_64.mono.console.exe" % target)
            if not os.path.exists(built):
                built = built.replace(".console.exe", ".exe")
            ver = subprocess.run([built, "--headless", "--version"], capture_output=True, text=True).stdout.strip().splitlines()
            print("   built", ver[0] if ver else "?", flush=True)
            if not ver or (".%s." % status_of(a.tag)) not in ver[0]:
                sys.exit("%s says %s not %s, delete bin/obj and build again" % (target, ver, status_of(a.tag)))
    if "copy" in steps:
        guard(work, "copy")
        bin_dir = os.path.join(src, "bin")
        os.makedirs(os.path.join(out, "templates"), exist_ok=True)
        os.makedirs(os.path.join(out, "editor"), exist_ok=True)
        for f in ("godot.windows.editor.x86_64.mono.exe", "godot.windows.editor.x86_64.mono.console.exe"):
            if os.path.exists(os.path.join(bin_dir, f)):
                shutil.copy2(os.path.join(bin_dir, f), os.path.join(out, "editor", f))
        if os.path.isdir(os.path.join(bin_dir, "GodotSharp")):
            if os.path.isdir(os.path.join(out, "editor", "GodotSharp")):
                shutil.rmtree(os.path.join(out, "editor", "GodotSharp"))
            shutil.copytree(os.path.join(bin_dir, "GodotSharp"), os.path.join(out, "editor", "GodotSharp"))
        for kind in ("release", "debug"):
            exe = os.path.join(bin_dir, "godot.windows.template_%s.x86_64.mono.exe" % kind)
            if not os.path.exists(exe):
                continue
            shutil.copy2(exe, os.path.join(out, "templates", "windows_%s_x86_64.exe" % kind))
            con = os.path.join(bin_dir, "godot.windows.template_%s.x86_64.mono.console.exe" % kind)
            if os.path.exists(con):
                shutil.copy2(con, os.path.join(out, "templates", "windows_%s_x86_64_console.exe" % kind))
        print("outputs in", out)
    if "clean" in steps:
        clean(src)


def download(url, path, sha256):
    if os.path.exists(path) and sha_of(path) == sha256:
        return
    os.makedirs(os.path.dirname(path), exist_ok=True)
    print("   downloading", url, flush=True)
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "build"})) as r, open(path + ".part", "wb") as f:
        while True:
            chunk = r.read(1 << 20)
            if not chunk:
                break
            f.write(chunk)
    if sha_of(path + ".part") != sha256:
        os.remove(path + ".part")
        sys.exit("checksum doesnt match for %s, dodgy download, run it again" % os.path.basename(path))
    os.replace(path + ".part", path)


def sha_of(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            chunk = f.read(1 << 22)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def safe(rel):
    parts = rel.split("/")
    return rel and not rel.startswith("/") and ".." not in parts and ":" not in rel


def copy_link(src, dst):
    # hard links avoid Windows symlink privileges and duplicate library storage - xlinka
    if os.path.exists(dst):
        os.remove(dst)
    try:
        os.link(src, dst)
    except OSError:
        shutil.copyfile(src, dst)


def unpack(arc, dest, wanted, extra_links=()):
    # resolve links after extraction so Windows needs no symlink privileges - xlinka
    # preserve lib/lib64 aliases because linker scripts resolve them inside the sysroot - xlinka
    files, links = set(), {}
    with tarfile.open(arc, "r|*") as t:
        for m in t:
            rel = m.name.split("/", 1)[1] if "/" in m.name else ""
            if not safe(rel):
                continue
            if m.issym() or m.islnk():
                links[rel] = (m.linkname, m.islnk())
                continue
            if not m.isfile() or not wanted(rel):
                continue
            out = os.path.join(dest, rel)
            os.makedirs(os.path.dirname(out), exist_ok=True)
            with t.extractfile(m) as fin, open(out, "wb") as fout:
                shutil.copyfileobj(fin, fout, 1 << 20)
            files.add(rel)

    def resolve(rel):
        # relative link targets resolve beside the link - xlinka
        parts, done, hops = rel.split("/"), [], 0
        while parts:
            done.append(parts.pop(0))
            cur = "/".join(done)
            if cur in links and hops < 40:
                hops += 1
                target, hard = links[cur]
                if hard:
                    base = target.split("/", 1)[1] if "/" in target else target
                else:
                    base = os.path.normpath(os.path.join(os.path.dirname(cur), target)).replace("\\", "/")
                parts, done = base.split("/") + parts, []
        return "/".join(done)

    # links to files first so a copied folder gets those too
    copied, real_files = 0, set(files)
    todo = [(rel, resolve(rel)) for rel in sorted(links) if wanted(rel) or rel in extra_links]
    for rel, real in todo:
        if real in real_files:
            os.makedirs(os.path.dirname(os.path.join(dest, rel)), exist_ok=True)
            copy_link(os.path.join(dest, real), os.path.join(dest, rel))
            files.add(rel)
            copied += 1
    for rel, real in todo:
        if real not in real_files:
            for f in [f for f in files if f.startswith(real + "/")]:
                out = os.path.join(dest, rel, f[len(real) + 1:])
                os.makedirs(os.path.dirname(out), exist_ok=True)
                copy_link(os.path.join(dest, f), out)
                copied += 1
    print("   %d files, %d copied for links" % (len(real_files), copied), flush=True)


def sdk_wanted(triple):
    # keep libstdc++, libgcc and crt files but use clang's compiler headers - xlinka
    def wanted(rel):
        if rel.startswith(triple + "/sysroot/usr/include/") or rel.startswith(triple + "/include/c++/"):
            return True
        for d in (triple + "/sysroot/usr/lib/", triple + "/lib64/", triple + "/lib/"):
            if rel.startswith(d) and "/" not in rel[len(d):]:
                return not rel.endswith((".la", "-gdb.py"))
        return rel.startswith("lib/gcc/%s/" % triple) and len(rel.split("/")) == 5
    return wanted


def toolchain(work, arches):
    tc = os.path.join(work, "toolchains")
    dl = os.path.join(tc, "downloads")
    llvm = os.path.join(tc, LLVM[0])
    if not os.path.exists(os.path.join(llvm, "done")):
        guard(work, "llvm " + LLVM[0])
        arc = os.path.join(dl, LLVM[0] + ".tar.xz")
        download(LLVM[1] % LLVM[0], arc, LLVM[2])
        unpack(arc, llvm, lambda rel: rel == "LICENSE.TXT" or rel in ["bin/" + t for t in LLVM_TOOLS]
               or re.match(r"lib/clang/\d+/include/", rel) is not None)
        open(os.path.join(llvm, "done"), "w").close()
        os.remove(arc)
    sysroots = {}
    for arch in arches:
        triple, sha = SDKS[arch]
        name = "%s_sdk-buildroot" % triple
        sdk = os.path.join(tc, SDK_TAG, name)
        if not os.path.exists(os.path.join(sdk, "done")):
            guard(work, "sdk " + name)
            arc = os.path.join(dl, name + ".tar.bz2")
            download(SDK_URL % (SDK_TAG, name), arc, sha)
            unpack(arc, sdk, sdk_wanted(triple),
                   [triple + "/sysroot/lib", triple + "/sysroot/lib64", triple + "/sysroot/usr/lib64"])
            open(os.path.join(sdk, "done"), "w").close()
            os.remove(arc)
        sysroots[arch] = os.path.join(sdk, triple, "sysroot")
    # Windows needs a scanner on PATH without sed or shell pipes - xlinka
    bin_dir = os.path.join(tc, "bin")
    os.makedirs(bin_dir, exist_ok=True)
    with open(os.path.join(bin_dir, "wayland-scanner.cmd"), "w", encoding="utf-8", newline="\r\n") as f:
        f.write('@"%s" -I "%s" %%*\n' % (sys.executable, os.path.join(HERE, "wayland_scanner.py")))
    return llvm, bin_dir, sysroots


def linux_env(tag, llvm, bin_dir):
    # hide git from scons so release tarballs keep commit timestamp 0 - xlinka
    env = dict(os.environ)
    keep = [p for p in env.get("PATH", "").split(os.pathsep) if p and not os.path.exists(os.path.join(p, "git.exe"))]
    env["PATH"] = os.pathsep.join([os.path.join(llvm, "bin"), bin_dir] + keep)
    env["GODOT_VERSION_STATUS"] = status_of(tag)
    return env


def version_string(src, tag):
    v = open(os.path.join(src, "version.py"), encoding="utf-8").read()
    get = lambda k: re.search(r'^%s = "?([\w.]+)"?' % k, v, re.M).group(1)
    num = "%s.%s" % (get("major"), get("minor")) + ("" if get("patch") == "0" else "." + get("patch"))
    return "%s.%s.mono" % (num, status_of(tag))


def check_linux(path, arch, want):
    # validate cross-built executables without launching them - xlinka
    with open(path, "rb") as f:
        data = f.read()
    machine = int.from_bytes(data[18:20], "little")
    if data[:4] != b"\x7fELF" or data[4] != 2 or machine != ELF_MACHINE[arch]:
        sys.exit("%s isnt a 64 bit %s elf" % (path, arch))
    w = want.encode()
    if w + b"\0" not in data and w + b"." not in data:
        sys.exit("%s hasnt got %s in it, delete bin/obj and build again" % (path, want))
    print("   built %s %s, %.1f MB" % (os.path.basename(path), want, len(data) / (1 << 20)), flush=True)


def linux(a):
    work = os.path.abspath(a.work)
    os.makedirs(work, exist_ok=True)
    steps = (a.steps or "fetch,toolchain,templates,copy").split(",")
    arches = a.arch.split(",")
    src = os.path.join(work, "godot-%s" % a.tag)
    log = os.path.join(work, "build-%s-linux.log" % a.tag)
    out = os.path.join(work, "out-%s" % a.tag)
    if "fetch" in steps:
        fetch_patched(work, a.tag, log)
    targets = [t for t in ("template_release", "template_debug") if "templates" in steps or t in steps]
    if targets or "toolchain" in steps:
        llvm, bin_dir, sysroots = toolchain(work, arches)
    if targets:
        env = linux_env(a.tag, llvm, bin_dir)
        py = venv(work)
        want = version_string(src, a.tag)
    for arch in arches if targets else []:
        for target in targets:
            guard(work, "linux %s %s" % (target, arch))
            run([py, "-m", "SCons"] + LINUX_COMMON + ["target=" + target, "arch=" + arch,
                                                      "linux_sysroot=" + sysroots[arch], "-j%d" % a.jobs], src, log, env)
            check_linux(os.path.join(src, "bin", "godot.linuxbsd.%s.%s.llvm.mono" % (target, arch)), arch, want)
    if "copy" in steps:
        guard(work, "copy")
        os.makedirs(os.path.join(out, "templates"), exist_ok=True)
        for arch in arches:
            for kind in ("release", "debug"):
                built = os.path.join(src, "bin", "godot.linuxbsd.template_%s.%s.llvm.mono" % (kind, arch))
                if os.path.exists(built):
                    shutil.copy2(built, os.path.join(out, "templates", "linux_%s.%s" % (kind, arch)))
        print("outputs in", out)
    if "clean" in steps:
        clean(src)


def preset(a):
    # Windows Desktop preset only, off puts the empty stock values back
    text = open(PRESETS, encoding="utf-8", newline="").read()
    nl = "\r\n" if "\r\n" in text else "\n"
    lines = text.split(nl)
    start = next(i for i, l in enumerate(lines) if l.strip() == 'name="Windows Desktop"')
    # its [preset.N.options] section too, up to the next preset's header
    end = next((i for i in range(start + 1, len(lines)) if re.fullmatch(r"\[preset\.\d+\]", lines[i].strip())), len(lines))
    for i in range(start, end):
        for kind in ("debug", "release"):
            if lines[i].startswith("custom_template/%s=" % kind):
                path = "" if a.state == "off" else os.path.join(os.path.abspath(a.out), "templates", "windows_%s_x86_64.exe" % kind).replace("\\", "/")
                lines[i] = 'custom_template/%s="%s"' % (kind, path)
    open(PRESETS, "w", encoding="utf-8", newline="").write(nl.join(lines))
    print("Windows Desktop custom templates", a.state)


ANDROID = """android arm64 templates for quest, pico, phone and frame. one time setup:
  "%LOCALAPPDATA%\\Android\\Sdk\\cmdline-tools\\latest\\bin\\sdkmanager.bat" "ndk;29.0.14206865"
  set ANDROID_HOME=%LOCALAPPDATA%\\Android\\Sdk   and JAVA_HOME to the installed JDK 17
then in the patched tree:
  scons platform=android target=template_release arch=arm64 module_mono_enabled=yes tests=no -j8
  scons platform=android target=template_debug   arch=arm64 module_mono_enabled=yes tests=no -j8
  cd platform\\android\\java && gradlew generateGodotMonoTemplates
  outputs: bin/android_source.zip, android_release.apk, android_debug.apk. gradle builds use the template so
  build_frame_android.sh has to read android_source.zip from our output folder not export_templates"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("what", choices=["windows", "preset", "linux", "android"])
    ap.add_argument("state", nargs="?", choices=["on", "off"])
    ap.add_argument("--tag", default="4.8-stable")
    ap.add_argument("--work")
    ap.add_argument("--out")
    ap.add_argument("--jobs", type=int, default=8)
    ap.add_argument("--arch", default="x86_64,arm64")
    ap.add_argument("--steps")
    a = ap.parse_args()
    if a.what in ("windows", "linux"):
        if not a.work:
            sys.exit("--work is needed")
        if a.what == "linux" and any(x not in SDKS for x in a.arch.split(",")):
            sys.exit("--arch takes %s" % ",".join(SDKS))
        windows(a) if a.what == "windows" else linux(a)
    elif a.what == "preset":
        if not a.state or (a.state == "on" and not a.out):
            sys.exit("preset on --out <dir> | preset off")
        preset(a)
    else:
        print(ANDROID)


if __name__ == "__main__":
    main()
