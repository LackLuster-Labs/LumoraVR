// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("UI/Text Input/Focus Field", Capability.UsersAffect, Description = "Gives the keys of whoever set the call off to the text field on the slot, the way clicking it does. It says whether it did.")]
public sealed class FocusTextField : ActionNode
{
    [return: Port("focused")]
    public static bool Run(ScriptContext ctx, Slot? slot)
    {
        if (ScriptTextFocus.FieldOn(ctx, slot) is not { } field)
        {
            ScriptTextFocus.Missed(ctx, slot);
            return false;
        }
        if (!ScriptTextFocus.ByThisPerson(ctx))
        {
            if (ctx.Cause == null)
                ctx.Fail("a field is focused only in answer to something a person did");
            return false;
        }
        if (field.ReadOnly.Value || !field.CanInteract)
        {
            ctx.Fail($"the field on {ScriptReads.Named(slot)} cannot be typed into");
            return false;
        }
        if (ctx.World.DataModelPermissions?.AllowsDomain(ctx.World.LocalUser, DataModelPermissionDomain.Touch) == false)
        {
            ctx.Fail("their role may not touch things here");
            return false;
        }
        field.Focus();
        if (field.IsFocused)
            return true;
        ctx.Fail($"the field on {ScriptReads.Named(slot)} did not take the keys");
        return false;
    }

}
