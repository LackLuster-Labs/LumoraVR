// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public struct PhosUVArray
{
    public float2[]? uv2D;

    public float3[]? uv3D;

    public float4[]? uv4D;

    public bool HasData => uv2D != null || uv3D != null || uv4D != null;
}
