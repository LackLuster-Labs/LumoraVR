// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

internal sealed class GroundFoot
{
    public Slot? Bone;
    public float3 LastPosition;
    public bool HasLast;
    public float Offset;
    public float Height;
    public float3 Goal;
    public bool Grounded;
    public floatQ ToNormal = floatQ.Identity;
    public floatQ Tilt = floatQ.Identity;
    public floatQ TiltOffset = floatQ.Identity;
    public floatQ Before = floatQ.Identity;
}
