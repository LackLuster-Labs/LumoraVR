// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

// empty or null name = system default, which follows a newly plugged headset. a named device doesnt
// calls return at once and the work happens on the platforms own thread in order, reads give what it last saw -xlinka
public interface IAudioDevicePlatform
{
    IReadOnlyList<string> InputDevices { get; }
    IReadOnlyList<string> OutputDevices { get; }

    string CurrentInputDevice { get; }
    string CurrentOutputDevice { get; }

    // re-enumerate, devices plugged in since the last call only show up in the lists after this
    void Refresh();

    // done runs on the platforms thread once every refresh and apply asked for before it has finished
    void Settled(Action done);

    void ApplyInput(string? deviceName);
    void ApplyOutput(string? deviceName);

    // what a person reads for a device in the lists, the name itself where the platform has nothing better. the name
    // stays what gets saved and applied
    string DeviceLabel(string device) => device;
}
