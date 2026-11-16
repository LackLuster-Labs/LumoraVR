// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Scripting;

namespace Lumora.Core.Scripting;

// lifecycle events run whether the object is on or off, every other event waits for the object and the node's own slot
// to be on -xlinka
internal static class ScriptLifecycle
{
    private static readonly object Marker = new();
    private static readonly ConditionalWeakTable<ScriptGraphNode, object> _started = new();
    private static readonly ConditionalWeakTable<ScriptGraphNode, object> _loaded = new();

    public static bool RunsWhileOff(Type payload)
        => payload == typeof(ScriptStarted) || payload == typeof(ObjectActivated) || payload == typeof(ObjectDeactivated)
            || payload == typeof(ObjectDuplicated) || payload == typeof(ObjectLoaded) || payload == typeof(ObjectSaving)
            || payload == typeof(ObjectDestroying);

    // once per node life on this machine, a show, a regroup or a restart after a fault is not a start
    public static bool FirstStart(ScriptGraphNode node)
    {
        if (_started.TryGetValue(node, out _))
            return false;
        _started.Add(node, Marker);
        return true;
    }

    // deleted then undone counts as a new life, same as a copy read back in
    public static void Forget(ScriptGraphNode node) => _started.Remove(node);

    // called from the node's Load, its first run fires On Loaded once
    public static void MarkLoaded(ScriptGraphNode node) => _loaded.AddOrUpdate(node, Marker);

    public static bool TakeLoaded(ScriptGraphNode node) => _loaded.Remove(node);

    // before a world or item is written every running group under what is saved runs its On Saving right there on this
    // machine so what it sets goes into the save. world thread only
    public static void Saving(World? world, Slot? under)
    {
        if (world == null || under == null || under.IsDestroyed || !world.IsOnWorldThread || world.ScriptsIfAny is not { } scripts)
            return;
        // copy the list, a flow placing or wiring nodes regroups while it runs
        foreach (var group in new System.Collections.Generic.List<ScriptNodeGroup>(scripts.Groups.All))
        {
            if (group.IsDestroyed)
                continue;
            if (group.Runtime is not { CanRun: true } runtime || group.Slot is not { } home
                || !(ReferenceEquals(home, under) || home.IsDescendantOf(under)))
                continue;
            foreach (var entry in runtime.Runner.Instance.Events)
            {
                if (entry.PayloadType != typeof(ObjectSaving))
                    continue;
                var id = entry.NodeId;
                scripts.RunNow(runtime, runner => runner.Raise(id, new ObjectSaving()));
            }
        }
    }
}
