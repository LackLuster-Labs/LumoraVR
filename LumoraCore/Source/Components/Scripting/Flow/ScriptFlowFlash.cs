// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

// local setting kept with the account. stays on while the tool is put away, the hand has to be free to set
// the graph off - xlinka
public static class ScriptFlowFlash
{
    public const string Key = "Loom.FlashFlow";

    private static int _state = -1;

    static ScriptFlowFlash()
    {
        Settings.Changed += (key, _) =>
        {
            if (key == Key)
                _state = -1;
        };
    }

    public static readonly color FailedTint = new(1f, 0.10f, 0.08f, 1f);
    public static readonly color WorkedTint = new(0.12f, 0.95f, 0.34f, 1f);
    public static readonly color PassedTint = new(0.78f, 0.86f, 1f, 1f);

    public static bool On
    {
        get
        {
            int state = _state;
            if (state < 0)
            {
                state = bool.TryParse(Settings.ReadValue(Key, string.Empty), out var on) && on ? 1 : 0;
                _state = state;
            }
            return state == 1;
        }
        set
        {
            if (value == On)
                return;
            // the key only exists while it differs from the default
            if (value)
                Settings.WriteValue(Key, bool.TrueString);
            else
                Settings.DeleteValue(Key);
            _state = value ? 1 : 0;
        }
    }

    public static color TintOf(ScriptFlowOutcome outcome) => outcome switch
    {
        ScriptFlowOutcome.Failed => FailedTint,
        ScriptFlowOutcome.Worked => WorkedTint,
        _ => PassedTint,
    };

    // only an exit with a failing one beside it counts as Worked. the first exit of an Await fires when the wait starts so
    // thats only Passed
    public static ScriptFlowOutcome OutcomeOf(NodeOverload overload, int exit)
    {
        var exits = overload.Real.FlowOutputs;
        if ((uint)exit >= (uint)exits.Count)
            return ScriptFlowOutcome.Passed;
        if (Fails(exits[exit]))
            return ScriptFlowOutcome.Failed;
        if (exit == 0 && overload.Definition.Kind == NodeKind.Await)
            return ScriptFlowOutcome.Passed;
        foreach (var other in exits)
        {
            if (Fails(other))
                return ScriptFlowOutcome.Worked;
        }
        return ScriptFlowOutcome.Passed;
    }

    private static bool Fails(string exit)
        => exit is "denied" or "ignored" || exit.StartsWith("fail", StringComparison.OrdinalIgnoreCase)
            || exit.StartsWith("onFail", StringComparison.OrdinalIgnoreCase);
}
