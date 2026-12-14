// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Shaders;

// include filenames are import match keys
// built-in lighting uses a fixed light without shadow or lightmap reads - xlinka
internal static class BuiltinIncludes
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HLSLSupport.cginc"] = Support,
        ["UnityShaderVariables.cginc"] = "#include \"UnityShaderUtilities.cginc\"\n",
        ["UnityShaderUtilities.cginc"] = Utilities,
        ["UnityGBuffer.cginc"] = Gbuffer,
        ["UnityInstancing.cginc"] = Instancing,
        ["UnityCG.cginc"] = Common,
        ["UnityLightingCommon.cginc"] = LightingCommon,
        ["Lighting.cginc"] = Lighting,
        ["UnityPBSLighting.cginc"] = Physical,
        ["AutoLight.cginc"] = Shadows,
        ["UnityShadowLibrary.cginc"] = Shadows,
        ["UnityStandardConfig.cginc"] = Config,
        ["UnityStandardUtils.cginc"] = Utils,
        ["UnityStandardBRDF.cginc"] = Brdf,
        ["UnityGlobalIllumination.cginc"] = "#include \"Lighting.cginc\"\n",
        ["UnityImageBasedLighting.cginc"] = "#include \"Lighting.cginc\"\n",
        ["UnityUI.cginc"] = Ui,
        ["UnityMetaPass.cginc"] = "#include \"UnityCG.cginc\"\n",
        ["UnityDeprecated.cginc"] = "#include \"UnityCG.cginc\"\n",
        ["UnitySprites.cginc"] = "#include \"UnityCG.cginc\"\n",
    };

    public static bool Has(string name) => Files.ContainsKey(Name(name));

    public static string? Find(string name) => Files.TryGetValue(Name(name), out var text) ? text : null;

    private static string Name(string include)
    {
        var n = include.Replace('\\', '/');
        int slash = n.LastIndexOf('/');
        return slash >= 0 ? n[(slash + 1)..] : n;
    }

    private const string Support = @"
