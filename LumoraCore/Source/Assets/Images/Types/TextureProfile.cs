// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// Slot = colour slots read as sRGB, data slots like metalness, occlusion and masks raw. alpha always linear
public enum TextureProfile
{
    Slot,
    Linear,
    sRGB
}
