// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Shaders;

// F. expressions read per-stage frame values and remaining entries are constants - xlinka
internal sealed class HlslBuiltinValue
{
    public string Name = "";
    public HlslType Type = HlslType.Unknown;
    public string Expr = "";
    public string? Note;
    // a sampler that has nothing to read here, every fetch from it gives this
    public string? StandIn;
    public string? FrameTextureHint;

    private static readonly Regex FrameMember = new(@"\bF\.(\w+)", RegexOptions.Compiled);

    public IEnumerable<string> Members()
    {
        foreach (Match m in FrameMember.Matches(Expr))
            yield return m.Groups[1].Value;
    }

    // the frame struct, member name -> type and how each stage fills it
    public static readonly (string Name, string Type, string Vertex, string Fragment)[] Frame =
    {
        ("model", "mat4", "MODEL_MATRIX", "MODEL_MATRIX"),
        ("view", "mat4", "VIEW_MATRIX", "VIEW_MATRIX"),
        ("proj", "mat4", "PROJECTION_MATRIX", "PROJECTION_MATRIX"),
        ("inv_view", "mat4", "INV_VIEW_MATRIX", "INV_VIEW_MATRIX"),
        ("inv_proj", "mat4", "INV_PROJECTION_MATRIX", "INV_PROJECTION_MATRIX"),
        ("near", "float", NearPlane, NearPlane),
        ("far", "float", FarPlane, FarPlane),
        ("clip_far", "float", "CLIP_SPACE_FAR", "CLIP_SPACE_FAR"),
        ("cam", "vec3", "CAMERA_POSITION_WORLD", "CAMERA_POSITION_WORLD"),
        ("time", "float", "TIME", "TIME"),
        ("viewport", "vec2", "VIEWPORT_SIZE", "VIEWPORT_SIZE"),
        ("frag", "vec4", "vec4(0.0)", "FRAGCOORD"),
        ("front", "bool", "true", "FRONT_FACING"),
        ("eye", "int", "int(VIEW_INDEX)", "int(VIEW_INDEX)"),
        ("sign", "float", "(determinant(mat3(MODEL_MATRIX)) < 0.0 ? -1.0 : 1.0)", "(determinant(mat3(MODEL_MATRIX)) < 0.0 ? -1.0 : 1.0)"),
        ("wn", "vec3", "normalize(mat3(MODEL_MATRIX) * NORMAL)", "normalize(mat3(INV_VIEW_MATRIX) * NORMAL)"),
        ("wt", "vec3", "(mat3(MODEL_MATRIX) * TANGENT)", "(mat3(INV_VIEW_MATRIX) * TANGENT)"),
        ("wb", "vec3", "(mat3(MODEL_MATRIX) * BINORMAL)", "(mat3(INV_VIEW_MATRIX) * BINORMAL)"),
        ("wpos", "vec3", "(MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz", "(INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz"),
        ("kill", "bool", "false", "false"),
    };

    private const string NearPlane = "abs(INV_PROJECTION_MATRIX[3].z + INV_PROJECTION_MATRIX[2].z) / max(abs(INV_PROJECTION_MATRIX[3].w + INV_PROJECTION_MATRIX[2].w), 0.00000001)";
    private const string FarPlane = "abs(INV_PROJECTION_MATRIX[3].z + INV_PROJECTION_MATRIX[2].z * CLIP_SPACE_FAR) / max(abs(INV_PROJECTION_MATRIX[3].w + INV_PROJECTION_MATRIX[2].w * CLIP_SPACE_FAR), 0.00000001)";

    // the fixed light a lit shader reads, soft white from high up
    public const string LightDirection = "vec3(0.3626, 0.8806, 0.3049)";
    public const string LightColor = "vec4(1.0, 0.97, 0.92, 1.0)";
    public const string Ambient = "vec3(0.32, 0.34, 0.37)";

    private static readonly Dictionary<string, HlslBuiltinValue> Table = Build();

    public static HlslBuiltinValue? Find(string name) => Table.TryGetValue(name, out var v) ? v : null;

