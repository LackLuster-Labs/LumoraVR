// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Property actions from the Properties blocks of Poiyomi Toon Two Pass and Poiyomi Toon + Lil Fur 10.0.32 (MIT, Poiyomi Labs).

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Poiyomi;

// Target is a property name or RenderQueue
public readonly record struct PoiyomiAction(string Target, float Value);

// what picking a value in Poiyomi's inspector also sets, a rendering preset setting its blend and depth properties
// generated from the Properties blocks, regenerate it dont edit it
// render_queue lands on PoiyomiMaterial.RenderQueue. render_type and the SET_TAG ones only set the material's override
// tags there, which nothing here reads, the pass picks its list from its blend, and _AlphaToCoverage2 is no property at
// all, so those were left out -xlinka
public static class PoiyomiActions
{
    public const string RenderQueue = "render_queue";

    private static readonly Dictionary<string, Dictionary<float, PoiyomiAction[]>> _table = Build();

    public static bool Has(string property) => _table.ContainsKey(property);

    // empty for a value with no actions
    public static IReadOnlyList<PoiyomiAction> For(string property, float value)
    {
        if (_table.TryGetValue(property, out var values))
        {
            foreach (var (key, actions) in values)
            {
                if (MathF.Abs(key - value) < 1e-4f)
                    return actions;
            }
        }
        return Array.Empty<PoiyomiAction>();
    }

