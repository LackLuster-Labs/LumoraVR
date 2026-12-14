// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("UI/Text Input/Unfocus Field", Capability.UsersAffect, Description = "Takes the keys back from the text field on the slot when the person who set the call off is typing into it, keeping what was typed, the way clicking away does. With the slot unwired it takes them back from whichever field in this world they are typing into. It says whether it had them.")]
[FormerName("ClearTextFocus", Ports = "cleared=unfocused")]
public sealed class UnfocusTextField : ActionNode
{
    [return: Port("unfocused")]
    public static bool Run(ScriptContext ctx, [TellsUnwired] Slot? slot)
    {
        if (ctx.IsUnwired(nameof(slot)))
        {
            if (!ctx.CausedHere || ScriptTextFocus.Focused(ctx) is not { } focused)
                return false;
            focused.Unfocus();
            return true;
        }
        if (ScriptTextFocus.FieldOn(ctx, slot) is not { } field)
        {
            ScriptTextFocus.Missed(ctx, slot);
            return false;
        }
        if (!field.IsFocused || !ctx.CausedHere)
            return false;
        field.Unfocus();
        return true;
    }
}