#ifndef LM_SUPPORT_INCLUDED
#define LM_SUPPORT_INCLUDED
#define UNITY_BRANCH
#define UNITY_FLATTEN
#define UNITY_UNROLL
#define UNITY_UNROLLX(n)
#define UNITY_LOOP
#define UNITY_FASTOPT
#define UNITY_INITIALIZE_OUTPUT(type, name) name = (type)0;
#define UNITY_VPOS_TYPE float4
#define UNITY_POSITION(pos) float4 pos : SV_POSITION
#define UNITY_DECLARE_TEX2D(tex) sampler2D tex
#define UNITY_DECLARE_TEX2D_NOSAMPLER(tex) sampler2D tex
#define UNITY_DECLARE_TEX2D_FLOAT(tex) sampler2D tex
#define UNITY_DECLARE_TEX2D_HALF(tex) sampler2D tex
#define UNITY_DECLARE_TEX2D_NOSAMPLER_FLOAT(tex) sampler2D tex
#define UNITY_DECLARE_TEX2D_NOSAMPLER_HALF(tex) sampler2D tex
#define UNITY_DECLARE_TEXCUBE(tex) samplerCUBE tex
#define UNITY_DECLARE_TEXCUBE_NOSAMPLER(tex) samplerCUBE tex
#define UNITY_DECLARE_TEX3D(tex) sampler3D tex
#define UNITY_DECLARE_TEX3D_NOSAMPLER(tex) sampler3D tex
#define UNITY_DECLARE_TEX3D_FLOAT(tex) sampler3D tex
#define UNITY_DECLARE_TEX3D_HALF(tex) sampler3D tex
#define UNITY_SAMPLE_TEX2D(tex, coord) tex2D(tex, coord)
#define UNITY_SAMPLE_TEX2D_SAMPLER(tex, samplertex, coord) tex2D(tex, coord)
#define UNITY_SAMPLE_TEX2D_LOD(tex, coord, lod) tex2Dlod(tex, float4(coord, 0, lod))
#define UNITY_SAMPLE_TEX2D_SAMPLER_LOD(tex, samplertex, coord, lod) tex2Dlod(tex, float4(coord, 0, lod))
#define UNITY_SAMPLE_TEXCUBE(tex, coord) texCUBE(tex, coord)
#define UNITY_SAMPLE_TEXCUBE_LOD(tex, coord, lod) texCUBElod(tex, float4(coord, lod))
#define UNITY_SAMPLE_TEXCUBE_SAMPLER(tex, samplertex, coord) texCUBE(tex, coord)
#define UNITY_SAMPLE_TEXCUBE_SAMPLER_LOD(tex, samplertex, coord, lod) texCUBElod(tex, float4(coord, lod))
#define UNITY_SAMPLE_TEX3D(tex, coord) tex3D(tex, coord)
#define UNITY_SAMPLE_TEX3D_LOD(tex, coord, lod) tex3Dlod(tex, float4(coord, lod))
#define UNITY_SAMPLE_TEX3D_SAMPLER(tex, samplertex, coord) tex3D(tex, coord)
#define UNITY_SAMPLE_TEX3D_SAMPLER_LOD(tex, samplertex, coord, lod) tex3Dlod(tex, float4(coord, lod))
#define UNITY_PASS_TEX2D(tex) tex
#define UNITY_PASS_TEXCUBE(tex) tex
#define UNITY_PASS_TEX3D(tex) tex
#define UNITY_ARGS_TEX2D(tex) sampler2D tex
#define UNITY_ARGS_TEXCUBE(tex) samplerCUBE tex
#define UNITY_ARGS_TEX3D(tex) sampler3D tex
#define SAMPLE_DEPTH_TEXTURE(tex, uv) (tex2D(tex, uv).r)
#define SAMPLE_DEPTH_TEXTURE_PROJ(tex, uv) (tex2Dproj(tex, uv).r)
#define SAMPLE_DEPTH_TEXTURE_LOD(tex, uv) (tex2Dlod(tex, uv).r)
#define SAMPLE_RAW_DEPTH_TEXTURE(tex, uv) (tex2D(tex, uv))
#define SAMPLE_RAW_DEPTH_TEXTURE_PROJ(tex, uv) (tex2Dproj(tex, uv))
#define SAMPLE_RAW_DEPTH_TEXTURE_LOD(tex, uv) (tex2Dlod(tex, uv))
#define UNITY_SAMPLE_DEPTH(value) (value).r
#define UNITY_DECLARE_DEPTH_TEXTURE(tex) sampler2D tex
#define UNITY_DECLARE_SCREENSPACE_TEXTURE(tex) sampler2D tex
#define UNITY_DECLARE_SCREENSPACE_SHADOWMAP(tex) sampler2D tex
#define UNITY_SAMPLE_SCREENSPACE_TEXTURE(tex, uv) tex2D(tex, uv)
#define UNITY_SAMPLE_SCREEN_SHADOW(tex, uv) 1.0
#define UNITY_DECLARE_SHADOWMAP(tex) sampler2D tex
#define UNITY_SAMPLE_SHADOW(tex, coord) 1.0
#define UNITY_SAMPLE_SHADOW_PROJ(tex, coord) 1.0
#define UNITY_PROJ_COORD(a) a
#define UNITY_ATTEN_CHANNEL r
#define UNITY_NEAR_CLIP_VALUE (1.0)
#define UNITY_RAW_FAR_CLIP_VALUE (0.0)
#define CBUFFER_START(name)
#define CBUFFER_END
#define UNITY_APPLY_DITHER_CROSSFADE(vpos)
#define UNITY_DITHER_CROSSFADE_COORDS
#define UNITY_DITHER_CROSSFADE_COORDS_IDX(idx)
#define UNITY_TRANSFER_DITHER_CROSSFADE(o, v)
#define UNITY_TRANSFER_DITHER_CROSSFADE_HPOS(o, hpos)
uint GetRenderTargetSampleCount() { return 1u; }
#define UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(idx)
#endif
";

    private const string Instancing = @"
#ifndef LM_INSTANCING_INCLUDED
#define LM_INSTANCING_INCLUDED
#define UNITY_VERTEX_INPUT_INSTANCE_ID
#define UNITY_VERTEX_OUTPUT_STEREO
#define DEFAULT_UNITY_VERTEX_OUTPUT_STEREO
#define UNITY_SETUP_INSTANCE_ID(v)
#define UNITY_TRANSFER_INSTANCE_ID(v, o)
#define UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o)
#define UNITY_TRANSFER_VERTEX_OUTPUT_STEREO(i, o)
#define UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i)
#define UNITY_INITIALIZE_STEREO_EYE_INDEX_FROM_VERTEX_OUTPUT(i)
#define UNITY_INSTANCING_BUFFER_START(name)
#define UNITY_INSTANCING_BUFFER_END(name)
#define UNITY_INSTANCING_CBUFFER_START(name)
#define UNITY_INSTANCING_CBUFFER_END
#define UNITY_DEFINE_INSTANCED_PROP(type, name) type name;
#define UNITY_ACCESS_INSTANCED_PROP(arr, name) name
#define UNITY_GET_INSTANCE_ID(v) 0
#endif
";

    private const string Common = @"
