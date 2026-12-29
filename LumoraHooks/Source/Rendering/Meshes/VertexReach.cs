// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Godot;

namespace Lumora.Godot.Helpers;

// Expand cull bounds by shader vertex displacement; Godot only knows the undisplaced mesh bounds. - xlinka
internal static class VertexReach
{
    public enum Kind : byte
    {
        None,
        Displace,
        DistanceLerp,
        DepthProjection,
        Fur,
        Outline,
        Unknown,
    }

    // any vertex mover with no number of its own gets half the meshs longest side, a tree sways a lot less than that
    public const float UnknownShare = 0.5f;
    private const float KnownSlack = 1.25f;
    private const float OutlineReach = 0.1f;

    private static readonly Regex Comments = new(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Writes = new(@"\b(VERTEX|POSITION)\s*([-+*/]?=)(?!=)|\bPOI_VERTEX_", RegexOptions.Compiled);

    public static Kind Classify(string? code)
    {
        if (string.IsNullOrEmpty(code))
            return Kind.None;
        if (code.Contains("PBS_Displace.gdshaderinc", StringComparison.Ordinal))
            return Kind.Displace;
        if (code.Contains("PBS_DistanceLerp", StringComparison.Ordinal))
            return Kind.DistanceLerp;
        if (code.Contains("DepthProjection_Core.gdshaderinc", StringComparison.Ordinal))
            return Kind.DepthProjection;
        if (code.Contains("Fur_Core.gdshaderinc", StringComparison.Ordinal))
            return Kind.Fur;
        var bare = Comments.Replace(code, " ");
        if (!Writes.IsMatch(bare))
            return Kind.None;
        return bare.Contains("outline_width", StringComparison.Ordinal) ? Kind.Outline : Kind.Unknown;
    }

    // mesh units. reach is what the materials own numbers say, longest is the meshs longest side
    public static float Margin(Kind kind, float reach, float longest)
    {
        if (kind == Kind.None)
            return 0f;
        float known = kind == Kind.Outline ? OutlineReach : MathF.Abs(reach) * KnownSlack;
        float size = kind == Kind.Outline ? 0f : UnknownShare * MathF.Max(0f, longest);
        float margin = MathF.Max(known, size);
        return float.IsFinite(margin) ? margin : 0f;
    }

    private sealed class Seen
    {
        public Kind Kind;
    }

    private static readonly ConditionalWeakTable<Shader, Seen> Shaders = new();

    // own class so Classify and Margin never touch the engine
    private static class Names
    {
        public static readonly StringName DisplaceMagnitude = "vertex_displace_magnitude";
        public static readonly StringName DisplaceBias = "vertex_displace_bias";
        public static readonly StringName LerpFrom = "displace_magnitude_from";
        public static readonly StringName LerpTo = "displace_magnitude_to";
        public static readonly StringName LerpDirection = "override_displacement_direction";
        public static readonly StringName DepthFrom = "depth_from";
        public static readonly StringName DepthTo = "depth_to";
        public static readonly StringName FieldOfView = "field_of_view";
        public static readonly StringName FurLength = "fur_length";
    }

    // waiting = a shader material with no shader yet, worth looking again once it lands
    public static Kind Of(Material? material, out float reach, out bool waiting)
    {
        reach = 0f;
        waiting = false;
        if (material is not ShaderMaterial shaderMaterial)
            return Kind.None;
        var shader = shaderMaterial.Shader;
        if (shader == null)
        {
            waiting = true;
            return Kind.None;
        }
        var seen = Shaders.GetValue(shader, s => new Seen { Kind = Classify(s.Code) });
        switch (seen.Kind)
        {
            case Kind.Displace:
                reach = MathF.Abs(Param(shaderMaterial, Names.DisplaceMagnitude, 1f)) + MathF.Abs(Param(shaderMaterial, Names.DisplaceBias, 0f));
                break;
            case Kind.DistanceLerp:
                {
                    float lean = MathF.Max(1f, Vector(shaderMaterial, Names.LerpDirection).Length());
                    reach = MathF.Max(MathF.Abs(Param(shaderMaterial, Names.LerpFrom, 0f)), MathF.Abs(Param(shaderMaterial, Names.LerpTo, 0.25f))) * lean;
                    break;
                }
            case Kind.DepthProjection:
                {
                    var fov = shaderMaterial.GetShaderParameter(Names.FieldOfView);
                    var angles = fov.VariantType == Variant.Type.Vector2 ? fov.AsVector2() : new Vector2(1.0471976f, 0.5890486f);
                    float spread = 1f + MathF.Max(MathF.Abs(MathF.Tan(angles.X)), MathF.Abs(MathF.Tan(angles.Y)));
                    reach = MathF.Max(MathF.Abs(Param(shaderMaterial, Names.DepthFrom, 0f)), MathF.Abs(Param(shaderMaterial, Names.DepthTo, 1f))) * spread;
                    break;
                }
            case Kind.Fur:
                // shells go out by the length and the push bends them about as far again
                reach = 2f * MathF.Abs(Param(shaderMaterial, Names.FurLength, 0.05f));
                break;
        }
        if (!float.IsFinite(reach))
            reach = 0f;
        return seen.Kind;
    }

    private static float Param(ShaderMaterial material, StringName name, float fallback)
    {
        var value = material.GetShaderParameter(name);
        return value.VariantType switch
        {
            Variant.Type.Float => value.AsSingle(),
            Variant.Type.Int => value.AsInt32(),
            _ => fallback,
        };
    }

    private static Vector3 Vector(ShaderMaterial material, StringName name)
    {
        var value = material.GetShaderParameter(name);
        return value.VariantType == Variant.Type.Vector3 ? value.AsVector3() : Vector3.Zero;
    }
}
