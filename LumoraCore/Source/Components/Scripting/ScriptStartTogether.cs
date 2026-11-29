// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Logging;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// delay graph events until every running group is ready so start-time cross-calls can resolve
// Gathering extends the barrier during import and HoldLimit prevents indefinite blocking - xlinka
[ComponentCategory("Scripting")]
public sealed class ScriptStartTogether : Component
{
    public const double HoldLimit = 120.0;

    public readonly Sync<bool> Gathering = new();

    private bool _released;
    private ulong _checkedFrame = ulong.MaxValue;
    private bool _holding;
    private double _heldSince = double.NaN;

    // the nearest one at or above slot
    internal static ScriptStartTogether? Above(Slot? slot)
    {
        for (var at = slot; at != null && !at.IsDestroyed; at = at.Parent)
        {
            if (at.GetComponent<ScriptStartTogether>() is { IsDestroyed: false } found)
                return found;
        }
        return null;
    }

    internal bool Released => _released;

    // worked out once a frame, every runtime under it asks
    internal bool Holds()
    {
        if (_released || IsDestroyed || World is not { } world || Slot is not { IsDestroyed: false } slot)
            return false;
        ulong frame = world.Time.UpdateIndex;
        if (frame == _checkedFrame)
            return _holding;
        _checkedFrame = frame;
        double now = world.Time.TotalTime;
        if (double.IsNaN(_heldSince))
            _heldSince = now;
        int running = 0, pending = 0;
        if (!Gathering.Value && world.ScriptsIfAny is { } scripts)
        {
            foreach (var group in scripts.Groups.All)
            {
                if (group.IsDestroyed || group.Slot is not { } home || !(ReferenceEquals(home, slot) || home.IsDescendantOf(slot)))
                    continue;
                if (group.StartPending)
                    pending++;
                else if (group.IsRunning)
                    running++;
            }
        }
        bool waited = now - _heldSince > HoldLimit;
        if (!Gathering.Value && pending == 0 || waited)
        {
            _released = true;
            _holding = false;
            if (waited)
                Logger.Warn($"Loom: the graphs under '{slot.Name.Value}' started after waiting {HoldLimit:0} s, {pending} of them never got going");
            else
                Logger.Log($"Loom: {running} graphs under '{slot.Name.Value}' start together after {now - _heldSince:0.0} s");
            return false;
        }
        _holding = true;
        return true;
    }
}
