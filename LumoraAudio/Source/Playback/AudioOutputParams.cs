// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

// written on the world thread through AudioOutputVoice.Update, copied by the audio thread at its next render -xlinka
public struct AudioOutputParams
{
    public float3 Position;
    public floatQ Rotation;
    // world units/s for doppler, zero if the caller doesn't track it
    public float3 Velocity;
    // 0..1, caller already folds in group and user volumes
    public float Volume;
    // higher wins at the voice limit, default 128
    public int Priority;
    public bool Spatialize;
    // 0 = plain stereo, 1 = fully positioned, in between blends the two
    public float SpatialBlend;
    public float PanningStrength;
    public float AttenuationExponent;
    public float HearingDistance;
    // not positioned inside SpatializationStartDistance, fades into positioning over SpatializationTransitionRange
    // stops a source right at the ear from hard panning
    public float SpatializationStartDistance;
    public float SpatializationTransitionRange;
    // rate multiplier, 1 = native
    public float Pitch;
    // 0 = no doppler, 1 = physical
    public float DopplerLevel;
    public AudioShape Shape;
    // true skips the listeners effect chain, for UI sounds and own voice monitor
    public bool IgnoreEffects;
    // carried channels = ChannelCount from FirstChannel, 0 = through the last, defaults carry all
    public int FirstChannel;
    public int ChannelCount;
    // where the unpositioned share plays on the speakers
    public AudioSpeakerTarget Speakers;

    public static AudioOutputParams Default => new()
    {
        Rotation = floatQ.Identity,
        Volume = 1f,
        Priority = 128,
        Spatialize = true,
        SpatialBlend = 1f,
        PanningStrength = 1f,
        AttenuationExponent = 1f,
        SpatializationStartDistance = 0.01f,
        SpatializationTransitionRange = 0.01f,
        Pitch = 1f,
        DopplerLevel = 1f,
        Shape = AudioShape.Sphere(1f, 500f, AudioRolloffCurve.LogarithmicFadeOff),
    };
}
