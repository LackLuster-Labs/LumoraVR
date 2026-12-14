// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// heard off the persons own presence flag, the world manager writes it here as focus moves so its this machines own -xlinka
[Node("World/Worlds/On World Focused", Description = "This world came to the front on this machine. Each machine hears only its own person's switch.",
    Keywords = "world focused, focus gained, came back, returned to world, switched to, back in front")]
public sealed class OnWorldFocused : EventNode<WorldFocusGained>
{
    public static void Listen(EventHearing<WorldFocusGained> hearing)
        => ScriptWorlds.HearFocus(hearing, focused: true, localOnly: true, static (_, _) => new WorldFocusGained());
}