#ifndef LM_COMMON_INCLUDED
#define LM_COMMON_INCLUDED
#include ""HLSLSupport.cginc""
#include ""UnityShaderVariables.cginc""
#include ""UnityInstancing.cginc""
#define UNITY_PI 3.14159265359
#define UNITY_TWO_PI 6.28318530718
#define UNITY_FOUR_PI 12.56637061436
#define UNITY_INV_PI 0.31830988618
#define UNITY_INV_TWO_PI 0.15915494309
#define UNITY_INV_FOUR_PI 0.07957747155
#define UNITY_HALF_PI 1.57079632679
#define UNITY_INV_HALF_PI 0.636619772367

struct appdata_base { float4 vertex : POSITION; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; };
struct appdata_tan { float4 vertex : POSITION; float4 tangent : TANGENT; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; };
struct appdata_full { float4 vertex : POSITION; float4 tangent : TANGENT; float3 normal : NORMAL; float4 texcoord : TEXCOORD0;
    float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2; float4 texcoord3 : TEXCOORD3; fixed4 color : COLOR; };
struct appdata_img { float4 vertex : POSITION; half2 texcoord : TEXCOORD0; };
struct v2f_img { float4 pos : SV_POSITION; half2 uv : TEXCOORD0; };

#define TRANSFORM_TEX(tex, name) ((tex).xy * name##_ST.xy + name##_ST.zw)

