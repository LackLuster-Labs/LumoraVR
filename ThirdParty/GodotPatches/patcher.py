# anchors must match once and every hunk must validate before any file is written - xlinka
import argparse, difflib, hashlib, os, re, sys, tarfile, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
RELEASES = "https://github.com/godotengine/godot-builds/releases/download/%s/%s"

PATCH_ORDER = (
    "shader-memory.gdpatch",
    "large-shaders.gdpatch",
    "vr-shaders.gdpatch",
    "upload-buffers.gdpatch",
    "sparse-blend-shapes.gdpatch",
    "reflection-atlas.gdpatch",
    "linux-cross-build.gdpatch",
    "macos-cross-build.gdpatch",
    "main-thread-lending.gdpatch",
    "shape-prebuild.gdpatch",
    "cascade-blend.gdpatch",
    "light-capacity.gdpatch",
    "light-cluster.gdpatch",
    "light-pairing.gdpatch",
    "light-upload-cpu.gdpatch",
    "ssao-far-skip.gdpatch",
    "xr-mirror.gdpatch",
    "gpu-profile.gdpatch",
    "xr-foveation.gdpatch",
    "peripheral-input.gdpatch",
    "runtime-lightmaps.gdpatch",
    "lightmap-bake-pacing.gdpatch",
    "lightmap-probe-point.gdpatch",
    "lightmap-layer-cap.gdpatch",
    "lightmap-thin-triangles.gdpatch",
    "shader-warm-frames.gdpatch",
    "transfer-worker-layers.gdpatch",
    "lightmap-bake-memory.gdpatch",
    "lightmap-pipeline-warm.gdpatch",
    "bptc-templates.gdpatch",
    "reflection-atlas-slots.gdpatch",
    "render-compile-lanes.gdpatch",
    "probe-capture-settle.gdpatch",
    "shadowmask-probes.gdpatch",
    "csharp-binding-race.gdpatch",
    "ui-transparency-sort.gdpatch",
    "mobile-screen-mips.gdpatch",
    "wasapi-input-switch.gdpatch",
    "pico-body-tracking.gdpatch",
    "mobile-depth-prepass.gdpatch",
    "skeleton-bulk-upload.gdpatch",
    "cascade-cull-band.gdpatch",
    "shadow-batch-key.gdpatch",
    "sun-cull-precision.gdpatch",
    "shadow-slot-version.gdpatch",
    "shadow-lod-scale.gdpatch",
    "multimesh-instance-index.gdpatch",
    # these seven went in by name after the list, same order as before
    "render-thread-finish.gdpatch",
    "xr-api-version.gdpatch",
    "xr-htc-facial.gdpatch",
    "xr-layer-blocklist.gdpatch",
    "xr-repeat-failures.gdpatch",
    "xr-screen-effects.gdpatch",
    "xr-xdev-trackers.gdpatch",
    "ssil-history.gdpatch",
    "xr-hand-interaction-layer.gdpatch",
    "sun-static-casters.gdpatch",
    "x11-grab-focus.gdpatch",
    "window-resize.gdpatch",
    "render-target-clear.gdpatch",
    "render-waits.gdpatch",
    "x11-waits.gdpatch",
    "light-projector-frame.gdpatch",
    "transparency-shells.gdpatch",
    "compile-ceiling.gdpatch",
    "xr-battery-state.gdpatch",
    "xr-desktop-idle.gdpatch",
    "minimised-window-draw.gdpatch",
    "xr-foveation-layers.gdpatch",
    "vrs-depth-prepass.gdpatch",
    "window-cascades.gdpatch",
)


class Hunk:
    def __init__(self, files, name):
        self.files, self.name = files, name
        self.anchor, self.block, self.find, self.replace, self.subst = None, True, None, None, []


class NewFile:
    def __init__(self, path):
        self.files, self.name, self.content = [path], "create file", None


