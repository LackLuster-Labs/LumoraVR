// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// raw sticks not a locomotion module, sitting mutes locomotion input so nothing would ever release
// grace window because the stick push into a touch trigger is often still held on the landing frame -xlinka
[ComponentCategory("Users/Avatar")]
public class SeatReleaseOnMove : Component
{
    // falls back to a Seat on this slot
    public readonly SyncRef<Seat> TargetSeat;

    public readonly Sync<bool> ReleaseOnJump;

    // zero disables the stick path
    public readonly Sync<float> MoveStrengthThreshold;

    // seconds after sitting during which input is ignored
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> GracePeriod;

    public SeatReleaseOnMove()
    {
        TargetSeat = new SyncRef<Seat>(this);
        ReleaseOnJump = new Sync<bool>(this, true);
        MoveStrengthThreshold = new Sync<float>(this, 0.8f);
        GracePeriod = new Sync<float>(this, 0.5f);
    }

    private bool _wasSeated;
    private float _grace;

    private Seat? ResolveSeat()
    {
        var seat = TargetSeat.Target;
        if (seat != null && !seat.IsDestroyed)
            return seat;
        seat = Slot?.GetComponent<Seat>();
        return seat != null && !seat.IsDestroyed ? seat : null;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var seat = ResolveSeat();
        bool seated = seat != null && seat.IsLocalUserSeated;

        if (seated && !_wasSeated)
            _grace = MathF.Max(GracePeriod.Value, 0f);
        _wasSeated = seated;

        if (!seated || seat == null)
            return;

        if (_grace > 0f)
        {
            _grace -= delta;
            return;
        }

        // free camera keys fly the camera, not the sitter
        if (Seat.ReleaseKeysBusy(World))
            return;

        var input = Engine.Current?.InputInterface;

        float threshold = MoveStrengthThreshold.Value;
        if (threshold > 0f)
        {
            var axis = MovementInputs.ReadMovementAxis(input!);
            if (axis.LengthSquared >= threshold * threshold)
            {
                seat.Release();
                return;
            }
        }

        if (ReleaseOnJump.Value && MovementInputs.ReadJump(input!))
            seat.Release();
    }
}
