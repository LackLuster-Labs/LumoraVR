// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

internal static class LightmapBinding
{
    private sealed record Binding(Rid Volume, Rect2 Uv, int Slice, int Version);
    private sealed class State { public Binding? Binding; public bool Applied; public Aabb Probe; public Vector3? Point; public ulong Mesh; }
    private static readonly ConditionalWeakTable<MeshInstance3D, State> Bindings = new();
    private static readonly Dictionary<Rid, HashSet<MeshInstance3D>> Users = new();

    public static int UsersOf(Rid volume) => Users.TryGetValue(volume, out var meshes) ? meshes.Count : 0;

    public static bool Waiting(LightmapReceiver? receiver)
        => receiver is { IsDestroyed: false } && receiver.Lighting.Target?.Hook is BakedLightingHook { Waiting: true };

    public static void Apply(MeshInstance3D? mesh, LightmapReceiver? receiver, bool held = false)
    {
        if (mesh == null || !GodotObject.IsInstanceValid(mesh)) return;
        var state = Bindings.GetOrCreateValue(mesh);
        var hook = receiver is { IsDestroyed: false } && receiver.Lighting.Target is { } lighting && lighting.Enabled.Value
            ? lighting.Hook as BakedLightingHook : null;
        Binding? binding = null;
        ulong drawn = mesh.Mesh?.GetInstanceId() ?? 0;
        // an old mesh, or rects for a bake not in yet, keep the light they were drawn with, but only on the mesh it was made for - xlinka
        if (held || hook is { Holding: true })
        {
            if (state.Binding is { } kept && hook != null && hook.Holds(kept.Volume) && state.Mesh == drawn) binding = kept;
        }
        else if (hook is { Ready: true } && receiver!.Enabled.Value)
        {
            var uv = receiver.UVScaleOffset.Value;
            int slice = receiver.AtlasSlice.Value;
            if (slice >= 0 && slice < hook.AtlasCount && float.IsFinite(uv.x + uv.y + uv.z + uv.w))
                binding = new(hook.Volume, new Rect2(uv.z, uv.w, uv.x, uv.y), slice, hook.DataVersion);
        }
        ProbeBox(mesh, binding == null ? receiver : null, state);
        // a disabled gi mode leaves the environment's light alone, which is what probes off asks for - xlinka
        var mode = binding != null ? GeometryInstance3D.GIModeEnum.Static
            : receiver is { IsDestroyed: false, IgnoreProbes.Value: true } ? GeometryInstance3D.GIModeEnum.Disabled : GeometryInstance3D.GIModeEnum.Dynamic;
        if (mesh.GIMode != mode) mesh.GIMode = mode;
        state.Mesh = drawn;
        if (state.Applied && state.Binding == binding) return;
        Count(mesh, state.Binding, false);
        Count(mesh, binding, true);
        if (binding != null || state.Binding != null) Set(mesh.GetInstance(), binding);
        state.Binding = binding;
        state.Applied = true;
    }

    private static readonly StringName ProbePointCall = "instance_geometry_set_lightmap_probe_point";
    private static int _engineProbePoint = -1;

    // builds with the engine's own probe point take it straight, the grown box is only for builds without it - xlinka
    private static bool EngineProbePoint
    {
        get
        {
            if (_engineProbePoint < 0) _engineProbePoint = RenderingServer.Singleton.HasMethod(ProbePointCall) ? 1 : 0;
            return _engineProbePoint == 1;
        }
    }

    // stock engines sample probes at the box centre, so there the box gets centred on the probe point and grown to hold the mesh - xlinka
    private static void ProbeBox(MeshInstance3D mesh, LightmapReceiver? receiver, State state)
    {
        bool engine = EngineProbePoint;
        Vector3? point = null;
        var own = default(Aabb);
        if ((engine || BakedLightingHook.AnyLive) && receiver?.ProbePoint.Target is { IsDestroyed: false } anchor
            && receiver.TargetRenderer?.Slot is { IsDestroyed: false } slot && mesh.Mesh is { } shape)
        {
            var at = slot.GlobalPointToLocal(anchor.GlobalPosition);
            if (float.IsFinite(at.x + at.y + at.z)) point = new Vector3(at.x, at.y, at.z);
            own = mesh.CustomAabb.Size != Vector3.Zero && mesh.CustomAabb != state.Probe ? mesh.CustomAabb : shape.GetAabb();
        }
        if (engine)
        {
            if (point != state.Point)
            {
                RenderingServer.Singleton.Call(ProbePointCall, mesh.GetInstance(), point != null, point ?? Vector3.Zero);
                state.Point = point;
            }
            point = null;
        }
        var box = default(Aabb);
        if (point is { } centre && own.Size != Vector3.Zero)
        {
            var half = (own.Position - centre).Abs().Max((own.End - centre).Abs());
            box = new Aabb(centre - half, half * 2f);
        }
        if (box.Size != Vector3.Zero)
        {
            if (mesh.CustomAabb != box) mesh.CustomAabb = box;
        }
        else if (state.Probe.Size != Vector3.Zero && mesh.CustomAabb == state.Probe)
        {
            mesh.CustomAabb = default;
        }
        state.Probe = box;
    }

    private static void Count(MeshInstance3D mesh, Binding? binding, bool add)
    {
        if (binding == null) return;
        if (add)
        {
            if (!Users.TryGetValue(binding.Volume, out var meshes)) Users[binding.Volume] = meshes = new HashSet<MeshInstance3D>();
            meshes.Add(mesh);
        }
        else if (Users.TryGetValue(binding.Volume, out var meshes) && meshes.Remove(mesh) && meshes.Count == 0)
        {
            Users.Remove(binding.Volume);
        }
    }

    // a node about to lose or swap its light lets go of every mesh still drawn with it, no mesh keeps old rects on new
    // light or points at none. they draw real-time till the next publish binds them - xlinka
    public static void Release(Rid volume)
    {
        if (!Users.Remove(volume, out var meshes)) return;
        foreach (var mesh in meshes)
        {
            if (!GodotObject.IsInstanceValid(mesh) || !Bindings.TryGetValue(mesh, out var state) || state.Binding?.Volume != volume) continue;
            Set(mesh.GetInstance(), null);
            state.Binding = null;
            state.Applied = false;
            if (mesh.GIMode == GeometryInstance3D.GIModeEnum.Static) mesh.GIMode = GeometryInstance3D.GIModeEnum.Dynamic;
        }
    }

    public static void Copy(GeometryInstance3D source, Rid destination)
    {
        State? state = source is MeshInstance3D mesh && Bindings.TryGetValue(mesh, out var value) ? value : null;
        Set(destination, state?.Binding);
        if (EngineProbePoint && state?.Point is { } point) RenderingServer.Singleton.Call(ProbePointCall, destination, true, point);
    }

    private static void Set(Rid destination, Binding? binding)
    {
        RenderingServer.InstanceGeometrySetLightmap(destination, binding?.Volume ?? default, binding?.Uv ?? default, binding?.Slice ?? 0);
    }
}
