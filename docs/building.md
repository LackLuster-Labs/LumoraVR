# Building and contributing to LumoraVR

Open [LumoraGodot/Lumora.sln](../LumoraGodot/Lumora.sln) in your C# editor. Open
[LumoraGodot/project.godot](../LumoraGodot/project.godot) in the Godot .NET editor.
Run the commands below from the repository root.

## Pick a project

| If you're changing… | Start here |
| --- | --- |
| A calculation, Loom ports or the compiler | [LumoraScript](../LumoraScript/Source/) and [Writing a Loom node](writing-nodes.md) |
| WebAssembly validation, the interpreter or the JIT | [LumoraWasm](../LumoraWasm/Source/) and [How Loom runs on WebAssembly](wasm.md) |
| A node that reads a slot, user or input device | [LumoraCore/Source/Scripting/Nodes](../LumoraCore/Source/Scripting/Nodes/) |
| Something a builder attaches to a slot | [LumoraCore/Source/Components](../LumoraCore/Source/Components/) and [Writing a component](writing-components.md) |
| How that component looks or sounds in Godot | [LumoraHooks](../LumoraHooks/Source/) |
| Client startup, XR or platform input | [LumoraGodot/Source/Godot](../LumoraGodot/Source/Godot/) |
| A label, hint or translation | [Locale](../Locale/) and [Translations](translations.md) |

`LumoraCore` references `LumoraScript`. A calculation that needs `Slot` or `World` belongs
on the Core side of that boundary. Keep Godot types out of both projects.

## Build and run

The desktop [client project](../LumoraGodot/Lumora.csproj) targets `net11.0` and uses
`Godot.NET.Sdk/4.8.0`. Use the .NET 11 SDK and a matching Godot 4.8 .NET editor.
The Android target uses `net10.0`. Core and Loom target `net9.0`.

```sh
dotnet restore LumoraGodot/Lumora.sln
dotnet build LumoraGodot/Lumora.sln
```

Run the main scene with **F5**. Use `--desktop` or `--vr` in the project's run arguments
to pick a mode. If you're working on an engine patch, use the [patched editor and matching
export templates](godot-patches.md). A C# rebuild won't pick up a change to a `.gdpatch` file.

For a quicker compile while editing a node or component, build just the project you changed.

```sh
dotnet build LumoraScript/LumoraScript.csproj
dotnet build LumoraCore/LumoraCore.csproj
```

Build the client again before trying it in game. Restart after adding a type.
Both the Loom registry and the component picker cache what they find.

**Breakpoints skipping lines?** Debug builds are optimised in this repo. For stepping
through Core or the client, use `dotnet build LumoraGodot/Lumora.sln -p:LumoraDebugCode=true`.
[Directory.Build.props](../Directory.Build.props) keeps several projects optimised,
including `LumoraScript` and `LumoraMath`.

### Platform exports

[The export presets](../LumoraGodot/export_presets.cfg) separate Android phones, Quest
and Pico. macOS has separate Apple Silicon and Intel presets. Mention the preset you used
when reporting a platform bug.

If an export stops at `Missing native dependency`, check the exact file and runtime
identifier in the error. The client looks for desktop media bundles under
`LumoraBuildCache/native` beside the checkout. Set `LUMORA_NATIVE_ROOT` to the bundle
root if you keep it elsewhere. The file list is in `ValidateNativeDependencies` in
[Lumora.csproj](../LumoraGodot/Lumora.csproj).

## When a change needs Godot

Follow a light from the Inspector to the scene tree.

1. [Light](../LumoraCore/Source/Components/Rendering/Lighting/Light.cs) owns the saved fields.
   It derives from `ImplementableComponent` and can exist without a renderer.
2. [LightHook](../LumoraHooks/Source/Rendering/Lighting/LightHook.cs) declares
   `[ImplementableHook(typeof(Light))]`. [GodotHookRegistry](../LumoraGodot/Source/Godot/Bootstrap/GodotHookRegistry.cs)
   scans the hooks assembly at startup.
3. [NodeBackedComponentHook](../LumoraHooks/Source/Runtime/NodeBackedComponentHook.cs)
   attaches the node returned by `CreatePlatformNode()`. `SyncProperties()` copies state
   from `Owner` to `PlatformNode` when changes reach the hook.
4. Switching a point light to a spot light needs a different Godot node. Changing its colour
   only needs a property write. See `LightHook.SyncProperties()` for both cases.

If the Inspector changes but the scene doesn't, check the base calls first.
[ImplementableComponent](../LumoraCore/Source/Core/Hooks/ImplementableComponent.cs)
creates the hook in `OnAwake`, initialises it in `OnStart`, queues updates in `OnChanges`
and disposes it in `OnDestroy`. Skipping `base.OnChanges()` can leave a perfectly good
hook showing the initial value forever.

## Logs

The startup log prints `Data folder`. Open the `logs` directory inside it.
On a default Windows install that's `%APPDATA%\LumoraVR\logs`. Match the timestamped
`lumora_*.log` with `godot.log` from the same launch. If you've restarted, look for
the rotated `godot*.log` closest to the failure. Include the time and the action that
triggered it. Remove credentials and private data before attaching logs.

## Before opening a pull request

- Run `dotnet format LumoraGodot/Lumora.sln` and review the diff for unrelated edits.
- Run `dotnet build LumoraGodot/Lumora.sln`. To reproduce the [PR build](../.github/workflows/Build-Validation.yml)
  after restoring, use `dotnet build LumoraGodot/Lumora.sln --no-restore --configuration ExportRelease`.
- Give the reviewer a short way to reproduce the problem and the result you saw. For
  multiplayer changes, say what the host saw and what a joining client saw. For saved
  content, try an object saved before your change.
- Use the [PR template](pull_request_template.md), read the [CLA](../.github/CLA.md)
  and follow the signing prompt on the PR. The repo's [contribution policy](../AI.md)
  covers assisted work and review.
