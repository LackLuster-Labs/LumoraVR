// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// see ScriptEventRules.Updates for which machine
[Node("Flow/Events/On Update", Description = "Every frame on the updating user's machine, after the script's queued events. With nobody set it runs on the host, or on the wearer's machine on something of their own; Skip If Null stops it instead.",
    Keywords = "update, tick, every frame, each frame, per frame, game loop, frame, updating user")]
public sealed class OnUpdate : EventNode<FrameTick>
{
    public static bool Fires(ScriptContext ctx, User? updatingUser = null, bool skipIfNull = false)
        => ScriptEventRules.Updates(ctx, updatingUser, skipIfNull);
}
