// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// where unpositioned sound goes on the listener's speakers, Auto keeps each channel on its own speaker
// a missing speaker's share goes to the nearest ones, so stereo still gets all of it
public enum AudioSpeakerTarget
{
    Auto,
    Front,
    FrontLeft,
    FrontRight,
    Center,
    LowFrequency,
    Back,
    BackLeft,
    BackRight,
    Side,
    SideLeft,
    SideRight,
    Everywhere,
}
