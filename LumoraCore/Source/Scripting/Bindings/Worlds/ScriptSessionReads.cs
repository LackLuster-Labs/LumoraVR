// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Scripting;

// join link carries the hosts network addresses so world and host scripts only, and only for a joinable session -xlinka
internal static class ScriptSessionReads
{
    public static WorldSettings? Settings(ScriptContext ctx)
        => ctx.World.RootSlot?.GetComponent<WorldSettings>() is { IsDestroyed: false } settings ? settings : null;

    public static int Present(ScriptContext ctx)
    {
        int count = 0;
        foreach (var user in ScriptReads.Users(ctx))
        {
            if (user.IsPresent.Value)
                count++;
        }
        return count;
    }

    public static Uri? JoinLink(ScriptContext ctx)
    {
        var world = ctx.World;
        // the link has the host's network addresses and a guest-made graph runs here too, it could leak them
        if (!world.IsAuthority || ctx.Group?.AllMadeBy(made => made == RefIDConstants.AUTHORITY_BYTE || world.LocalUser?.HoldsByte(made) == true) != true)
            return null;
        if (Settings(ctx) is not { } settings || settings.AccessLevel.Value == World.WorldAccessLevel.Private)
            return null;
        var urls = world.SessionURLs;
        return urls.Count > 0 ? urls[0] : null;
    }
}
