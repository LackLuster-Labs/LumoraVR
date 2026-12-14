// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal static class ScriptGroupEvents
{
    // posts to every group on the opener's object, once each. groups come from wires but two unwired chains on one
    // object still belong together
    // the object is read when the event arrives so it follows a regroup or pack
    public static void Post<T>(ScriptNodeGroup? opener, T payload) where T : struct
    {
        var world = opener?.World;
        if (opener == null || world == null || world.IsDisposed)
            return;
        world.RunSynchronously(() =>
        {
            var group = opener.Current;
            if (group.Slot is not { IsDestroyed: false } home)
            {
                Deliver(group, payload);
                return;
            }
            foreach (var listener in world.Scripts.Groups.On(home))
                Deliver(listener, payload);
        });
    }

    private static void Deliver<T>(ScriptNodeGroup group, T payload) where T : struct
    {
        if (group.IsDestroyed || group.Runtime is not { CanRun: true } runtime)
            return;
        foreach (var entry in runtime.Runner.Instance.Events)
        {
            if (entry.PayloadType != typeof(T))
                continue;
            var node = entry.NodeId;
            runtime.Enqueue(runner => runner.Raise(node, payload));
        }
    }
}
