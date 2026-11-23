// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

public enum LaserHitClass
{
    // wins over any nearer Allow hit
    Prefer,

    Allow,

    // dropped as if the ray had missed it
    Ignore,
}

public interface ILaserPreferredTarget : IInteractionTarget
{
    // false falls back to an ordinary occluded hit, so a target can drop the request when it is not
    // currently acting as a control
    bool PreferLaserHit(InteractionLaser laser);
}

public interface ILaserHitClassifier
{
    LaserHitClass ClassifyLaserHit(InteractionLaser laser, Slot hitSlot, IInteractionTarget target);
}