float4 UnityWorldToClipPos(float3 pos) { return mul(UNITY_MATRIX_VP, float4(pos, 1.0)); }
float4 UnityViewToClipPos(float3 pos) { return mul(UNITY_MATRIX_P, float4(pos, 1.0)); }
float3 UnityObjectToViewPos(float3 pos) { return mul(UNITY_MATRIX_V, mul(unity_ObjectToWorld, float4(pos, 1.0))).xyz; }
float3 UnityObjectToViewPos(float4 pos) { return mul(UNITY_MATRIX_V, mul(unity_ObjectToWorld, float4(pos.xyz, 1.0))).xyz; }
float3 UnityWorldToViewPos(float3 pos) { return mul(UNITY_MATRIX_V, float4(pos, 1.0)).xyz; }
float3 UnityObjectToWorldDir(float3 dir) { return normalize(mul((float3x3)unity_ObjectToWorld, dir)); }
float3 UnityWorldToObjectDir(float3 dir) { return normalize(mul((float3x3)unity_WorldToObject, dir)); }
float3 UnityObjectToWorldNormal(float3 norm) { return normalize(mul(norm, (float3x3)unity_WorldToObject)); }
float3 UnityWorldSpaceViewDir(float3 worldPos) { return _WorldSpaceCameraPos.xyz - worldPos; }
float3 WorldSpaceViewDir(float4 localPos) { return _WorldSpaceCameraPos.xyz - mul(unity_ObjectToWorld, localPos).xyz; }
float3 ObjSpaceViewDir(float4 v) { return mul(unity_WorldToObject, float4(_WorldSpaceCameraPos.xyz, 1.0)).xyz - v.xyz; }
float3 UnityWorldSpaceLightDir(float3 worldPos) { return _WorldSpaceLightPos0.xyz - worldPos * _WorldSpaceLightPos0.w; }
float3 WorldSpaceLightDir(float4 localPos) { return _WorldSpaceLightPos0.xyz - mul(unity_ObjectToWorld, localPos).xyz * _WorldSpaceLightPos0.w; }
float3 ObjSpaceLightDir(float4 v) { return mul((float3x3)unity_WorldToObject, _WorldSpaceLightPos0.xyz); }
float4 ComputeScreenPos(float4 pos) { float4 o = pos * 0.5; o.xy = o.xy + o.w; o.zw = pos.zw; return o; }
float4 ComputeNonStereoScreenPos(float4 pos) { float4 o = pos * 0.5; o.xy = o.xy + o.w; o.zw = pos.zw; return o; }
float4 ComputeGrabScreenPos(float4 pos) { float4 o = pos * 0.5; o.xy = o.xy + o.w; o.zw = pos.zw; return o; }
#define COMPUTE_EYEDEPTH(o) o = -UnityObjectToViewPos(v.vertex).z
#define COMPUTE_DEPTH_01 -(UnityObjectToViewPos(v.vertex).z * _ProjectionParams.w)
#define COMPUTE_VIEW_NORMAL normalize(mul((float3x3)UNITY_MATRIX_IT_MV, v.normal))
float LinearEyeDepth(float z) { float4 p = mul(unity_CameraInvProjection, float4(0.0, 0.0, lerp(_lmClipFar, 1.0, z), 1.0)); return -p.z / p.w; }
float Linear01Depth(float z) { return LinearEyeDepth(z) * _ProjectionParams.w; }
half3 UnpackNormal(half4 packed) { half3 n; n.xy = packed.xy * 2.0 - 1.0; n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy))); return n; }
half3 UnpackNormalWithScale(half4 packed, float scale) { half3 n; n.xy = (packed.xy * 2.0 - 1.0) * scale; n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy))); return n; }
half3 UnpackNormalDXT5nm(half4 packed) { half3 n; n.xy = packed.xy * 2.0 - 1.0; n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy))); return n; }
half3 UnpackNormalmapRGorAG(half4 packed) { half3 n; n.xy = packed.xy * 2.0 - 1.0; n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy))); return n; }
half3 UnpackScaleNormal(half4 packed, half scale) { half3 n; n.xy = (packed.xy * 2.0 - 1.0) * scale; n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy))); return n; }
half3 BlendNormals(half3 n1, half3 n2) { return normalize(half3(n1.xy + n2.xy, n1.z * n2.z)); }
half3 GammaToLinearSpace(half3 c) { return c * (c * (c * 0.305306 + 0.682171) + 0.012523); }
half3 LinearToGammaSpace(half3 c) { c = max(c, 0.0); return max(1.055 * pow(c, 0.416667) - 0.055, 0.0); }
float GammaToLinearSpaceExact(float v) { return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4); }
float LinearToGammaSpaceExact(float v) { return v <= 0.0031308 ? v * 12.92 : 1.055 * pow(v, 0.416667) - 0.055; }
half Luminance(half3 c) { return dot(c, half3(0.2126, 0.7152, 0.0722)); }
half3 DecodeHDR(half4 data, half4 decode) { return data.rgb * decode.x; }
half3 DecodeLightmap(half4 c) { return c.rgb; }
half3 DecodeLightmapRGBM(half4 c, half4 decode) { return c.rgb; }
half3 DecodeLightmapDoubleLDR(half4 c, half4 decode) { return c.rgb; }
half3 DecodeRealtimeLightmap(half4 c) { return c.rgb; }
half3 DecodeDirectionalLightmap(half3 color, half4 dirTex, half3 normal) { return color; }
float4 EncodeFloatRGBA(float v) { float4 e = frac(float4(1.0, 255.0, 65025.0, 16581375.0) * v); e -= e.yzww * float4(1.0 / 255.0, 1.0 / 255.0, 1.0 / 255.0, 0.0); return e; }
float DecodeFloatRGBA(float4 e) { return dot(e, float4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0)); }
float2 EncodeFloatRG(float v) { float2 e = frac(float2(1.0, 255.0) * v); e.x -= e.y / 255.0; return e; }
float DecodeFloatRG(float2 e) { return dot(e, float2(1.0, 1.0 / 255.0)); }
half3 ShadeSH9(half4 normal) { return half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w); }
half3 ShadeSH3Order(half4 normal) { return half3(0.0, 0.0, 0.0); }
half3 ShadeSHPerVertex(half3 normal, half3 ambient) { return ambient; }
half3 ShadeSHPerPixel(half3 normal, half3 ambient, float3 worldPos) { return ambient + half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w); }
float3 Shade4PointLights(float4 x, float4 y, float4 z, float3 c0, float3 c1, float3 c2, float3 c3, float4 atten, float3 pos, float3 normal) { return float3(0.0, 0.0, 0.0); }
float3 ShadeVertexLights(float4 vertex, float3 normal) { return half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w); }
float3 ShadeVertexLightsFull(float4 vertex, float3 normal, int count, bool spot) { return half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w); }
float2 ParallaxOffset(half h, half height, half3 viewDir) { h = h * height - height / 2.0; float3 v = normalize(viewDir); v.z += 0.42; return h * (v.xy / v.z); }
float4 UnityPixelSnap(float4 pos) { return pos; }
float4 UnityApplyLinearShadowBias(float4 clipPos) { return clipPos; }
float4 UnityClipSpaceShadowCasterPos(float4 vertex, float3 normal) { return mul(UNITY_MATRIX_VP, mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0))); }
float4 UnityClipSpaceShadowCasterPos(float3 vertex, float3 normal) { return mul(UNITY_MATRIX_VP, mul(unity_ObjectToWorld, float4(vertex, 1.0))); }
float2 TransformViewToProjection(float2 v) { return mul((float2x2)UNITY_MATRIX_P, v); }
float3 TransformViewToProjection(float3 v) { return mul((float3x3)UNITY_MATRIX_P, v); }
float2 UnityStereoScreenSpaceUVAdjust(float2 uv, float4 st) { return uv; }
float4 UnityStereoScreenSpaceUVAdjust(float4 uv, float4 st) { return uv; }
float2 UnityStereoTransformScreenSpaceTex(float2 uv) { return uv; }
float4 UnityStereoTransformScreenSpaceTex(float4 uv) { return uv; }
bool IsGammaSpace() { return false; }
#define UNITY_Z_0_FAR_FROM_CLIPSPACE(coord) (coord)
#define UNITY_FOG_COORDS(idx)
#define UNITY_FOG_COORDS_PACKED(idx, vectype)
#define UNITY_TRANSFER_FOG(o, outpos)
#define UNITY_TRANSFER_FOG_COMBINED_WITH_TSPACE(o, outpos)
#define UNITY_TRANSFER_FOG_COMBINED_WITH_WORLD_POS(o, outpos)
#define UNITY_TRANSFER_FOG_COMBINED_WITH_EYE_VEC(o, outpos)
#define UNITY_APPLY_FOG(coord, col)
#define UNITY_APPLY_FOG_COLOR(coord, col, fogCol)
#define UNITY_EXTRACT_FOG(name)
#define UNITY_EXTRACT_FOG_FROM_TSPACE(name)
#define UNITY_EXTRACT_FOG_FROM_WORLD_POS(name)
#define UNITY_EXTRACT_FOG_FROM_EYE_VEC(name)
#define UNITY_CALC_FOG_FACTOR(coord)
#define UNITY_CALC_FOG_FACTOR_RAW(coord)
#define UNITY_FOG_LERP_COLOR(col, fogCol, fogFac) col
#define V2F_SHADOW_CASTER float4 pos : SV_POSITION
#define V2F_SHADOW_CASTER_NOPOS
#define TRANSFER_SHADOW_CASTER(o) o.pos = UnityObjectToClipPos(v.vertex);
#define TRANSFER_SHADOW_CASTER_NORMALOFFSET(o) o.pos = UnityObjectToClipPos(v.vertex);
#define TRANSFER_SHADOW_CASTER_NOPOS(o, opos) opos = UnityObjectToClipPos(v.vertex);
#define SHADOW_CASTER_FRAGMENT(i) return 0;
#define UNITY_TRANSFER_DEPTH(oo)
#define UNITY_OUTPUT_DEPTH(i) return 0
#define UNITY_OPAQUE_ALPHA(outputAlpha) outputAlpha = 1.0
#define TANGENT_SPACE_ROTATION float3 binormal = cross(normalize(v.normal), normalize(v.tangent.xyz)) * v.tangent.w; float3x3 rotation = float3x3(v.tangent.xyz, binormal, v.normal)
#endif
";

    private const string LightingCommon = @"
