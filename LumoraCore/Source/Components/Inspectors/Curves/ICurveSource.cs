// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public interface ICurveSource : IDisposable
{
    LocaleText Title { get; }

    bool IsAlive { get; }

    // false while a clip is still loading
    bool IsReady { get; }

    // changes whenever the keys change, from here or anywhere else
    long Version { get; }

    bool CanEdit { get; }

    LocaleText ReadOnlyReason { get; }

    IReadOnlyList<CurveTrackInfo> Tracks { get; }

    // natural time axis length, clip length or 1 for a curve over a 0..1 input
    float Duration { get; }

    // keys live on 0..1 and can't leave it
    bool FixedTimeRange { get; }

    // one frame of a clip, or a twentieth of a 0..1 curve
    float SnapStep { get; }

    List<CurveKeyRow> ReadKeys(int track);

    ICurveSampler CreateSampler(int track, IReadOnlyList<CurveKeyRow> rows);

    // mid-drag. a list writes through so all peers see the key move
    // a clip only updates the local sampled copy since every save is a new asset
    void Preview(int track, IReadOnlyList<CurveKeyRow> rows);

    void Commit(int track, IReadOnlyList<CurveKeyRow> before, IReadOnlyList<CurveKeyRow> after, LocaleText step, Action<LocaleText> report);
}
