// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// how much room one entry of a uniform takes. a single value lives in Value (four lanes), Mat3 and Mat4 in
// Elements as float4 columns, an array in Elements one entry after another - xlinka
public static class ShaderUniformShape
{
    public static int Lanes(this ShaderUniformType type) => type switch
    {
        ShaderUniformType.Float or ShaderUniformType.Int or ShaderUniformType.UInt or ShaderUniformType.Bool => 1,
        ShaderUniformType.Vec2 or ShaderUniformType.Int2 or ShaderUniformType.UInt2 or ShaderUniformType.Bool2 => 2,
        ShaderUniformType.Vec3 or ShaderUniformType.Int3 or ShaderUniformType.UInt3 or ShaderUniformType.Bool3 => 3,
        ShaderUniformType.Vec4 or ShaderUniformType.Int4 or ShaderUniformType.UInt4 or ShaderUniformType.Bool4
            or ShaderUniformType.Mat2 => 4,
        _ => 0,
    };

    // float4 columns one Mat3 or Mat4 takes in Elements, 0 for everything that fits the lanes
    public static int Columns(this ShaderUniformType type) => type switch
    {
        ShaderUniformType.Mat3 => 3,
        ShaderUniformType.Mat4 => 4,
        _ => 0,
    };

    // rows and columns of the matrix, 0 for anything else
    public static int MatrixSize(this ShaderUniformType type) => type switch
    {
        ShaderUniformType.Mat2 => 2,
        ShaderUniformType.Mat3 => 3,
        ShaderUniformType.Mat4 => 4,
        _ => 0,
    };

    public static bool IsTexture(this ShaderUniformType type) => type is ShaderUniformType.Texture2D or ShaderUniformType.TextureCube;

    public static bool IsBool(this ShaderUniformType type)
        => type is ShaderUniformType.Bool or ShaderUniformType.Bool2 or ShaderUniformType.Bool3 or ShaderUniformType.Bool4;

    public static bool IsUnsigned(this ShaderUniformType type)
        => type is ShaderUniformType.UInt or ShaderUniformType.UInt2 or ShaderUniformType.UInt3 or ShaderUniformType.UInt4;

    public static bool IsInteger(this ShaderUniformType type)
        => type is ShaderUniformType.Int or ShaderUniformType.Int2 or ShaderUniformType.Int3 or ShaderUniformType.Int4 || type.IsUnsigned();

    // the float4 slots in Elements a uniform of this type and array size holds
    public static int ElementCount(this ShaderUniformType type, int arraySize)
    {
        if (type.IsTexture())
            return 0;
        int columns = type.Columns();
        if (arraySize <= 0)
            return columns;
        return arraySize * (columns > 0 ? columns : 1);
    }

    // texture refs in Textures, only sampler2D arrays use them
    public static int TextureCount(this ShaderUniformType type, int arraySize)
        => type == ShaderUniformType.Texture2D && arraySize > 0 ? arraySize : 0;

    // std140 rounds every array entry up to a float4, a matrix column is one too
    public static int Std140Slots(this ShaderUniformType type, int arraySize)
    {
        int perEntry = type.MatrixSize() > 0 ? type.MatrixSize() : 1;
        return perEntry * System.Math.Max(1, arraySize);
    }
}
