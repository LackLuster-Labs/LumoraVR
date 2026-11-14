// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// replicate focus loss without revealing the destination world - xlinka
[Node("Users/Events/On User Unfocused", Description = "Someone put another world in front on their machine and is still in this session. Every machine hears it, only the host fires unless Only Host is off.",
    Keywords = "user unfocused, focus lost, went away, another world, switched away, world hop")]
public sealed class OnUserUnfocused : EventNode<UserFocusLost>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = true) => ScriptEventRules.HostIfAsked(ctx, onlyHost);

    public static void Listen(EventHearing<UserFocusLost> hearing)
        => ScriptWorlds.HearFocus(hearing, focused: false, localOnly: false, static (_, user) => new UserFocusLost(user));
}