    private static Dictionary<string, HlslBuiltinValue> Build()
    {
        var t = new Dictionary<string, HlslBuiltinValue>(StringComparer.Ordinal);
        var m4 = HlslType.Matrix(4, 4);
        var v4 = HlslType.Vector(HlslScalar.Float, 4);
        var v3 = HlslType.Vector(HlslScalar.Float, 3);
        void Add(HlslType type, string expr, string? note, params string[] names)
        {
            foreach (var name in names)
                t[name] = new HlslBuiltinValue { Name = name, Type = type, Expr = expr, Note = note };
        }
        void Sampler(SamplerShape shape, string standIn, string? note, params string[] names)
        {
            foreach (var name in names)
                t[name] = new HlslBuiltinValue { Name = name, Type = HlslType.Sampler(shape), Expr = "", Note = note, StandIn = standIn };
        }
        void FrameSampler(string hint, params string[] names)
        {
            foreach (var name in names)
                t[name] = new HlslBuiltinValue { Name = name, Type = HlslType.Sampler(SamplerShape.Tex2D), FrameTextureHint = hint };
        }

        Add(m4, "F.model", null, "unity_ObjectToWorld", "UNITY_MATRIX_M");
        Add(m4, "inverse(F.model)", null, "unity_WorldToObject", "UNITY_MATRIX_I_M");
        Add(m4, "F.view", null, "UNITY_MATRIX_V", "unity_MatrixV", "unity_WorldToCamera");
        Add(m4, "F.inv_view", null, "UNITY_MATRIX_I_V", "unity_MatrixInvV", "unity_CameraToWorld");
        Add(m4, "F.proj", null, "UNITY_MATRIX_P", "glstate_matrix_projection", "unity_CameraProjection");
        Add(m4, "F.inv_proj", null, "unity_CameraInvProjection");
        Add(m4, "(F.proj * F.view)", null, "UNITY_MATRIX_VP", "unity_MatrixVP");
        Add(m4, "(F.view * F.model)", null, "UNITY_MATRIX_MV");
        Add(m4, "(F.proj * F.view * F.model)", null, "UNITY_MATRIX_MVP");
        Add(m4, "transpose(F.view * F.model)", null, "UNITY_MATRIX_T_MV");
        Add(m4, "transpose(inverse(F.view * F.model))", null, "UNITY_MATRIX_IT_MV");
        Add(v4, "vec4(F.time / 20.0, F.time, F.time * 2.0, F.time * 3.0)", null, "_Time");
        Add(v4, "sin(vec4(F.time / 8.0, F.time / 4.0, F.time / 2.0, F.time))", null, "_SinTime");
        Add(v4, "cos(vec4(F.time / 8.0, F.time / 4.0, F.time / 2.0, F.time))", null, "_CosTime");
        Add(v4, "vec4(0.016667, 60.0, 0.016667, 60.0)", "frame time is read as 60 frames a second", "unity_DeltaTime");
        Add(v3, "F.cam", null, "_WorldSpaceCameraPos", "_VRChatMirrorCameraPos");
        Add(v4, "vec4(1.0, F.near, F.far, 1.0 / F.far)", null, "_ProjectionParams");
        Add(v4, "vec4(F.viewport, 1.0 + 1.0 / F.viewport)", null, "_ScreenParams");
        Add(v4, "vec4(F.far / F.near - 1.0, 1.0, 1.0 / F.near - 1.0 / F.far, 1.0 / F.far)", null, "_ZBufferParams");
        Add(v4, "vec4(2.0 / abs(F.proj[0][0]), 2.0 / abs(F.proj[1][1]), 0.0, abs(F.proj[3][3]) > 0.5 ? 1.0 : 0.0)", null, "unity_OrthoParams");
        Add(HlslType.Float, "F.clip_far", null, "_lmClipFar");
        Add(v4, "vec4(" + LightDirection + ", 0.0)", "the main light is a fixed light from above", "_WorldSpaceLightPos0");
        Add(v4, LightColor, "the main light is a fixed light from above", "_LightColor0", "_LightColor");
        Add(v4, "vec4(0.0)", "per-vertex lights are left out", "unity_4LightPosX0", "unity_4LightPosY0", "unity_4LightPosZ0", "unity_4LightAtten0");
        Add(v4, "vec4(0.36, 0.38, 0.42, 1.0)", "ambient light is a fixed colour", "unity_AmbientSky");
        Add(v4, "vec4(0.3, 0.31, 0.33, 1.0)", "ambient light is a fixed colour", "unity_AmbientEquator", "UNITY_LIGHTMODEL_AMBIENT");
        Add(v4, "vec4(0.2, 0.2, 0.21, 1.0)", "ambient light is a fixed colour", "unity_AmbientGround");
        Add(v4, "vec4(0.0, 0.0, 0.0, 0.32)", "ambient light is a fixed colour", "unity_SHAr");
        Add(v4, "vec4(0.0, 0.0, 0.0, 0.34)", "ambient light is a fixed colour", "unity_SHAg");
        Add(v4, "vec4(0.0, 0.0, 0.0, 0.37)", "ambient light is a fixed colour", "unity_SHAb");
        Add(v4, "vec4(0.0)", null, "unity_SHBr", "unity_SHBg", "unity_SHBb", "unity_SHC");
        Add(v4, "vec4(0.5, 0.5, 0.5, 1.0)", null, "unity_FogColor");
        Add(v4, "vec4(0.0)", null, "unity_FogParams");
        Add(v4, "vec4(0.04, 0.04, 0.04, 0.96)", null, "unity_ColorSpaceDielectricSpec");
        Add(v4, "vec4(0.214041, 0.214041, 0.214041, 0.5)", null, "unity_ColorSpaceGrey");
        Add(v4, "vec4(4.594794, 4.594794, 4.594794, 2.0)", null, "unity_ColorSpaceDouble");
        Add(v4, "vec4(0.039682, 0.458022, 0.006097, 1.0)", null, "unity_ColorSpaceLuminance");
        Add(v4, "vec4(0.0, 0.0, 0.0, F.sign)", null, "unity_WorldTransformParams");
        Add(v4, "vec4(1.0, 1.0, 0.0, 0.0)", null, "unity_LODFade");
        Add(HlslType.Int, "F.eye", null, "unity_StereoEyeIndex");
        Add(v4, "vec4(1.0, 1.0, 0.0, 0.0)", null, "unity_SpecCube0_HDR", "unity_SpecCube1_HDR", "unity_Lightmap_HDR", "unity_DynamicLightmap_HDR",
            "unity_LightmapST", "unity_DynamicLightmapST");
        Add(v4, "vec4(0.0)", null, "unity_SpecCube0_BoxMax", "unity_SpecCube0_BoxMin", "unity_SpecCube0_ProbePosition", "unity_SpecCube1_BoxMax",
            "unity_SpecCube1_BoxMin", "unity_SpecCube1_ProbePosition", "_LightShadowData", "unity_ShadowFadeCenterAndType", "unity_ProbeVolumeParams",
            "unity_ProbeVolumeSizeInv", "unity_ProbeVolumeMin", "_LightPositionRange");
        Add(v4, "vec4(1.0, 0.0, 0.0, 0.0)", null, "unity_OcclusionMaskSelector");
        Add(v4, "vec4(1.0)", null, "unity_ProbesOcclusion");
        Add(HlslType.Float, "0.0", null, "_VRChatMirrorMode", "_VRChatCameraMode");
        Add(v3, "F.wt", null, "_lmTangentW");
        Add(v3, "F.wb", null, "_lmBinormalW");
        Add(v3, "F.wn", null, "_lmNormalW");
        Add(v3, "normalize(F.cam - F.wpos)", null, "_lmViewDirW");

        FrameSampler("hint_depth_texture", "_CameraDepthTexture");
        FrameSampler("last_camera_depth", "_LastCameraDepthTexture");
        FrameSampler("packed_depth_normals", "_CameraDepthNormalsTexture");
        FrameSampler("hint_screen_texture", "_GrabTexture", "_CameraOpaqueTexture");
        Sampler(SamplerShape.Cube, "vec4(0.32, 0.34, 0.37, 1.0)", "reflections show a flat sky colour", "unity_SpecCube0", "unity_SpecCube1");
        Sampler(SamplerShape.Tex2D, "vec4(1.0)", "baked lightmaps are left out", "unity_Lightmap", "unity_LightmapInd", "unity_DynamicLightmap",
            "unity_DynamicDirectionality", "unity_ShadowMask");
        Sampler(SamplerShape.Tex2D, "vec4(1.0)", null, "_LightTexture0", "_LightTextureB0", "_ShadowMapTexture", "unity_NHxRoughness");
        Sampler(SamplerShape.Cube, "vec4(1.0)", null, "_ShadowMapTextureCube");
        Sampler(SamplerShape.Tex3D, "vec4(1.0)", null, "_DitherMaskLOD");
        Sampler(SamplerShape.Tex2D, "vec4(0.0)", "audio reactive input is not available, it reads silence", "_AudioTexture");
        return t;
    }
}
