// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Scripting;

// wire mesh space. leaves the output along FromWay and enters the input along ToWay, +X when unset
// Straight runs point to point for cuts. Width scales the tube on hover, Size scales the bend for cards not at full size
public readonly record struct ScriptWireCurve(float3 From, float3 To, color FromColor, color ToColor, bool Straight = false,
    float Start = 0f, float End = 1f, bool Pulse = false, float Width = 1f, float Size = 1f, float3 FromWay = default, float3 ToWay = default);
