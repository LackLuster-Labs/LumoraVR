// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// 24 nodes per hand, Thumb_Metacarpal .. Pinky_Tip in BodyNode order
// HAND SPACE: origin wrist, +Z along extended fingers, +Y out the hand's back, +X thumb on right, pinky on left
// segment: +Z toward next joint, +Y to hand's back, thumbnail on the thumb (+X right, -X left). identity = flat
// positions optional, blending only. non-thumb metacarpals may return false, thumb metacarpal should be there -xlinka
public interface IHandPoseSource
{
    bool IsHandTracked(Chirality side);

    bool TracksMetacarpals { get; }

    bool TryGetFingerPosition(BodyNode node, out float3 handLocalPosition);

    bool TryGetFingerRotation(BodyNode node, out floatQ handLocalRotation);
}

// world element so it can sit behind a SyncRef
public interface IHandPoseSourceComponent : IHandPoseSource, IWorldElement
{
}