#ifndef LM_LIGHTING_COMMON_INCLUDED
#define LM_LIGHTING_COMMON_INCLUDED
#include ""UnityCG.cginc""
struct UnityLight { half3 color; half3 dir; half ndotl; };
struct UnityIndirect { half3 diffuse; half3 specular; };
struct UnityGI { UnityLight light; UnityIndirect indirect; };
struct UnityGIInput { UnityLight light; float3 worldPos; half3 worldViewDir; half atten; half3 ambient; float4 lightmapUV;
    float4 boxMax[2]; float4 boxMin[2]; float4 probePosition[2]; float4 probeHDR[2]; };
#endif
";

    private const string Lighting = @"
#ifndef LM_LIGHTING_INCLUDED
#define LM_LIGHTING_INCLUDED
#include ""UnityLightingCommon.cginc""
struct SurfaceOutput { fixed3 Albedo; fixed3 Normal; fixed3 Emission; half Specular; fixed Gloss; fixed Alpha; };
struct Unity_GlossyEnvironmentData { half roughness; half3 reflUVW; };
void ResetUnityGI(out UnityGI outGI)
{
    outGI.light.color = half3(0.0, 0.0, 0.0);
    outGI.light.dir = half3(0.0, 1.0, 0.0);
    outGI.light.ndotl = 0.0;
    outGI.indirect.diffuse = half3(0.0, 0.0, 0.0);
    outGI.indirect.specular = half3(0.0, 0.0, 0.0);
}
half3 UnityGI_IndirectSpecular(UnityGIInput data, half occlusion, Unity_GlossyEnvironmentData glossIn)
{
    return half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
}
half3 UnityGI_IndirectSpecular(UnityGIInput data, half occlusion, half3 normalWorld, Unity_GlossyEnvironmentData glossIn)
{
    return half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
}
UnityGI UnityGI_Base(UnityGIInput data, half occlusion, half3 normalWorld)
{
    UnityGI gi;
    gi.light = data.light;
    gi.indirect.diffuse = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
    gi.indirect.specular = half3(0.0, 0.0, 0.0);
    return gi;
}
UnityGI UnityGlobalIllumination(UnityGIInput data, half occlusion, half3 normal)
{
    UnityGI gi;
    gi.light = data.light;
    gi.indirect.diffuse = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
    gi.indirect.specular = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
    return gi;
}
UnityGI UnityGlobalIllumination(UnityGIInput data, half occlusion, half3 normal, Unity_GlossyEnvironmentData glossIn)
{
    UnityGI gi;
    gi.light = data.light;
    gi.indirect.diffuse = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
    gi.indirect.specular = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w) * occlusion;
    return gi;
}
fixed4 UnityLambertLight(SurfaceOutput s, UnityLight light)
{
    fixed diff = max(0.0, dot(s.Normal, light.dir));
    return fixed4(s.Albedo * light.color * diff, s.Alpha);
}
fixed4 LightingLambert(SurfaceOutput s, UnityGI gi)
{
    fixed4 c = UnityLambertLight(s, gi.light);
    c.rgb += s.Albedo * gi.indirect.diffuse;
    return c;
}
fixed4 LightingLambert(SurfaceOutput s, half3 lightDir, half atten)
{
    fixed diff = max(0.0, dot(s.Normal, lightDir));
    return fixed4(s.Albedo * _LightColor0.rgb * (diff * atten), s.Alpha);
}
fixed4 UnityBlinnPhongLight(SurfaceOutput s, half3 viewDir, UnityLight light)
{
    half3 h = normalize(light.dir + viewDir);
    fixed diff = max(0.0, dot(s.Normal, light.dir));
    float nh = max(0.0, dot(s.Normal, h));
    float spec = pow(nh, s.Specular * 128.0) * s.Gloss;
    return fixed4(s.Albedo * light.color * diff + light.color * spec, s.Alpha);
}
fixed4 LightingBlinnPhong(SurfaceOutput s, half3 viewDir, UnityGI gi)
{
    fixed4 c = UnityBlinnPhongLight(s, viewDir, gi.light);
    c.rgb += s.Albedo * gi.indirect.diffuse;
    return c;
}
fixed4 LightingBlinnPhong(SurfaceOutput s, half3 lightDir, half3 viewDir, half atten)
{
    half3 h = normalize(lightDir + viewDir);
    fixed diff = max(0.0, dot(s.Normal, lightDir));
    float nh = max(0.0, dot(s.Normal, h));
    float spec = pow(nh, s.Specular * 128.0) * s.Gloss;
    return fixed4((s.Albedo * _LightColor0.rgb * diff + _LightColor0.rgb * spec) * atten, s.Alpha);
}
void LightingLambert_GI(SurfaceOutput s, UnityGIInput data, inout UnityGI gi) { gi = UnityGlobalIllumination(data, 1.0, s.Normal); }
void LightingBlinnPhong_GI(SurfaceOutput s, UnityGIInput data, inout UnityGI gi) { gi = UnityGlobalIllumination(data, 1.0, s.Normal); }
Unity_GlossyEnvironmentData UnityGlossyEnvironmentSetup(half smoothness, half3 worldViewDir, half3 normal, half3 fresnel0)
{
    Unity_GlossyEnvironmentData g;
    g.roughness = 1.0 - smoothness;
    g.reflUVW = reflect(-worldViewDir, normal);
    return g;
}
half3 Unity_GlossyEnvironment(samplerCUBE tex, half4 hdr, Unity_GlossyEnvironmentData glossIn) { return texCUBE(tex, glossIn.reflUVW).rgb; }
#endif
";

    private const string Physical = @"
