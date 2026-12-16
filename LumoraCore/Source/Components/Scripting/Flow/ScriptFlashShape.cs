// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Scripting;

// a lit card, or a lit port when Port is set and Size.x is its radius. in the mesh's space, metres
// Level 0..1 is how bright it still is, Band the solid edge and Glow the soft one round it
public readonly record struct ScriptFlashShape(float3 Center, floatQ Rotation, float2 Size, float CornerRadius, float Band, float Glow, color Tint,
    float Level, float Fill, bool Port);
