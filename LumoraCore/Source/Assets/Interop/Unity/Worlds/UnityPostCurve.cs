// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Unity;

// ordinals match the profile's stored tonemapper values
internal enum UnityPostCurve
{
    None = 0,
    Neutral = 1,
    Aces = 2,
    Custom = 3,
}
