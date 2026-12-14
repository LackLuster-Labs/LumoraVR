// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// a positioned sound on real speakers, constant power between the two either side of its direction, floor only since
// nothing here has a ceiling. above or below spreads over every speaker, straight overhead its all of them equally.
// no far ear floor and no behind dimming like the stereo law, theres speakers back there -xlinka
internal static class SurroundPanner
{
    // degrees, a stereo source is two points this far either side of its direction, the width of a stereo pair
    public const float PairHalfWidth = 30f;

    // a mono point carries the power of both channels of a stereo device, so mono and stereo sounds stay level
    public const float MonoWeight = 1.4142135f;

    // adds the gains of one point into one column of a speakers x columns matrix
    public static void AddPoint(AudioSpeakerLayout bus, float azimuth, float directness, float weight, Span<float> matrix, int column, int columns)
    {
        var ring = bus.Ring;
        int count = ring.Length;
        if (count == 0 || !(weight > 0f))
            return;

        float direct = directness > 0f ? (directness < 1f ? directness * directness : 1f) : 0f;
        float spread = (1f - direct) / count;

        Span<float> pan = stackalloc float[WideSample.MaxChannels];
        pan.Clear();
        if (count == 1)
        {
            pan[ring[0]] = 1f;
        }
        else
        {
            float at = Wrap(azimuth);
            var azimuths = bus.Azimuths;
            for (int i = 0; i < count; i++)
            {
                int a = ring[i];
                int b = ring[i + 1 == count ? 0 : i + 1];
                float from = azimuths[a];
                float to = i + 1 == count ? azimuths[b] + 360f : azimuths[b];
                float span = to - from;
                if (!(span > 0f))
                    continue;
                float offset = at - from;
                if (offset < 0f)
                    offset += 360f;
                if (offset > span)
                    continue;
                float t = offset / span * (MathF.PI * 0.5f);
                pan[a] = MathF.Cos(t);
                pan[b] += MathF.Sin(t);
                break;
            }
        }

        for (int i = 0; i < count; i++)
        {
            int c = ring[i];
            float gain = weight * MathF.Sqrt(direct * pan[c] * pan[c] + spread);
            if (float.IsFinite(gain))
                matrix[c * columns + column] += gain;
        }
    }

    // azimuth in degrees clockwise from ahead, directness 1 on the horizon and 0 straight up
    // input is in listener space, facing -z
    public static void Direction(float x, float y, float z, out float azimuth, out float directness)
    {
        float horizontal = MathF.Sqrt(x * x + z * z);
        float length = MathF.Sqrt(horizontal * horizontal + y * y);
        directness = length > 1e-6f ? horizontal / length : 1f;
        azimuth = horizontal > 1e-6f ? MathF.Atan2(x, -z) * (180f / MathF.PI) : 0f;
        if (!float.IsFinite(azimuth))
            azimuth = 0f;
        if (!float.IsFinite(directness))
            directness = 1f;
    }

    private static float Wrap(float degrees)
    {
        if (!float.IsFinite(degrees))
            return 0f;
        degrees %= 360f;
        if (degrees < -180f)
            degrees += 360f;
        else if (degrees >= 180f)
            degrees -= 360f;
        return degrees;
    }
}
