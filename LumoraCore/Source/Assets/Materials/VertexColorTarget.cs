// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// Reflectance = metallic and smoothness in the metallic workflow from colour average and alpha, specular colour in
// the specular one
public enum VertexColorTarget
{
    None,
    Albedo,
    Emissive,
    Reflectance
}
