// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// Per-side offsets apply in joint hierarchy space.
[ComponentCategory("Users/Avatar/Hands")]
public sealed class HandPoseModifier : HandPoseProcessor
{
    public readonly SyncRef<IHandPoseSourceComponent> Source = null!;

    public readonly HandPoseOffsets LeftOffsets = new();

    public readonly HandPoseOffsets RightOffsets = new();

    protected override void UpdatePoses()
    {
        var source = Source?.Target;
        foreach (var side in HandPoseHelper.Sides)
            Data(side).Tracking = false;
        SetTracksMetacarpals(false);
        if (source == null)
            return;

        SetTracksMetacarpals(source.TracksMetacarpals);
        foreach (var side in HandPoseHelper.Sides)
        {
            if (!source.IsHandTracked(side))
                continue;
            var data = Data(side);
            if (!HandPoseHelper.Read(source, side, data.Rotations, data.Positions, out data.HasPositions))
                continue;

            var positions = data.HasPositions ? data.Positions : null;
            HandPoseHelper.ToHierarchy(positions, data.Rotations);
            (side == Chirality.Left ? LeftOffsets : RightOffsets).Apply(data.Rotations);
            HandPoseHelper.ToFlat(positions, data.Rotations);
            data.Tracking = true;
        }
    }
}
