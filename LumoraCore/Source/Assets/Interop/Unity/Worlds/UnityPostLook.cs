// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a settled colour grade as four things: exposure, a curve, a table and how much of the table. the table takes and
// gives display encoded colour, texel i at i/(n-1), or at (i + 0.5)/n when baked cell centred
// Approximate = the profile graded before its curve in log space and this table applies after it, close not exact.
// Unread = grading settings the table leaves out, TableUri = where the table was stored for the world
internal sealed class UnityPostLook
{
    public bool FullRange;
    public float ExposureEV;
    public UnityPostCurve Curve;
    public float ToeStrength, ToeLength, ShoulderStrength, ShoulderLength, ShoulderAngle, CurveGamma = 1f;
    public VolumeTexels? Table;
    public bool CellCentred;
    public float Contribution = 1f;
    public bool Approximate;
    public readonly List<string> Unread = new();
    public Uri? TableUri;
}
