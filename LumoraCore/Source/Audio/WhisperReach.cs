// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Audio;

// the one whisper range, the host cut, the speakers hold, the listeners volume and the ring all read it so whats drawn
// is whats heard. across the floor, a seated listener half a metre lower still counts as inside -xlinka
public static class WhisperReach
{
    public const float Radius = VoiceModeAudio.WhisperMaxDistance;
    public const float FadeFrom = VoiceModeAudio.WhisperMinDistance;

    // up or down this far is free, past it the height counts like distance. a floor above is well out
    public const float Rise = 0.8f;

    // the whisperers machine starts sending this much before anyone reaches the ring, the host still cuts at Radius
    public const float SendMargin = 1f;

    public static float Distance(in float3 speaker, in float3 listener)
    {
        float dx = listener.x - speaker.x;
        float dz = listener.z - speaker.z;
        float dy = System.MathF.Abs(listener.y - speaker.y) - Rise;
        if (dy < 0f)
            dy = 0f;
        float distance = System.MathF.Sqrt(dx * dx + dz * dz + dy * dy);
        return float.IsNaN(distance) ? float.PositiveInfinity : distance;
    }

    public static bool Inside(in float3 speaker, in float3 listener) => Distance(speaker, listener) <= Radius;

    // volume share at a whisper distance, full to FadeFrom then down to nothing at the ring
    public static float Fade(float distance)
    {
        if (!(distance <= Radius))
            return 0f;
        if (distance <= FadeFrom)
            return 1f;
        return (Radius - distance) / (Radius - FadeFrom);
    }
}
