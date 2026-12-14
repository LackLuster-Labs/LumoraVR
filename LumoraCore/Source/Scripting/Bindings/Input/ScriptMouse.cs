// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;

namespace Lumora.Core.Scripting;

// unwired reads use this machine's mouse. Local users read the real device, remote users read
// streamed input requested on first use. Null or departed users read neutral input - xlinka
internal static class ScriptMouse
{
    // true = read this machines mouse, false = the feed, null for nobody
    public static bool Here(ScriptContext ctx, User? user, out UserMouseFeed? feed)
    {
        feed = null;
        if (ScriptControllers.ReadsThisMachine(ctx, user))
            return true;
        if (ScriptControllers.InSession(ctx, user))
            feed = UserMouseFeed.For(user!);
        return false;
    }
}
