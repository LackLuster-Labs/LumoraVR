// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Input;

namespace Lumora.Core.Scripting;

// unwired and local-user reads use this machine's controller
// remote reads request streamed input on first use; null or departed users read neutral input - xlinka
internal static class ScriptControllers
{
    public static bool ReadsThisMachine(ScriptContext ctx, User? user) => ctx.TookUnwired || ctx.IsMachineUser(user);

    public static ControllerSample Read(ScriptContext ctx, User? user, bool right)
    {
        if (ReadsThisMachine(ctx, user))
            return ControllerSample.Of(ctx.World, right);
        return InSession(ctx, user) ? UserControllerFeed.For(user!, right).Sample : ControllerSample.Rest;
    }

    public static string Profile(ScriptContext ctx, User? user, bool right)
    {
        if (ReadsThisMachine(ctx, user))
            return ControllerSample.ProfileOf(ScriptInput.Of(ctx), right);
        return InSession(ctx, user) ? UserControllerFeed.For(user!, right).Profile.Value ?? string.Empty : string.Empty;
    }

    // the calls Cause user still reads as visible after leaving ffs, so check the id table for session membership
    public static bool InSession(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && ReferenceEquals(ctx.World.ReferenceController.GetObjectOrNull(user!.ReferenceID), user);
}
