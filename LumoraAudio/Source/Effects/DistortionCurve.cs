// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// SoftClip = tanh. HardClip squares off at full scale
// Tube = tanh pushed off centre, one side flattens first so even harmonics come out
// Foldback reflects anything past full scale back inward, again and again as drive goes up
public enum DistortionCurve
{
    SoftClip,
    HardClip,
    Tube,
    Foldback,
}
