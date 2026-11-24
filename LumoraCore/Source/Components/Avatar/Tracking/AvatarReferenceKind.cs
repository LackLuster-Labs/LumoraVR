// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

public enum AvatarReferenceKind
{
    None = 0,
    View = 1,
    LeftHandGrip = 2,
    RightHandGrip = 3,
    LeftFoot = 4,
    RightFoot = 5,
    Pelvis = 6,

    // append only, explicit values. stored by name and inserting above re-keys saved reference points so dont -xlinka
    FrontLeftPaw = 7,
    FrontRightPaw = 8,
    RearLeftPaw = 9,
    RearRightPaw = 10,

    // TOOL point = held tools root pin, past the fingertips. GRAB point = grab sphere centre, inside the palm
    // append only, explicit values. stored by name and inserting above re-keys saved reference points -xlinka
    LeftHandToolAnchor = 11,
    RightHandToolAnchor = 12,
    LeftHandGrabAnchor = 13,
    RightHandGrabAnchor = 14
}
