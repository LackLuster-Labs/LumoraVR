// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// multiple of the mixer rate. None keeps the fold-back as its own lo-fi sound
public enum DistortionOversampling
{
    None,
    Two,
    Four,
}
