// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Audio;

// declared in order of reach so a permission cap is a plain compare, above the cap clamps to it and Mute is the floor -xlinka
public enum VoiceMode
{
    Mute,
    Whisper,
    Normal,
    Shout,
    Broadcast,
}
