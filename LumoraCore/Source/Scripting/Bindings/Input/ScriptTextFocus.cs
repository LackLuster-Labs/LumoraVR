// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Scripting;

// own world only, world in focus, after a local user action. typing holds walk keys and free focus pins the user -xlinka
internal static class ScriptTextFocus
{
    public static bool InFront(ScriptContext ctx) => ScriptInput.InFront(ctx);

    public static TextInput? FieldOn(ScriptContext ctx, Slot? slot)
        => InFront(ctx) && ScriptReads.Visible(ctx, slot) && slot!.GetComponent<TextInput>() is { IsDestroyed: false } field ? field : null;

    public static void Missed(ScriptContext ctx, Slot? slot)
    {
        if (!InFront(ctx))
            ctx.Fail("this world is not the one in front of the person");
        else if (ScriptReads.Reached(ctx, slot))
            ctx.Fail($"{ScriptReads.Named(slot)} has no text field");
    }

    // local focused text field, if the script can see it
    public static TextInput? Focused(ScriptContext ctx)
        => InFront(ctx) && TextInput.Focused is { IsDestroyed: false } field && ScriptReads.Visible(ctx, field.Slot) ? field : null;

    public static bool ByThisPerson(ScriptContext ctx)
        => ctx.Cause is { IsDestroyed: false } cause && ReferenceEquals(cause, ctx.World.LocalUser);
}
