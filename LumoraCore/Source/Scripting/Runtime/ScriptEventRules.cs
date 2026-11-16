// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

internal static class ScriptEventRules
{
    // one machine, the Updating User's. no user = skipped if skipIfNull, else the hosts
    // except on a users own worn stuff which only they can change
    public static bool Updates(ScriptContext ctx, User? updatingUser, bool skipIfNull)
    {
        var user = updatingUser is { IsDestroyed: false } ? updatingUser : null;
        if (user == null)
        {
            if (skipIfNull)
                return false;
            user = OwnerWearing(ctx);
            if (user == null)
                return ctx.World.IsAuthority;
        }
        return ReferenceEquals(user, ctx.World.LocalUser);
    }

    public static bool HostIfAsked(ScriptContext ctx, bool onlyHost) => !onlyHost || ctx.World.IsAuthority;

    // a touch every machine sees fires once on the touchers machine, or the hosts if no user touched or they left
    // on a users own worn thing only their machine may change it so theirs fires no matter who touched
    // older saves read Every Machine as unset so they fire once too -xlinka
    public static bool Touches(ScriptContext ctx, bool everyMachine)
    {
        if (everyMachine)
            return true;
        if (OwnerWearing(ctx) is { } wearer)
            return ReferenceEquals(wearer, ctx.World.LocalUser);
        if (ctx.Cause is { IsDestroyed: false } person)
            return ReferenceEquals(person, ctx.World.LocalUser);
        return ctx.World.IsAuthority;
    }

    // Only For User's machine. no user = every machine, except under a users root which only that users machine handles
    public static bool Changes(ScriptContext ctx, User? onlyForUser)
    {
        if (onlyForUser is { IsDestroyed: false })
            return ReferenceEquals(onlyForUser, ctx.World.LocalUser);
        return ctx.Self?.ActiveUserRoot is not { } root || ReferenceEquals(root, ctx.World.LocalUser?.Root);
    }

    // for choices only the local user should make, world graphs run on their machine too
    // true when they triggered this flow by hand or it's their own worn thing
    public static bool PersonChose(ScriptContext ctx)
        => ctx.ActedByThisPerson || (OwnerWearing(ctx) is { } wearer && ReferenceEquals(wearer, ctx.World.LocalUser));

    // the user who wears these nodes' home and made every one of them, else null
    internal static User? WearerOf(ScriptNodeGroup? group)
    {
        if (group?.Slot?.ActiveUser is not { IsDestroyed: false } wearer)
            return null;
        return group.AllMadeBy(wearer.HoldsByte) ? wearer : null;
    }

    private static User? OwnerWearing(ScriptContext ctx)
    {
        if (ctx.Self?.ActiveUser is not { IsDestroyed: false } wearer)
            return null;
        return ctx.Group?.AllMadeBy(wearer.HoldsByte) == true ? wearer : null;
    }
}
