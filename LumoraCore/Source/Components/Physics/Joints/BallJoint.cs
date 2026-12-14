// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// swing is how far Axis may lean from where it was connected, twist how far it may turn about itself
// 180 is free - xlinka
[ComponentCategory("Physics/Joints")]
public class BallJoint : PhysicsJoint
{
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> SwingLimit;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> TwistLimit;

    public BallJoint()
    {
        SwingLimit = new Sync<float>(this, 180f);
        TwistLimit = new Sync<float>(this, 180f);
    }
}
