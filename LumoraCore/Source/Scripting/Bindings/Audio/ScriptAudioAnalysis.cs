// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Scripting;

internal static class ScriptAudioAnalysis
{
    public const int MaxSamples = 65536;

    // 0 gives -infinity, sign of the amplitude is ignored
    public static float Decibels(float amplitude) => 20f * MathF.Log10(MathF.Abs(amplitude));

    // A4 at tuning Hz is note 69, cents run -50..+50 around the note
    // hz that isn't a positive number gives note -1 and 0 cents
    public static int NearestNote(float hz, float tuning, out float cents)
    {
        cents = 0f;
        if (!(hz > 0f) || !float.IsFinite(hz) || !(tuning > 0f) || !float.IsFinite(tuning))
            return -1;
        double exact = 69.0 + 12.0 * System.Math.Log2((double)hz / tuning);
        double note = System.Math.Floor(exact + 0.5);
        cents = (float)((exact - note) * 100.0);
        return note > int.MaxValue || note < int.MinValue ? -1 : (int)note;
    }
}