#ifndef LM_PHYSICAL_INCLUDED
#define LM_PHYSICAL_INCLUDED
#include ""Lighting.cginc""
#include ""UnityStandardBRDF.cginc""
struct SurfaceOutputStandard { fixed3 Albedo; float3 Normal; half3 Emission; half Metallic; half Smoothness; half Occlusion; fixed Alpha; };
struct SurfaceOutputStandardSpecular { fixed3 Albedo; fixed3 Specular; float3 Normal; half3 Emission; half Smoothness; half Occlusion; fixed Alpha; };
half4 LightingStandard(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
{
    half3 specColor = lerp(half3(0.04, 0.04, 0.04), s.Albedo, s.Metallic);
    half3 diffColor = s.Albedo * (1.0 - s.Metallic);
    return half4(ShadeFixedLight(diffColor, specColor, s.Smoothness, s.Normal, viewDir, gi), s.Alpha);
}
half4 LightingStandardSpecular(SurfaceOutputStandardSpecular s, float3 viewDir, UnityGI gi)
{
    return half4(ShadeFixedLight(s.Albedo, s.Specular, s.Smoothness, s.Normal, viewDir, gi), s.Alpha);
}
void LightingStandard_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi) { gi = UnityGlobalIllumination(data, s.Occlusion, s.Normal); }
void LightingStandardSpecular_GI(SurfaceOutputStandardSpecular s, UnityGIInput data, inout UnityGI gi) { gi = UnityGlobalIllumination(data, s.Occlusion, s.Normal); }
#endif
";

    private const string Shadows = @"
