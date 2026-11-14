// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// their machine writes the presence flag on a focus switch and it syncs, so every machine hears it -xlinka
[Node("Users/Events/On User Focused", Description = "Someone brought this world back to the front on their machine. Every machine hears it, only the host fires unless Only Host is off.",
    Keywords = "user focused, focus gained, came back, returned, back from another world, present again")]
public sealed class OnUserFocused : EventNode<UserFocusGained>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = true) => ScriptEventRules.HostIfAsked(ctx, onlyHost);

    public static void Listen(EventHearing<UserFocusGained> hearing)
        => ScriptWorlds.HearFocus(hearing, focused: true, localOnly: false, static (_, user) => new UserFocusGained(user));
}
