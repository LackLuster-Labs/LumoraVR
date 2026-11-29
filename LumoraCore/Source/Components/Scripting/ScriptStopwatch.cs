// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

// Uses the session clock. Saves elapsed time and resumes a running stopwatch from that value on load.
[ComponentCategory("Hidden")]
public sealed class ScriptStopwatch : Component
{
    public readonly SyncPlayback Watch;

    public ScriptStopwatch()
    {
        Watch = new SyncPlayback();
    }

    internal static ScriptStopwatch? On(Slot slot)
    {
        foreach (var component in slot.Components)
        {
            if (component is ScriptStopwatch { IsDestroyed: false } watch)
                return watch;
        }
        return null;
    }

    // attached by whichever machine first starts, stops or resets it, like a node's object state
    internal static ScriptStopwatch Of(Slot slot)
    {
        if (On(slot) is { } existing)
            return existing;
        using (slot.World?.DataModelPermissions?.EnterSystemBypass())
            return slot.AttachComponent<ScriptStopwatch>();
    }
}
