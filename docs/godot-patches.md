# Godot patches

[Patch headers](../ThirdParty/GodotPatches/patches/) list settings and native calls. Renderer settings live in [project.godot](../LumoraGodot/project.godot).

## Building

Run from `ThirdParty/GodotPatches` with a work directory outside the checkout:

```powershell
python -I build.py windows --tag 4.8-stable --work F:\GodotCustom
python -I build.py linux --tag 4.8-stable --work F:\GodotCustom
python -I build.py preset on --out F:\GodotCustom\out-4.8-stable
```

Outputs go into `out-<tag>/editor` and `out-<tag>/templates`. Linux cross-builds x86_64 and arm64 using LLVM and Godot SDKs.

`preset off` restores stock template paths. Use `--help` for build options or `android` for Android setup. Builds require 10 GB free.

Keep the official version string and rebuild the editor and templates together so the .NET packages match.

## Apply or check patches

Check a release without downloading the full source tree:

```powershell
python -I patcher.py --tag 4.8-stable --work F:\GodotCustom --files-only --check
```

Apply to an existing source tree:

```powershell
python -I patcher.py --source F:\GodotSource
```

Omit `--files-only --check` to download and patch a full release. Files are written only when every hunk in that patch matches.

## Updating patches

Patch order is listed in [patcher.py](../ThirdParty/GodotPatches/patcher.py). Patch files use named anchors instead of line numbers:

```text
@@ file: path/in/godot
@@ hunk: name
@@ in: function signature
@@ find
original text
@@ replace
replacement text
@@ end
```

`@@ near:` searches an 80-line region instead of a function. Alternate file paths use `|`; `@@ subst: NAME = old | new` handles renamed symbols through `{{NAME}}`.
