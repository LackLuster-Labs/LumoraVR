// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop.Shaders;

internal enum HlslTypeKind
{
    Void,
    Scalar,
    Vector,
    Matrix,
    Struct,
    Sampler,
    SamplerState,
    Array,
    Unknown,
}

internal enum HlslScalar
{
    None,
    Bool,
    Int,
    UInt,
    Float,
}

internal enum SamplerShape
{
    None,
    Tex2D,
    Tex3D,
    Cube,
    Tex2DArray,
    Tex1D,
}

// rows x cols the way package programs write them, float3x4 = 3 rows of 4
internal sealed class HlslType : IEquatable<HlslType>
{
    public readonly HlslTypeKind Kind;
    public readonly HlslScalar Scalar;
    public readonly int Rows;
    public readonly int Cols;
    public readonly HlslStruct? Struct;
    public readonly SamplerShape Shape;
    public readonly HlslType? Element;
    public readonly int Length;

    private HlslType(HlslTypeKind kind, HlslScalar scalar = HlslScalar.None, int rows = 1, int cols = 1, HlslStruct? s = null,
        SamplerShape shape = SamplerShape.None, HlslType? element = null, int length = 0)
    {
        Kind = kind;
        Scalar = scalar;
        Rows = rows;
        Cols = cols;
        Struct = s;
        Shape = shape;
        Element = element;
        Length = length;
    }

    public static readonly HlslType Void = new(HlslTypeKind.Void);
    public static readonly HlslType Unknown = new(HlslTypeKind.Unknown);
    public static readonly HlslType Bool = new(HlslTypeKind.Scalar, HlslScalar.Bool);
    public static readonly HlslType Int = new(HlslTypeKind.Scalar, HlslScalar.Int);
    public static readonly HlslType UInt = new(HlslTypeKind.Scalar, HlslScalar.UInt);
    public static readonly HlslType Float = new(HlslTypeKind.Scalar, HlslScalar.Float);
    public static readonly HlslType SamplerState = new(HlslTypeKind.SamplerState);

    public static HlslType Vector(HlslScalar scalar, int n)
    {
        if (n <= 1)
            return OfScalar(scalar);
        return new HlslType(HlslTypeKind.Vector, scalar, n, 1);
    }

    public static HlslType OfScalar(HlslScalar scalar) => scalar switch
    {
        HlslScalar.Bool => Bool,
        HlslScalar.Int => Int,
        HlslScalar.UInt => UInt,
        _ => Float,
    };

    public static HlslType Matrix(int rows, int cols) => new(HlslTypeKind.Matrix, HlslScalar.Float, rows, cols);

    public static HlslType Sampler(SamplerShape shape) => new(HlslTypeKind.Sampler, HlslScalar.None, 1, 1, null, shape);

    public static HlslType OfStruct(HlslStruct s) => new(HlslTypeKind.Struct, HlslScalar.None, 1, 1, s);

    public static HlslType ArrayOf(HlslType element, int length) => new(HlslTypeKind.Array, HlslScalar.None, 1, 1, null, SamplerShape.None, element, length);

    public bool IsNumeric => Kind is HlslTypeKind.Scalar or HlslTypeKind.Vector or HlslTypeKind.Matrix;

    public bool IsScalar => Kind == HlslTypeKind.Scalar;

    public bool IsVector => Kind == HlslTypeKind.Vector;

    public bool IsMatrix => Kind == HlslTypeKind.Matrix;

    // scalars count as one-wide vectors
    public int Width => Kind switch
    {
        HlslTypeKind.Scalar => 1,
        HlslTypeKind.Vector => Rows,
        HlslTypeKind.Matrix => Rows * Cols,
        _ => 0,
    };

    public bool IsFloatBased => Scalar == HlslScalar.Float;

    public HlslType WithScalar(HlslScalar scalar) => Kind switch
    {
        HlslTypeKind.Scalar => OfScalar(scalar),
        HlslTypeKind.Vector => Vector(scalar, Rows),
        _ => this,
    };

    public HlslType WithWidth(int n) => Vector(Scalar == HlslScalar.None ? HlslScalar.Float : Scalar, n);

    public string Glsl
    {
        get
        {
            switch (Kind)
            {
                case HlslTypeKind.Void:
                    return "void";
                case HlslTypeKind.Scalar:
                    return Scalar switch { HlslScalar.Bool => "bool", HlslScalar.Int => "int", HlslScalar.UInt => "uint", _ => "float" };
                case HlslTypeKind.Vector:
                    return Scalar switch { HlslScalar.Bool => "bvec", HlslScalar.Int => "ivec", HlslScalar.UInt => "uvec", _ => "vec" } + Rows;
                case HlslTypeKind.Matrix:
                    return Rows == Cols ? "mat" + Rows : "mat" + Cols + "x" + Rows;
                case HlslTypeKind.Struct:
                    return Struct!.EmitName;
                case HlslTypeKind.Sampler:
                    return Shape switch
                    {
                        SamplerShape.Tex3D => "sampler3D",
                        SamplerShape.Cube => "samplerCube",
                        SamplerShape.Tex2DArray => "sampler2DArray",
                        _ => "sampler2D",
                    };
                case HlslTypeKind.Array:
                    return Element!.Glsl;
                default:
                    return "float";
            }
        }
    }

    public bool Equals(HlslType? other)
    {
        if (other is null)
            return false;
        if (ReferenceEquals(this, other))
            return true;
        return Kind == other.Kind && Scalar == other.Scalar && Rows == other.Rows && Cols == other.Cols && ReferenceEquals(Struct, other.Struct)
            && Shape == other.Shape && Length == other.Length && (Element == null ? other.Element == null : Element.Equals(other.Element));
    }

    public override bool Equals(object? obj) => obj is HlslType t && Equals(t);

    public override int GetHashCode() => HashCode.Combine(Kind, Scalar, Rows, Cols, Struct, Shape, Length);

    public override string ToString() => Kind == HlslTypeKind.Array ? Element + "[" + Length + "]" : Glsl;
}
