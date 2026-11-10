// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

public readonly struct AudioShape
{
    public readonly AudioShapeKind Kind;
    public readonly float MinDistance;
    public readonly float MaxDistance;
    public readonly AudioRolloffCurve Rolloff;

    private AudioShape(AudioShapeKind kind, float minDistance, float maxDistance, AudioRolloffCurve rolloff)
    {
        Kind = kind;
        MinDistance = minDistance;
        MaxDistance = maxDistance;
        Rolloff = rolloff;
    }

    public static AudioShape Global => new(AudioShapeKind.Global, 0f, float.PositiveInfinity, AudioRolloffCurve.Logarithmic);

    public static AudioShape Sphere(float minDistance, float maxDistance, AudioRolloffCurve rolloff)
        => new(AudioShapeKind.Sphere, minDistance, maxDistance, rolloff);
}