def read_patch(path):
    hunks, about, cur, mode, buf, files = [], "", None, None, [], None
    for raw in open(path, encoding="utf-8").read().split("\n"):
        if mode in ("find", "replace", "content") and not raw.startswith("@@ "):
            buf.append(raw)
            continue
        if raw.startswith("@@ "):
            key, _, val = raw[3:].partition(":")
            key, val = key.strip(), val.strip()
            if mode in ("find", "replace", "content"):
                setattr(cur, mode, "\n".join(buf))
                mode, buf = None, []
            if key == "file":
                files = [f.strip() for f in val.split("|")]
            elif key == "create":
                cur = NewFile(val)
                hunks.append(cur)
                mode, buf = "content", []
            elif key == "hunk":
                cur = Hunk(files, val)
                hunks.append(cur)
            elif key in ("in", "near"):
                cur.anchor, cur.block = val, key == "in"
            elif key in ("find", "replace"):
                mode, buf = key, []
            elif key == "subst":
                name, _, alts = val.partition("=")
                cur.subst.append((name.strip(), [x.strip() for x in alts.split("|")]))
            elif key == "end":
                pass
            else:
                raise ValueError("%s: unknown key %r" % (path, key))
        elif raw.startswith("about:"):
            about = raw[6:].strip()
    for h in hunks:
        if isinstance(h, NewFile):
            assert h.files[0] and h.content, "%s: new file incomplete" % path
        else:
            assert h.files and h.anchor and h.find is not None and h.replace is not None, "%s: hunk %s incomplete" % (path, h.name)
    return about, hunks


def region(lines, start, block):
    # "in" = the block the anchor opens down to its closing brace, the brace has to turn up within 30 lines
    # "near" = the anchor and the 80 lines after it
    if block:
        depth, opened = 0, False
        for j in range(start, len(lines)):
            for ch in re.sub(r"//.*", "", lines[j]):
                if ch == "{":
                    depth, opened = depth + 1, True
                elif ch == "}":
                    depth -= 1
            if opened and depth <= 0:
                return start, j + 1
            if not opened and j > start + 30:
                break
    return start, min(start + 80, len(lines))


def nearest(lines, text, first=0):
    want = text.split("\n")
    n = max(1, len(want))
    best, best_at = 0.0, 0
    joined = "\n".join(want)
    for i in range(0, max(1, len(lines) - n + 1)):
        r = difflib.SequenceMatcher(None, "\n".join(lines[i:i + n]), joined).quick_ratio()
        if r > best:
            best, best_at = r, i
    if best > 0.5:
        r = difflib.SequenceMatcher(None, "\n".join(lines[best_at:best_at + n]), joined).ratio()
        return "line %d (%.0f%% alike): %s" % (first + best_at + 1, r * 100, lines[best_at].strip()[:100])
    return "nothing close"


def spans(text, part, lo=0, hi=None):
    hi = len(text) if hi is None else hi
    out, i = [], text.find(part, lo, hi) if part else -1
    while i != -1:
        out.append(i)
        i = text.find(part, i + 1, hi)
    return out


def applied_elsewhere(text, lines, a, b, find, replace):
    # a hunk that put its text above the anchor starts before the region, so the region alone never shows it.
    # already there = the whole replace text is in the file and every find under the anchor sits inside a copy
    # of it, nothing left for the hunk to change - xlinka
    copies = spans(text, replace)
    if not copies:
        return False
    start = sum(len(l) + 1 for l in lines[:a])
    end = start + len("\n".join(lines[a:b]))
    return all(any(c <= p and p + len(find) <= c + len(replace) for c in copies) for p in spans(text, find, start, end))


