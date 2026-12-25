// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// how a BloomEffect's glow goes onto the picture. Screen is what every world drew with before, it eases off towards
// white. Additive lays the whole glow on top
public enum BloomBlend
{
    Screen,
    Additive,
    SoftLight,
}
