// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public struct PhosBoneBinding
{
    public float4 boneIndices;  // 4 bone indices as floats, cast to int on use

    // should sum to 1.0
    public float4 boneWeights;

    public PhosBoneBinding(float4 indices, float4 weights)
    {
        boneIndices = indices;
        boneWeights = weights;
    }
}
