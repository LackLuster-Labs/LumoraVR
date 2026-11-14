// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Reflection;
using Lumora.Core.Components;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/List Named", Capability.WorldRead, Hidden = true, Description = "Retired: a reference variable of type SyncList pointed at the list, read with Read Variable, does the same. A component's list by its member name, exact and case sensitive, as the inspector lists it: Points on a convex hull, Vertices on a raw mesh. Nothing for a name that isn't a list or a component the script can't see.")]
[Evaluates(Evaluation.Tree)]
public sealed class ListNamed : ReadNode
{
    [return: Port("list")]
    public static ISyncList? Run(ScriptContext ctx, Component? component, string? name)
    {
        if (!ScriptReads.Visible(ctx, component) || string.IsNullOrEmpty(name))
            return null;
        int index = ScriptComponents.Find(component!, name);
        return index >= 0 && Reachable(component!, index, out var list) && ScriptSyncLists.Readable(ctx, list) ? list : null;
    }

    // same cut as Field Named, protection and hidden members stay out of reach -xlinka
    internal static bool Reachable(Component component, int index, out ISyncList list)
    {
        list = null!;
        if (component is AvatarProtection || component.GetSyncMember(index) is not ISyncList member
            || member is ConflictingSyncElement { IsHostOnly: true }
            || component.GetSyncMemberFieldInfo(index).GetCustomAttribute<HideInInspectorAttribute>() != null)
            return false;
        list = member;
        return true;
    }
}
