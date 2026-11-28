// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

public interface ICurveSampler
{
    // carry is the previous sample on the same channel so rotations stay continuous across the +-180 seam. NaN starts fresh
    float Sample(int channel, float time, ref float carry);

    // full key at this time, every channel sampled from the current curve
    CurveKeyRow RowAt(float time);
}
