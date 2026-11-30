// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Godot;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

internal static class LightmapBinding
{
    private sealed record Binding(Rid Volume, Rect2 Uv, int Slice, int Version);
    private sealed class State { public Binding? Binding; public bool Applied; }
    private static readonly ConditionalWeakTable<MeshInstance3D, State> Bindings = new();

    public static void Apply(MeshInstance3D? mesh, LightmapReceiver? receiver)
    {
        if (mesh == null || !GodotObject.IsInstanceValid(mesh)) return;
        Binding? binding = null;
        if (receiver is { IsDestroyed: false } && receiver.Enabled.Value && receiver.Lighting.Target is { } lighting
            && lighting.Enabled.Value && lighting.Hook is BakedLightingHook hook && hook.Ready)
        {
            var uv = receiver.UVScaleOffset.Value;
            int slice = receiver.AtlasSlice.Value;
            if (slice >= 0 && slice < hook.AtlasCount && float.IsFinite(uv.x + uv.y + uv.z + uv.w))
                binding = new(hook.PlatformNode.GetInstance(), new Rect2(uv.z, uv.w, uv.x, uv.y), slice, hook.DataVersion);
        }
        var state = Bindings.GetOrCreateValue(mesh);
        if (state.Applied && state.Binding == binding) return;
        mesh.GIMode = binding != null ? GeometryInstance3D.GIModeEnum.Static : GeometryInstance3D.GIModeEnum.Dynamic;
        if (binding != null || state.Binding != null) Set(mesh.GetInstance(), binding);
        state.Binding = binding;
        state.Applied = true;
    }

    public static void Copy(GeometryInstance3D source, Rid destination)
    {
        Binding? binding = source is MeshInstance3D mesh && Bindings.TryGetValue(mesh, out var value) ? value.Binding : null;
        Set(destination, binding);
    }

    private static void Set(Rid destination, Binding? binding)
    {
        RenderingServer.InstanceGeometrySetLightmap(destination, binding?.Volume ?? default, binding?.Uv ?? default, binding?.Slice ?? 0);
    }
}