def apply_hunk(text, h):
    anchor, find, replace = h.anchor, h.find, h.replace
    for name, alts in h.subst:
        use = next((x for x in alts if x in text), None)
        if use is None:
            return None, "FAILED", "none of %s in the file" % " | ".join(alts)
        key = "{{%s}}" % name
        anchor, find, replace = anchor.replace(key, use), find.replace(key, use), replace.replace(key, use)
    lines = text.split("\n")
    at = [i for i, l in enumerate(lines) if l.strip() == anchor.strip()]
    if len(at) != 1:
        near = difflib.get_close_matches(anchor.strip(), [l.strip() for l in lines], n=1, cutoff=0.6)
        return None, "FAILED", "anchor %r found %d times; nearest: %s" % (anchor, len(at), near[0] if near else "none")
    a, b = region(lines, at[0], h.block)
    grow = replace.count("\n") - find.count("\n")
    # applied hunks can extend past the original anchor region - xlinka
    seen = "\n".join(lines[a:b + max(0, grow) + 1])
    if replace in seen and (find not in replace or seen.count(find) == seen.count(replace)):
        return text, "ALREADY", ""
    if applied_elsewhere(text, lines, a, b, find, replace):
        return text, "ALREADY", ""
    body = "\n".join(lines[a:b])
    n = body.count(find)
    if n != 1:
        return None, "FAILED", "under %r the find text is there %d times; nearest: %s" % (anchor, n, nearest(lines[a:b], find, a))
    out = "\n".join(lines[:a] + body.replace(find, replace).split("\n") + lines[b:])
    lines2 = out.split("\n")
    if "\n".join(lines2[a:b + grow + 1]).count(replace) != 1 or sum(1 for l in lines2 if l.strip() == anchor.strip()) != 1:
        return None, "FAILED", "applied but the result isnt there exactly once under %r" % anchor
    return out, "APPLIED", ""


def pick(root, files):
    for f in files:
        if os.path.exists(os.path.join(root, f)):
            return f
    return None


def new_file_path(root, rel):
    # existing parent junctions count too; a patch cannot create files outside its source tree - xlinka
    parts = rel.replace("\\", "/").split("/")
    if not rel or os.path.isabs(rel) or any(p in ("", ".", "..") or ":" in p for p in parts):
        raise ValueError("unsafe new file path: %r" % rel)
    base = os.path.realpath(root)
    candidate = os.path.join(base, *parts)
    if os.path.islink(candidate):
        raise ValueError("new file path is a symlink: %r" % rel)
    dest = os.path.realpath(candidate)
    if os.path.commonpath((base, dest)) != base or dest == base:
        raise ValueError("new file escapes source tree: %r" % rel)
    parent = os.path.dirname(dest)
    while parent != base:
        if os.path.lexists(parent) and not os.path.isdir(parent):
            raise ValueError("new file parent is not a directory: %r" % rel)
        parent = os.path.dirname(parent)
    return dest


def run_patch(root, path, write):
    about, hunks = read_patch(path)
    name = os.path.splitext(os.path.basename(path))[0]
    texts, results, ok = {}, [], True
    created = {}
    for h in hunks:
        if isinstance(h, NewFile):
            rel = h.files[0]
            try:
                dest = new_file_path(root, rel)
                expected = h.content + "\n"
                if rel in created:
                    raise ValueError("duplicate new file: " + rel)
                if os.path.lexists(dest):
                    if not os.path.isfile(dest) or open(dest, encoding="utf-8").read() != expected:
                        raise ValueError("existing file differs: " + rel)
                    state = "ALREADY"
                else:
                    state = "APPLIED"
                created[rel] = (expected, state == "APPLIED")
                results.append((h, rel, state, ""))
            except (OSError, UnicodeError, ValueError) as e:
                results.append((h, rel, "FAILED", str(e)))
                ok = False
            continue
        rel = pick(root, h.files)
        if rel is None:
            results.append((h, None, "FAILED", "no file %s" % " | ".join(h.files)))
            ok = False
            continue
        if rel not in texts:
            raw = open(os.path.join(root, rel), "rb").read().decode("utf-8")
            texts[rel] = [raw.replace("\r\n", "\n"), "\r\n" in raw, False]
        out, state, why = apply_hunk(texts[rel][0], h)
        results.append((h, rel, state, why))
        if state == "FAILED":
            ok = False
        elif state == "APPLIED":
            texts[rel][0], texts[rel][2] = out, True
    print("%s %s: %s" % ("OK    " if ok else "FAILED", name, about))
    for h, rel, state, why in results:
        print("   %-8s %-34s %s%s" % (state, h.name, rel or h.files[0], ("  " + why) if why else ""))
    if ok and write:
        for rel, (content, changed) in created.items():
            if changed:
                dest = new_file_path(root, rel)
                os.makedirs(os.path.dirname(dest), exist_ok=True)
                dest = new_file_path(root, rel)
                # exclusive creation also refuses a file that appeared after validation - xlinka
                with open(dest, "x", encoding="utf-8", newline="\n") as f:
                    f.write(content)
        for rel, (text, crlf, changed) in texts.items():
            if changed:
                data = text.replace("\n", "\r\n") if crlf else text
                open(os.path.join(root, rel), "wb").write(data.encode("utf-8"))
    return ok


