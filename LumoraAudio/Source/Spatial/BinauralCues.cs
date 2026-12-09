// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// what a pair of ears hears of a positioned sound on top of the ear gains
// delays in samples, shadows are one-pole poles where 0 is wide open
// rear is the high shelf gain where 1 is flat - xlinka
internal struct BinauralCues
{
    public float DelayLeft;
    public float DelayRight;
    public float ShadowLeft;
    public float ShadowRight;
    public float Rear;

    public static BinauralCues None => new() { Rear = 1f };

    public readonly bool IsNone
        => DelayLeft == 0f && DelayRight == 0f && ShadowLeft == 0f && ShadowRight == 0f && Rear == 1f;
}