    private static Dictionary<string, Dictionary<float, PoiyomiAction[]>> Build()
    {
        var t = new Dictionary<string, Dictionary<float, PoiyomiAction[]>>(StringComparer.Ordinal);
        void A(string property, float value, params (string Target, float Value)[] actions)
        {
            if (!t.TryGetValue(property, out var values))
                t[property] = values = new Dictionary<float, PoiyomiAction[]>();
            var list = new PoiyomiAction[actions.Length];
            for (int i = 0; i < actions.Length; i++)
                list[i] = new PoiyomiAction(actions[i].Target, actions[i].Value);
            values[value] = list;
        }
        A("_Mode", 0f, ("render_queue", 2000f), ("_AlphaForceOpaque", 1f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0f), ("_SrcBlend", 1f), ("_DstBlend", 0f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 1f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 1f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 1f), ("_OutlineDstBlend", 0f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 0f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 1f, ("render_queue", 2450f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0.5f), ("_SrcBlend", 1f), ("_DstBlend", 0f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 1f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 1f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 1f), ("_OutlineDstBlend", 0f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 9f, ("render_queue", 2460f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0.01f), ("_SrcBlend", 5f), ("_DstBlend", 10f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 5f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 1f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 5f), ("_OutlineDstBlend", 10f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 2f, ("render_queue", 3000f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0.002f), ("_SrcBlend", 5f), ("_DstBlend", 10f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 5f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 0f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 5f), ("_OutlineDstBlend", 10f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 3f, ("render_queue", 3000f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0f), ("_SrcBlend", 1f), ("_DstBlend", 10f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 1f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 0f), ("_ZTest", 4f), ("_AlphaPremultiply", 1f), ("_OutlineSrcBlend", 1f), ("_OutlineDstBlend", 10f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 4f, ("render_queue", 3000f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0f), ("_SrcBlend", 1f), ("_DstBlend", 1f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 1f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 0f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 1f), ("_OutlineDstBlend", 1f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 5f, ("render_queue", 3000f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0f), ("_SrcBlend", 4f), ("_DstBlend", 1f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 4f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 0f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 4f), ("_OutlineDstBlend", 1f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 6f, ("render_queue", 3000f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0f), ("_SrcBlend", 2f), ("_DstBlend", 0f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 2f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 0f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 2f), ("_OutlineDstBlend", 0f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_Mode", 7f, ("render_queue", 3000f), ("_AlphaForceOpaque", 0f), ("_BlendOp", 0f), ("_BlendOpAlpha", 4f), ("_Cutoff", 0f), ("_SrcBlend", 2f), ("_DstBlend", 3f), ("_SrcBlendAlpha", 1f), ("_DstBlendAlpha", 1f), ("_AddSrcBlend", 2f), ("_AddDstBlend", 1f), ("_AddSrcBlendAlpha", 0f), ("_AddDstBlendAlpha", 1f), ("_AlphaToCoverage", 0f), ("_ZWrite", 0f), ("_ZTest", 4f), ("_AlphaPremultiply", 0f), ("_OutlineSrcBlend", 2f), ("_OutlineDstBlend", 3f), ("_OutlineSrcBlendAlpha", 1f), ("_OutlineDstBlendAlpha", 1f), ("_OutlineBlendOp", 0f), ("_OutlineBlendOpAlpha", 4f));
        A("_PoiSkinPreset", 1f, ("_PoiSkinMelanin", 0f), ("_PoiSkinMelaninRedness", 0.5f), ("_PoiSkinHemoglobin", 0.05f));
        A("_PoiSkinPreset", 2f, ("_PoiSkinMelanin", 0.2f), ("_PoiSkinMelaninRedness", 0.5f), ("_PoiSkinHemoglobin", 0.05f));
        A("_PoiSkinPreset", 3f, ("_PoiSkinMelanin", 0.25f), ("_PoiSkinMelaninRedness", 0.75f), ("_PoiSkinHemoglobin", 0f));
        A("_PoiSkinPreset", 4f, ("_PoiSkinMelanin", 0.3f), ("_PoiSkinMelaninRedness", 0.5f), ("_PoiSkinHemoglobin", 0f));
        A("_PoiSkinPreset", 5f, ("_PoiSkinMelanin", 0.35f), ("_PoiSkinMelaninRedness", 0.25f), ("_PoiSkinHemoglobin", 0f));
        A("_PoiSkinPreset", 6f, ("_PoiSkinMelanin", 0.4f), ("_PoiSkinMelaninRedness", 0.75f), ("_PoiSkinHemoglobin", 0f));
        A("_PoiSkinPreset", 7f, ("_PoiSkinMelanin", 0.5f), ("_PoiSkinMelaninRedness", 0.5f), ("_PoiSkinHemoglobin", 0f));
        A("_PoiSkinPreset", 8f, ("_PoiSkinMelanin", 0.65f), ("_PoiSkinMelaninRedness", 0.5f), ("_PoiSkinHemoglobin", 0f));
        A("_PoiSkinPreset", 9f, ("_PoiSkinMelanin", 0.85f), ("_PoiSkinMelaninRedness", 0.5f), ("_PoiSkinHemoglobin", 0f));
        A("_ModeTwoPass", 0f, ("_AlphaForceOpaque2", 1f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0f), ("_SrcBlend2", 1f), ("_DstBlend2", 0f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 1f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 1f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 1f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0.5f), ("_SrcBlend2", 1f), ("_DstBlend2", 0f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 1f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 1f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 9f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0.01f), ("_SrcBlend2", 5f), ("_DstBlend2", 10f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 5f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 1f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 2f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0.002f), ("_SrcBlend2", 5f), ("_DstBlend2", 10f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 5f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 0f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 3f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0f), ("_SrcBlend2", 1f), ("_DstBlend2", 10f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 1f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 0f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 1f));
        A("_ModeTwoPass", 4f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0f), ("_SrcBlend2", 1f), ("_DstBlend2", 1f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 1f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 0f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 5f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0f), ("_SrcBlend2", 4f), ("_DstBlend2", 1f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 4f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 0f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 6f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0f), ("_SrcBlend2", 2f), ("_DstBlend2", 0f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 2f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 0f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_ModeTwoPass", 7f, ("_AlphaForceOpaque2", 0f), ("_BlendOp2", 0f), ("_BlendOpAlpha2", 4f), ("_TwoPassAlphaCutoff", 0f), ("_SrcBlend2", 2f), ("_DstBlend2", 3f), ("_SrcBlendAlpha2", 1f), ("_DstBlendAlpha2", 1f), ("_AddSrcBlend2", 2f), ("_AddDstBlend2", 1f), ("_AddSrcBlendAlpha2", 0f), ("_AddDstBlendAlpha2", 1f), ("_ZWrite2", 0f), ("_ZTest2", 4f), ("_AlphaPremultiply2", 0f));
        A("_FurRenderingMode", 0f, ("_FurSrcBlend", 1f), ("_FurDstBlend", 0f), ("_FurSrcBlendAlpha", 1f), ("_FurDstBlendAlpha", 10f), ("_FurBlendOp", 0f), ("_FurBlendOpAlpha", 0f), ("_FurSrcBlendFA", 1f), ("_FurDstBlendFA", 1f), ("_FurSrcBlendAlphaFA", 0f), ("_FurDstBlendAlphaFA", 1f), ("_FurBlendOpFA", 4f), ("_FurBlendOpAlphaFA", 4f), ("_FurZWrite", 1f), ("_FurAlphaToMask", 1f));
        A("_FurRenderingMode", 1f, ("_FurSrcBlend", 5f), ("_FurDstBlend", 10f), ("_FurSrcBlendAlpha", 1f), ("_FurDstBlendAlpha", 10f), ("_FurBlendOp", 0f), ("_FurBlendOpAlpha", 0f), ("_FurSrcBlendFA", 1f), ("_FurDstBlendFA", 1f), ("_FurSrcBlendAlphaFA", 0f), ("_FurDstBlendAlphaFA", 1f), ("_FurBlendOpFA", 4f), ("_FurBlendOpAlphaFA", 4f), ("_FurZWrite", 0f), ("_FurAlphaToMask", 0f));
        return t;
    }
}
