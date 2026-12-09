// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// fires after the frame's update. One Machine on, who it fires for is ScriptEventRules.Updates like On Frame, so a
// write to the world lands once not once per person. off it's ScriptEventRules.Changes like When True, what every
// card saved before the setting existed did -xlinka
[Node("Flow/Watchers/Each Frame While", Description = "Fires every frame while condition is true. With One Machine on, as new cards start, it runs on the runner's machine, else on the host, or on the wearer's machine on something of the wearer's own; Needs Runner stops it. Off, it runs on every machine with nobody set.",
    Keywords = "while true, every frame while, update while, repeat while, hold, loop while true")]
[FormerName("FireWhileTrue", Ports = "onlyForUser=runner,skipIfNull=needsRunner")]
public sealed class EachFrameWhile : EventNode<ConditionCheck>
{
    public static bool Fires(ScriptContext ctx, bool condition = false, User? runner = null, bool needsRunner = false,
        [Setting(NewCards = true)] bool oneMachine = false)
        => condition && (oneMachine ? ScriptEventRules.Updates(ctx, runner, needsRunner) : ScriptEventRules.Changes(ctx, runner));
}
