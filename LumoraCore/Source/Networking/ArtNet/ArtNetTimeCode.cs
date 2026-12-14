// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// Type: 0 film at 24, 1 EBU at 25, 2 drop frame at 29.97, 3 SMPTE at 30. Stream 0 is the master
public readonly record struct ArtNetTimeCode(int Hours, int Minutes, int Seconds, int Frames, int Type, int Stream)
{
    public static bool IsValid(int hours, int minutes, int seconds, int frames, int type)
        => hours is >= 0 and <= 23 && minutes is >= 0 and <= 59 && seconds is >= 0 and <= 59
            && type is >= 0 and <= ArtNetProtocol.MaxTimeCodeType && frames >= 0 && frames < FramesIn(type);

    // whole frames per second, drop frame counts 30 and skips some
    public static int FramesIn(int type) => type switch
    {
        0 => 24,
        1 => 25,
        _ => 30,
    };
}
