// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;

namespace Lumora.Core.Components.Avatar;

// where a tracker gets its offsets from after a move
public enum TrackerSeat
{
    Nowhere,
    // its own fit, measured near enough to the new place
    Fitted,
    // the fit of the tracker that was there, same model strapped on the same way
    TakenOver,
    // no fit for this place, drives nothing until the next calibration
    NeedsCalibration,
}

public readonly struct TrackerMove
{
    public readonly bool Done;
    public readonly TrackerSeat Seat;

    // the one that had the place before, null when it was free
    public readonly string? OtherId;
    public readonly BodyNode OtherPlace;
    public readonly TrackerSeat OtherSeat;

    internal TrackerMove(TrackerSeat seat, string? otherId, BodyNode otherPlace, TrackerSeat otherSeat)
    {
        Done = true;
        Seat = seat;
        OtherId = otherId;
        OtherPlace = otherPlace;
        OtherSeat = otherSeat;
    }
}
