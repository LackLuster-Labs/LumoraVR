// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Streams;

public abstract class ImplicitStream : Stream
{
    protected readonly Sync<uint> _period = new();
    protected readonly Sync<uint> _phase = new();

    private bool _forceUpdatePoint;

    // stream ticks at the worlds network rate
    public override uint Period => _period.Value;

    public override uint Phase => _phase.Value;

    public void ForceUpdate()
    {
        CheckOwnership();
        _forceUpdatePoint = true;
    }

    // implicit streams are true only if ForceUpdate was called
    public override bool IsExplicitUpdatePoint(ulong timePoint)
    {
        bool forceUpdatePoint = _forceUpdatePoint;
        _forceUpdatePoint = false;

        // implicit update point so dont also do explicit
        if (IsImplicitUpdatePoint(timePoint))
            return false;

        return forceUpdatePoint;
    }

    public void SetUpdatePeriod(uint period, uint phase)
    {
        CheckOwnership();
        _period.Value = period;
        _phase.Value = phase;
    }
}
