// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using System.Threading;
using Godot;
using Lumora.Core;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

internal static class TransparencySortGroups
{
    internal readonly record struct State(long Group, Vector3 Origin, long Order);

    private sealed class Group { public readonly long Id = Interlocked.Increment(ref _nextGroup); }
    private sealed class Binding { public State State; }
    private static readonly ConditionalWeakTable<Slot, Group> Groups = new();
    private static readonly ConditionalWeakTable<MeshInstance3D, Binding> Bindings = new();
    private static readonly StringName SetGroup = "instance_set_transparency_sort_group";
    private static long _nextGroup;
    private static int _available = -1;
    private static int _warned;

    internal static bool Available
    {
        get
        {
            if (_available < 0)
                _available = RenderingServer.Singleton.HasMethod(SetGroup) ? 1 : 0;
            return _available == 1;
        }
    }

    internal static float SortingOffset(int renderQueue, int sortingOrder, bool available)
        => (float)(!available ? System.Math.Max(renderQueue, 0) : renderQueue >= 4000 ? renderQueue : 0) + sortingOrder;

    // a group the canvas wants drawn first sorts from this far behind its face. the group depth is a plain distance to
    // that point so it beats anything see-through in front of the canvas, whose middle can only be that much farther
    // than the canvas plane if its a kilometre wide. a camera in front of the face still gets the plane distance on top
    // so backed canvases keep nearest last among themselves. dont push this up, a float up here steps 0.12 mm and at
    // 65536 it steps 8 mm, a card a few mm in front of a panel can then sort behind it
    // LUMORA_UI_SORT=centre puts them back on their middle - xlinka
    private const float FirstDistance = 1024f;
    private static readonly bool FirstOff = string.Equals(
        System.Environment.GetEnvironmentVariable("LUMORA_UI_SORT"), "centre", System.StringComparison.OrdinalIgnoreCase);

    private static Vector3 OriginOf(in Transform3D transform, bool first)
    {
        if (!first || FirstOff)
            return transform.Origin;
        var face = transform.Basis.Z;
        float length = face.Length();
        if (!(length > 1e-12f) || !float.IsFinite(length))
            return transform.Origin;
        return transform.Origin - face * (FirstDistance / length);
    }

    internal static bool Apply(MeshInstance3D? mesh, Slot? root, long localOrder, bool first = false)
    {
        if (mesh == null || !GodotObject.IsInstanceValid(mesh))
            return false;
        if (root is { IsDestroyed: true } or { IsRemoved: true })
            root = null;
        if (!Available)
        {
            if (root != null && Interlocked.Exchange(ref _warned, 1) == 0)
                LumoraLogger.Warn("World UI uses legacy transparency ordering; this template lacks sorting groups.");
            return false;
        }

        State wanted = default;
        if (root != null && SlotHook.TryGetDrawnTransform(root, out var transform)
            && float.IsFinite(transform.Origin.X) && float.IsFinite(transform.Origin.Y) && float.IsFinite(transform.Origin.Z))
            wanted = new State(Groups.GetOrCreateValue(root).Id, OriginOf(transform, first), localOrder);

        if (!Bindings.TryGetValue(mesh, out var binding))
        {
            if (wanted.Group == 0)
                return false;
            binding = Bindings.GetOrCreateValue(mesh);
        }
        if (binding.State != wanted)
        {
            Write(mesh.GetInstance(), wanted);
            binding.State = wanted;
        }
        return wanted.Group != 0;
    }

    internal static void Copy(GeometryInstance3D source, Rid destination, ref State applied)
    {
        var wanted = source is MeshInstance3D mesh && Bindings.TryGetValue(mesh, out var binding)
            ? binding.State : default;
        if (wanted == applied || !Available)
            return;
        Write(destination, wanted);
        applied = wanted;
    }

    internal static void Forget(MeshInstance3D? mesh)
    {
        if (mesh != null)
            Bindings.Remove(mesh);
    }

    private static void Write(Rid instance, State state)
    {
        using var result = RenderingServer.Singleton.Call(SetGroup, instance, state.Group, state.Origin, state.Order);
    }
}
