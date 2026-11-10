// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Audio;

// read head that moves by crossfading old tap to new, never sliding, so a delay change doesn't click or bend pitch
// one move at a time, a target that changes mid-crossfade is picked up when it's done
internal struct TapFade
{
    public int Tap;
    public int Next;
    public int Target;
    public float Fade;
    public float Increment;
    public bool Fading;

    public readonly int Longest => Math.Max(Tap, Math.Max(Next, Target));

    public readonly bool Settled => !Fading && Tap == Target;

    // control rate
    public void Begin()
    {
        if (Fading || Tap == Target)
            return;
        Next = Target;
        Fade = 0f;
        Fading = true;
    }

    public void Snap()
    {
        Tap = Target;
        Next = Target;
        Fade = 0f;
        Fading = false;
    }

    // once per sample while fading, after Fade has read and blended both taps
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance()
    {
        float t = Fade + Increment;
        if (t >= 1f)
        {
            Tap = Next;
            Fading = false;
            t = 0f;
        }
        Fade = t;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Index(int write, int tap, int size)
    {
        int read = write - tap;
        return read < 0 ? read + size : read;
    }
}
