// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// null when there's no reference by that name, or it's host-only
[Node("World/References/Reference Named", Capability.WorldRead, Description = "A component's reference field by its name, exact and case sensitive: Clip on a clip player, Source on an audio output, Texture on a material.",
    Keywords = "pointer, reference by name")]
public sealed class ReferenceNamed : ReadNode
{
    [return: Port("reference")]
    public static ISyncRef? Run(ScriptContext ctx, Component? component, string? name)
    {
        if (!ScriptReads.Visible(ctx, component) || string.IsNullOrEmpty(name))
            return null;
        int index = ScriptComponents.Find(component!, name);
        if (index < 0)
            return null;
        return component!.GetSyncMember(index) is ISyncRef reference and not ConflictingSyncElement { IsHostOnly: true } ? reference : null;
    }
}
