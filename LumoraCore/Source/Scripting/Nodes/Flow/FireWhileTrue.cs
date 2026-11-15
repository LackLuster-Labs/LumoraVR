// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// fires after the frame's update. One Machine on, who it fires for is ScriptEventRules.Updates like On Update, so a
// write to the world lands once not once per person. off it's ScriptEventRules.Changes like Fire On True, what every
// card saved before the setting existed did -xlinka
[Node("Flow/Fire While True", Description = "Fires every frame while condition is true. With One Machine on, as new cards start, it runs on Only For User's machine, else on the host, or on the wearer's machine on something of the wearer's own; Skip If Null stops it. Off, it runs on every machine with nobody set.",
    Keywords = "while true, every frame while, update while, repeat while, hold, loop while true")]
public sealed class FireWhileTrue : EventNode<ConditionCheck>
{
    public static bool Fires(ScriptContext ctx, bool condition = false, User? onlyForUser = null, bool skipIfNull = false,
        [Setting(NewCards = true)] bool oneMachine = false)
        => condition && (oneMachine ? ScriptEventRules.Updates(ctx, onlyForUser, skipIfNull) : ScriptEventRules.Changes(ctx, onlyForUser));
}
