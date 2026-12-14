// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// see ScriptEventRules.Updates for which machine
[Node("Time/Ticks/On Frame", Description = "Every frame on the runner's machine, after the script's queued events. With nobody set it runs on the host, or on the wearer's machine on something of their own; Needs Runner stops it instead.",
    Keywords = "update, tick, every frame, each frame, per frame, game loop, frame, runner")]
[FormerName("OnUpdate", Ports = "updatingUser=runner,skipIfNull=needsRunner")]
public sealed class OnFrame : EventNode<FrameTick>
{
    public static bool Fires(ScriptContext ctx, User? runner = null, bool needsRunner = false)
        => ScriptEventRules.Updates(ctx, runner, needsRunner);
}