def fetch(tag, work, members=None):
    os.makedirs(work, exist_ok=True)
    name = "godot-%s.tar.xz" % tag
    arc = os.path.join(work, name)
    sums = urllib.request.urlopen(urllib.request.Request(RELEASES % (tag, "SHA512-SUMS.txt"), headers={"User-Agent": "patcher"})).read().decode()
    want = next((l.split()[0] for l in sums.split("\n") if l.strip().endswith(" " + name)), None)
    if not want:
        sys.exit("no checksum for %s in the release" % name)
    if not os.path.exists(arc) or hashlib.sha512(open(arc, "rb").read()).hexdigest() != want:
        print("downloading", RELEASES % (tag, name))
        with urllib.request.urlopen(urllib.request.Request(RELEASES % (tag, name), headers={"User-Agent": "patcher"})) as r, open(arc, "wb") as f:
            while True:
                chunk = r.read(1 << 20)
                if not chunk:
                    break
                f.write(chunk)
    got = hashlib.sha512(open(arc, "rb").read()).hexdigest()
    if got != want:
        sys.exit("checksum doesnt match for %s, dodgy download, run it again" % name)
    print("checksum ok", name)
    root = os.path.join(work, "godot-%s" % tag)
    with tarfile.open(arc, "r:xz") as t:
        top = t.getmembers()[0].name.split("/")[0]
        picked = [m for m in t.getmembers() if members is None or m.name.split("/", 1)[-1] in members]
        for m in picked:
            if m.issym() or m.islnk() or ".." in m.name.split("/") or m.name.startswith("/"):
                continue
            t.extract(m, work, filter="data") if sys.version_info >= (3, 12) else t.extract(m, work)
    if top != os.path.basename(root):
        root = os.path.join(work, top)
    return root


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--source")
    ap.add_argument("--tag")
    ap.add_argument("--work")
    ap.add_argument("--patches", default=os.path.join(HERE, "patches"))
    ap.add_argument("--only")
    ap.add_argument("--skip")
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--files-only", action="store_true")
    a = ap.parse_args()
    priority = {name: i for i, name in enumerate(PATCH_ORDER)}
    files = sorted((f for f in os.listdir(a.patches) if f.endswith(".gdpatch")),
                   key=lambda f: (priority.get(f, len(priority)), f))
    paths = [os.path.join(a.patches, f) for f in files]
    only = set(a.only.split(",")) if a.only else None
    skip = set(a.skip.split(",")) if a.skip else set()
    paths = [p for p in paths if (only is None or os.path.splitext(os.path.basename(p))[0] in only)
             and os.path.splitext(os.path.basename(p))[0] not in skip]
    if a.tag:
        if not a.work:
            sys.exit("--tag needs --work")
        members = None
        if a.files_only:
            members = set()
            for p in paths:
                for h in read_patch(p)[1]:
                    members.update(h.files)
            members.add("version.py")
        root = fetch(a.tag, a.work, members)
    elif a.source:
        root = a.source
    else:
        sys.exit("give --source or --tag")
    if not os.path.exists(os.path.join(root, "version.py")) and not a.files_only:
        sys.exit("%s isnt a godot source tree" % root)
    if os.path.exists(os.path.join(root, "version.py")):
        v = open(os.path.join(root, "version.py"), encoding="utf-8").read()
        print("Godot %s" % ".".join(re.search(r'%s = "?([\w.]+)"?' % k, v).group(1) for k in ("major", "minor", "patch", "status")))
    bad = [p for p in paths if not run_patch(root, p, not a.check)]
    print("%d patches, %d failed%s" % (len(paths), len(bad), ", dry run so nothing written" if a.check else ""))
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
