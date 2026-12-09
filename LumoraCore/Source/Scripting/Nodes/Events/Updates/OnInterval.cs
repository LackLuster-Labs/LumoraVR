// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// a long frame fires once, not once per missed interval -xlinka
[Node("Time/Ticks/Every N Seconds", Description = "Fires every \"seconds\" set on the node, by the world's clock, with how many times it has fired.",
    Keywords = "timer, interval, repeat, periodic, clock, tick")]
[TimedEvent]
[FormerName("EveryInterval", Ports = "updatingUser=runner,skipIfNull=needsRunner")]
public sealed class OnInterval : EventNode<IntervalElapsed>
{
    public static bool Fires(ScriptContext ctx, User? runner = null, bool needsRunner = false)
        => ScriptEventRules.Updates(ctx, runner, needsRunner);
}
