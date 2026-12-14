// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Assets.Animation;

namespace Lumora.Core.Components;

public interface IClipTrackAdapter
{
    CurveTrackInfo Describe(AnimationTrack track);

    List<CurveKeyRow> Read(AnimationTrack track);

    // new track with the template's node, property and family, and these keys
    AnimationTrack Build(AnimationTrack template, IReadOnlyList<CurveKeyRow> rows);

    ICurveSampler Sampler(AnimationTrack track);
}
