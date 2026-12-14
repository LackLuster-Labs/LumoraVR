// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/State/Presence", Capability.UsersRead, Description = "Whether a user is here, as their own machine reports it.",
    Keywords = "afk, away, idle, in headset, vr active, dash open, platform dashboard, runtime overlay")]
public sealed class UserPresence : ReadNode
{
    [return: Port("present")]
    public static bool Run(ScriptContext ctx, User? user, out bool focused, out bool vr, out bool inHeadset, out bool dashOpen, out bool platformDashOpen)
    {
        focused = vr = inHeadset = dashOpen = platformDashOpen = false;
        if (!ScriptReads.Visible(ctx, user))
            return false;
        focused = user!.IsPresent.Value;
        vr = user.VRActive.Value;
        inHeadset = user.PresentInHeadset.Value;
        dashOpen = user.DashOpen.Value;
        platformDashOpen = user.PlatformDashOpen.Value;
        return ScriptBodyReads.IsPresent(user);
    }
}