#ifndef LM_SHADOWS_INCLUDED
#define LM_SHADOWS_INCLUDED
#include ""UnityCG.cginc""
#define SHADOW_COORDS(idx)
#define UNITY_SHADOW_COORDS(idx)
#define TRANSFER_SHADOW(a)
#define UNITY_TRANSFER_SHADOW(a, coord)
#define SHADOW_ATTENUATION(a) 1.0
#define UNITY_SHADOW_ATTENUATION(input, worldPos) 1.0
#define LIGHTING_COORDS(idx1, idx2)
#define UNITY_LIGHTING_COORDS(idx1, idx2)
#define DECLARE_LIGHT_COORDS(idx)
#define COMPUTE_LIGHT_COORDS(a)
#define TRANSFER_VERTEX_TO_FRAGMENT(a)
#define UNITY_TRANSFER_LIGHTING(a, coord)
#define LIGHT_ATTENUATION(a) 1.0
#define UNITY_LIGHT_ATTENUATION(destName, input, worldPos) float destName = 1.0;
half UnitySampleShadowmap(float4 shadowCoord) { return 1.0; }
float UnityComputeShadowFadeDistance(float3 wpos, float z) { return 0.0; }
half UnityComputeShadowFade(float fadeDist) { return 0.0; }
half UnityMixRealtimeAndBakedShadows(half realtime, half baked, half fade) { return realtime; }
#endif
";

    private const string Config = @"
#ifndef LM_CONFIG_INCLUDED
#define LM_CONFIG_INCLUDED
#define UNITY_SPECCUBE_BOX_PROJECTION 0
#define UNITY_SPECCUBE_BLENDING 0
#define UNITY_ENABLE_DETAIL_NORMALMAP 0
#define UNITY_SETUP_BRDF_INPUT MetallicSetup
#define UNITY_REQUIRE_FRAG_WORLDPOS 1
#define UNITY_PACK_WORLDPOS_WITH_TANGENT 0
#define UNITY_SPECCUBE_LOD_STEPS 6
#endif
";

    private const string Utils = @"
#ifndef LM_UTILS_INCLUDED
#define LM_UTILS_INCLUDED
#include ""UnityCG.cginc""
#include ""UnityStandardConfig.cginc""
half SpecularStrength(half3 specular) { return max(max(specular.r, specular.g), specular.b); }
half3 EnergyConservationBetweenDiffuseAndSpecular(half3 albedo, half3 specColor, out half oneMinusReflectivity)
{
    oneMinusReflectivity = 1.0 - max(max(specColor.r, specColor.g), specColor.b);
    return albedo * oneMinusReflectivity;
}
half OneMinusReflectivityFromMetallic(half metallic) { return 0.96 - metallic * 0.96; }
half3 DiffuseAndSpecularFromMetallic(half3 albedo, half metallic, out half3 specColor, out half oneMinusReflectivity)
{
    specColor = lerp(half3(0.04, 0.04, 0.04), albedo, metallic);
    oneMinusReflectivity = 0.96 - metallic * 0.96;
    return albedo * oneMinusReflectivity;
}
half3 PreMultiplyAlpha(half3 diffColor, half alpha, half oneMinusReflectivity, out half outModifiedAlpha)
{
    outModifiedAlpha = alpha;
    return diffColor;
}
half3 LerpWhiteTo(half3 b, half t) { return (1.0 - t) + b * t; }
half LerpOneTo(half b, half t) { return (1.0 - t) + b * t; }
float3 BoxProjectedCubemapDirection(float3 worldRefl, float3 worldPos, float4 cubemapCenter, float4 boxMin, float4 boxMax) { return worldRefl; }
#endif
";

    private const string Brdf = @"
