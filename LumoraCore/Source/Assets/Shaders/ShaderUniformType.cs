// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public enum ShaderUniformType
{
    Float,
    Vec2,
    Vec3,
    Vec4,
    Int,
    Bool,
    Texture2D,
    TextureCube,
    // added at the end so saved numbers keep meaning the same type. int and bool vectors sit in the float4 lanes
    // like Int and Bool do, Mat2 fills all four lanes, Mat3 and Mat4 keep their columns in Elements - xlinka
    Int2,
    Int3,
    Int4,
    UInt,
    UInt2,
    UInt3,
    UInt4,
    Bool2,
    Bool3,
    Bool4,
    Mat2,
    Mat3,
    Mat4
}
