// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Properties/Has Tag", Capability.WorldRead, Hidden = true, Description = "Retired: Tag into Is Equal does the same. Whether the slot's tag is exactly this text, case included.")]
public sealed class SlotHasTag : ReadNode
{
    [return: Port("has")]
    public static bool Run(ScriptContext ctx, Slot? slot, string? tag)
        => ScriptReads.Visible(ctx, slot) && string.Equals(slot!.Tag.Value ?? string.Empty, tag ?? string.Empty, StringComparison.Ordinal);
}
