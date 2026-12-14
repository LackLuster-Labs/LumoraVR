// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// HasTail gets read on the audio thread right after Process to check if removing it would cut off sound
public interface IAudioTailFilter
{
    bool HasTail { get; }
}
