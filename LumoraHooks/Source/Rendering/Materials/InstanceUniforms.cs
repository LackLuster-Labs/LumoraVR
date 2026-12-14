// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Helpers;

// mirror copies use cached values because main-thread renderer getters wait for the current draw - xlinka
// unwritten values use the material default, main thread only - xlinka
internal static class InstanceUniforms
{
    private sealed class Entry
    {
        public readonly Dictionary<StringName, Variant> Values = new();
        public int Version;
    }

    private const int SweepEvery = 512;
    private static readonly Dictionary<ulong, Entry> s_entries = new();
    private static readonly List<ulong> s_gone = new();
    private static int s_sinceSweep;

    // through the node, which also keeps its own copy
    public static void Set(GeometryInstance3D node, StringName name, Variant value)
    {
        node.SetInstanceShaderParameter(name, value);
        Remember(node, name, value);
    }

    // straight on the node's instance
    public static void SetOnInstance(GeometryInstance3D node, StringName name, Variant value)
    {
        RenderingServer.InstanceGeometrySetShaderParameter(node.GetInstance(), name, value);
        Remember(node, name, value);
    }

    // 0 for a node with nothing written, changes on every write
    public static int VersionOf(GodotObject node)
        => s_entries.TryGetValue(node.GetInstanceId(), out var entry) ? entry.Version : 0;

    public static void CopyTo(GodotObject node, Rid instance)
    {
        if (!s_entries.TryGetValue(node.GetInstanceId(), out var entry))
            return;
        foreach (var (name, value) in entry.Values)
            RenderingServer.InstanceGeometrySetShaderParameter(instance, name, value);
    }

    private static void Remember(GodotObject node, StringName name, Variant value)
    {
        ulong id = node.GetInstanceId();
        if (!s_entries.TryGetValue(id, out var entry))
        {
            entry = new Entry();
            s_entries[id] = entry;
        }
        entry.Values[name] = value;
        entry.Version++;
        if (++s_sinceSweep >= SweepEvery)
            Sweep();
    }

    private static void Sweep()
    {
        s_sinceSweep = 0;
        s_gone.Clear();
        foreach (var id in s_entries.Keys)
            if (!GodotObject.IsInstanceIdValid(id))
                s_gone.Add(id);
        foreach (var id in s_gone)
            s_entries.Remove(id);
    }
}
