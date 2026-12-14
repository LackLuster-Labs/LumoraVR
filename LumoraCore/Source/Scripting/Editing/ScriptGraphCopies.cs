// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Scripting;

namespace Lumora.Core.Scripting;

// copy and save external cards reached by the object's graph, or the copy stays wired to the original group.
// copying an individual node deliberately keeps its original graph connections - xlinka
internal static class ScriptGraphCopies
{
    private static readonly ConditionalWeakTable<Slot, List<Slot>> MadeAlong = new();

    internal readonly record struct OutsideNodes(List<ScriptGraphNode> Taken, List<ScriptGraphNode> Refused);

    // nodes outside root in a group with a node inside it. refused ones are another accounts sealed thing or a published
    // worlds content leaving it, the copys wires to those come out empty
    internal static OutsideNodes? Outside(Slot root, bool leaving)
    {
        if (root.World?.ScriptsIfAny is null || root.GetComponent<ScriptGraphNode>() != null)
            return null;
        var inside = new List<ScriptGraphNode>();
        Collect(root, inside);
        if (inside.Count == 0)
            return null;
        var seen = new HashSet<ScriptGraphNode>(inside);
        var groups = new HashSet<ScriptNodeGroup>();
        List<ScriptGraphNode>? taken = null, refused = null;
        foreach (var node in inside)
        {
            if (node.IsDestroyed || node.ShaderSpace != null || node.Group is not { IsDestroyed: false } group || !groups.Add(group))
                continue;
            foreach (var member in group.Members)
            {
                if (!seen.Add(member) || member.IsDestroyed || member.Slot is not { IsDestroyed: false } slot
                    || slot.IsDescendantOf(root) || root.IsDescendantOf(slot))
                    continue;
                if (MayTake(slot, leaving))
                    (taken ??= new List<ScriptGraphNode>()).Add(member);
                else
                    (refused ??= new List<ScriptGraphNode>()).Add(member);
            }
        }
        if (taken == null && refused == null)
            return null;
        // a node under another taken nodes slot already comes with that one
        taken?.RemoveAll(node => taken.Exists(other => !ReferenceEquals(other, node) && node.Slot.IsDescendantOf(other.Slot)));
        return new OutsideNodes(taken ?? new List<ScriptGraphNode>(), refused ?? new List<ScriptGraphNode>());
    }

    private static void Collect(Slot slot, List<ScriptGraphNode> into)
    {
        foreach (var component in slot.Components)
        {
            if (component is ScriptGraphNode node)
                into.Add(node);
        }
        foreach (var child in slot.Children)
            Collect(child, into);
    }

    private static bool MayTake(Slot slot, bool leaving)
        => !Security.ItemSeals.Refuses(slot, Security.SealRule.SaveCopy, out _)
            && !(leaving && PublishedWorldCopies.RefusesObject(slot, null, out _));

    // world root stays world root and a plain folder in the world stays that folder. a card standing on another
    // object or on a users body goes on the world root, a copy never puts things into something else
    internal static Slot ParentFor(ScriptGraphNode node, Slot worldRoot)
    {
        var place = node.Place;
        if (place == null || place.IsDestroyed)
            return worldRoot;
        for (var at = place; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (OwnParts.IsBody(at) || ObjectBoundary.IsObjectRoot(at))
                return worldRoot;
        }
        return place;
    }

    internal static void Remember(Slot copy, List<Slot> along)
    {
        if (along.Count > 0)
            MadeAlong.AddOrUpdate(copy, along);
    }

    // the outside cards a copy brought along, they go wherever the copy goes in an undo step
    public static IReadOnlyList<Slot> MadeWith(Slot copy)
        => MadeAlong.TryGetValue(copy, out var along) ? along : System.Array.Empty<Slot>();
}
