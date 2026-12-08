// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// OwnEyes only counts while the override sits under the wearer, ThirdPerson while that same screen looks from outside
// the head. OtherViews is every mirror, portal and camera at once, Mirror, Camera and Portal one kind alone
public enum ViewMaterialScope
{
    OwnEyes,
    OtherViews,
    Mirror,
    Camera,
    Portal,
    [OldName("ExternalView")]
    ThirdPerson,
}
