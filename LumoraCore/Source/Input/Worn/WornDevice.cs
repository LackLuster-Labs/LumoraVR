// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input.Worn;

// written by WornDevices only
public sealed class WornDevice
{
    public WornKind Kind { get; internal set; }

    // stays the same between runs on this machine. trackers use the public id, never a serial
    public string Key { get; internal set; } = string.Empty;

    // the given name, else the hardware's own, empty = neither
    public string Name { get; internal set; } = string.Empty;
    public string GivenName { get; internal set; } = string.Empty;
    public string Model { get; internal set; } = string.Empty;

    public string Source { get; internal set; } = string.Empty;

    public bool BareHand { get; internal set; }

    public WornState State { get; internal set; }

    // whole seconds since it last came in while Silent, else -1
    public int SilentSeconds { get; internal set; } = -1;

    public BatteryState Battery { get; internal set; } = BatteryState.Unknown;

    // from 1, the number on its dot
    public int Number { get; internal set; }

    public BodyNode Place { get; internal set; } = BodyNode.NONE;

    // role from the runtime, names the body part when avatars dont follow that tracker
    public TrackerRole Role { get; internal set; }

    public bool SwitchedOff { get; internal set; }

    // lined up with nothing at the last calibration, moves nothing until it gets a place
    public bool LeftOut { get; internal set; }
    public bool NeedsCalibration { get; internal set; }
    // utc, null when it was never measured
    public DateTime? CalibratedAt { get; internal set; }
    public TrackerFamily Family { get; internal set; }

    // the model as the hardware told it, empty when Model is only a guess from where it comes from
    internal string Told = string.Empty;

    // can be a serial so keep it internal
    internal string UniqueId = string.Empty;
    internal ITracker? Tracker;

    // has a saved place, name or switch on this machine
    internal bool Stored;

    // how hard it is moving, metres a second with turning counted in, see TrackerMotion
    public float Motion { get; internal set; }

    public int Version { get; internal set; }

    internal long SteadyAt = -1;
}
