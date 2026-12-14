// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// migrate legacy graph nodes under the object they ran on. The allocation owner performs the migration
// so avatar nodes keep their owner; the host handles allocations with no current owner - xlinka
internal static class ScriptGraphMigration
{
    private static bool Mine(Component part)
    {
        var world = part.World;
        if (world == null)
            return false;
        byte made = part.ReferenceID.GetUserByte();
        if (world.LocalUser?.HoldsByte(made) == true)
            return true;
        if (!world.IsAuthority)
            return false;
        foreach (var user in world.GetAllUsers())
        {
            if (!user.IsDestroyed && user.HoldsByte(made))
                return false;
        }
        return true;
    }

    public static void Step(ScriptHost host)
    {
        var world = host.World;
        if (world == null || host.IsDestroyed || host.Slot is not { IsDestroyed: false } slot || !Mine(host))
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            if (ScriptGraphEditing.FindSpace(host) is { } open)
            {
                WriteOut(open, slot);
            }
            else if (host.Graph.Target != null)
            {
                if (host.Graph.Target is IUrlAssetProvider { IsLoadPending: true })
                    return;
                if (host.Graph.IsAssetAvailable && host.Graph.Asset?.Graph is { } graph)
                {
                    var bindings = new IWorldElement?[host.Bindings.Count];
                    for (int i = 0; i < bindings.Length; i++)
                        bindings[i] = host.Bindings[i];
                    foreach (var made in ScriptGraphPacking.MakeNodes(slot, graph, bindings, Standing(host, graph), packed: true))
                        WorldPointEra(made);
                }
                else
                {
                    // not loaded yet or never will be, leave it and log once
                    if ((host.Graph.Target as IUrlAssetProvider)?.LoadFailure is string failure && !_told.Contains(host.ReferenceID))
                    {
                        _told.Add(host.ReferenceID);
                        Logging.Logger.Warn($"Loom: nodes stored on {slot.Name.Value} did not load: {failure}");
                    }
                    return;
                }
            }
            if (host.Graph.Target is Component { IsDestroyed: false } provider && ReferenceEquals(provider.Slot, slot))
                provider.Destroy();
            host.Destroy();
        }
    }

    private static readonly System.Collections.Generic.HashSet<RefID> _told = new();

    // for a graph slot left with no owning script
    public static void Step(ScriptGraphSpace space)
    {
        var world = space.World;
        if (world == null || space.IsDestroyed || space.Kind.Value == GraphKind.Shader || space.Host.Target is { IsDestroyed: false } || !Mine(space))
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
            WriteOut(space, space.Slot.Parent ?? world.RootSlot);
    }

    // open nodes stay where they are under the object. a switched off graph stays off in its own slot, the slot
    // switch is what stops nodes
    private static void WriteOut(ScriptGraphSpace space, Slot onto)
    {
        bool packed = space.Packed.Value;
        var holder = space.Slot;
        if (!holder.ActiveSelf.Value)
        {
            foreach (var node in space.Nodes)
                ScriptGraphEditing.SetPacked(node, packed);
            holder.Name.Value = ScriptGraphEditing.GroupSlotName;
            space.Destroy();
            return;
        }
        var nodes = new System.Collections.Generic.List<ScriptGraphNode>(space.Nodes);
        foreach (var node in nodes)
        {
            node.Slot.SetParent(onto, preserveGlobalTransform: true);
            ScriptGraphEditing.SetPacked(node, packed);
            WorldPointEra(node);
        }
        if (holder.ChildCount == 0)
            holder.Destroy();
        else
            space.Destroy();
    }

    // legacy one-shot points used world coordinates unless the long form had a wired parent.
    // migrate only the former to world-point nodes - xlinka
    private static void WorldPointEra(ScriptGraphNode node)
    {
        string type = node.NodeType.Value ?? string.Empty;
        string signature = node.Signature.Value ?? string.Empty;
        bool old = signature.Length == 0 || signature == ScriptSounds.OldShortForm;
        string? world = type switch
        {
            "PlayOneShot" when old => ScriptSounds.ShortForm,
            "PlayOneShot" when signature == ScriptSounds.OldLongForm && !Fed(node, "parent") => ScriptSounds.LongForm,
            "OneShotToEnd" when old => ScriptSounds.ShortForm,
            _ => null,
        };
        if (world != null)
            node.Signature.Value = world;
    }

    private static bool Fed(ScriptGraphNode node, string port)
    {
        if (node.FindInput(port) is { Node.Value.IsNull: false })
            return true;
        foreach (var value in node.Values)
        {
            if (value.Port.Value == port)
                return true;
        }
        return false;
    }

    private static ScriptGraphPlacement.Frame Standing(ScriptHost host, ScriptGraph graph)
    {
        var slot = host.Slot;
        if (host.GraphTurn.Value.LengthSquared > 0.5f)
            return new ScriptGraphPlacement.Frame(slot.LocalPointToGlobal(host.GraphAt.Value),
                (slot.GlobalRotation * host.GraphTurn.Value.Normalized).Normalized, 1f);
        return ScriptGraphPlacement.Above(slot, ScriptGraphLayout.Extent(graph, GraphLanguage.Script));
    }
}