#ifndef LM_BRDF_INCLUDED
#define LM_BRDF_INCLUDED
#include ""UnityStandardUtils.cginc""
#include ""UnityLightingCommon.cginc""
half3 Unity_SafeNormalize(half3 v) { return v * rsqrt(max(0.001, dot(v, v))); }
half DotClamped(half3 a, half3 b) { return saturate(dot(a, b)); }
half LambertTerm(half3 normal, half3 lightDir) { return saturate(dot(normal, lightDir)); }
half BlinnTerm(half3 normal, half3 halfDir) { return saturate(dot(normal, halfDir)); }
half Pow4(half x) { return x * x * x * x; }
half Pow5(half x) { return x * x * x * x * x; }
half3 FresnelTerm(half3 F0, half cosA) { return F0 + (1.0 - F0) * Pow5(1.0 - cosA); }
half3 FresnelLerp(half3 F0, half3 F90, half cosA) { return lerp(F0, F90, Pow5(1.0 - cosA)); }
half SmoothnessToPerceptualRoughness(half smoothness) { return 1.0 - smoothness; }
half PerceptualRoughnessToRoughness(half perceptualRoughness) { return perceptualRoughness * perceptualRoughness; }
half SmoothnessToRoughness(half smoothness) { return (1.0 - smoothness) * (1.0 - smoothness); }
half GGXTerm(half NdotH, half roughness)
{
    half a2 = roughness * roughness;
    half d = (NdotH * a2 - NdotH) * NdotH + 1.0;
    return UNITY_INV_PI * a2 / (d * d + 1e-7);
}
half SmithJointGGXVisibilityTerm(half NdotL, half NdotV, half roughness)
{
    half a = roughness;
    half lambdaV = NdotL * (NdotV * (1.0 - a) + a);
    half lambdaL = NdotV * (NdotL * (1.0 - a) + a);
    return 0.5 / (lambdaV + lambdaL + 1e-5);
}
half DisneyDiffuse(half NdotV, half NdotL, half LdotH, half perceptualRoughness) { return 1.0; }
half3 ShadeFixedLight(half3 diffColor, half3 specColor, half smoothness, float3 normal, float3 viewDir, UnityGI gi)
{
    float3 n = normalize(normal);
    float3 v = normalize(viewDir);
    float3 h = normalize(gi.light.dir + v);
    half nl = saturate(dot(n, gi.light.dir));
    half nv = saturate(dot(n, v));
    half nh = saturate(dot(n, h));
    half lh = saturate(dot(gi.light.dir, h));
    half roughness = max(0.002, (1.0 - smoothness) * (1.0 - smoothness));
    half spec = GGXTerm(nh, roughness) * SmithJointGGXVisibilityTerm(nl, nv, roughness) * UNITY_PI;
    half3 direct = (diffColor + FresnelTerm(specColor, lh) * spec) * gi.light.color * nl;
    return direct + diffColor * gi.indirect.diffuse + gi.indirect.specular * specColor;
}
half4 BRDF1_Unity_PBS(half3 diffColor, half3 specColor, half oneMinusReflectivity, half smoothness, float3 normal, float3 viewDir, UnityLight light, UnityIndirect gi)
{
    UnityGI g;
    g.light = light;
    g.indirect = gi;
    return half4(ShadeFixedLight(diffColor, specColor, smoothness, normal, viewDir, g), 1.0);
}
#define BRDF2_Unity_PBS BRDF1_Unity_PBS
#define BRDF3_Unity_PBS BRDF1_Unity_PBS
#define UNITY_BRDF_PBS BRDF1_Unity_PBS
#endif
";

    private const string Utilities = @"
#ifndef LM_UTILITIES_INCLUDED
#define LM_UTILITIES_INCLUDED
#include ""HLSLSupport.cginc""
float4 UnityObjectToClipPos(float3 pos) { return mul(UNITY_MATRIX_VP, mul(unity_ObjectToWorld, float4(pos, 1.0))); }
float4 UnityObjectToClipPos(float4 pos) { return mul(UNITY_MATRIX_VP, mul(unity_ObjectToWorld, float4(pos.xyz, 1.0))); }
#endif
";

    private const string Gbuffer = @"
#ifndef LM_GBUFFER_INCLUDED
#define LM_GBUFFER_INCLUDED
struct UnityStandardData { half3 diffuseColor; half occlusion; half3 specularColor; half smoothness; float3 normalWorld; };
#endif
";

    private const string Ui = @"
#ifndef LM_UI_INCLUDED
#define LM_UI_INCLUDED
#include ""UnityCG.cginc""
half3 UIGammaToLinear(half3 value) { return value * (value * (value * 0.305306 + 0.682171) + 0.012523); }
float UnityGet2DClipping(float2 position, float4 clipRect)
{
    float2 inside = step(clipRect.xy, position.xy) * step(position.xy, clipRect.zw);
    return inside.x * inside.y;
}
#endif
";
}
