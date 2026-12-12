// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Poiyomi Toon Shader 10.0.24, Copyright (c) 2026 Poiyomi Labs, MIT: see LICENSE.txt in Shaders/Poiyomi and THIRD_PARTY_NOTICES.md.
// The POI_PASS_BASETWO parts from Poiyomi Toon Two Pass 10.0.32, same licence.
// The POI_PASS_LILFUR parts from Poiyomi Toon + Lil Fur 10.0.32, its fur from lilToon (MIT, lilxyzw, see ThirdPartyLicenses/LIL_LICENSE.txt).
// a material shader defines POI_*, PROP_*, POI_ALPHA_* and render modes, then includes this file

#if defined(POI_DEPTH_RIM) || defined(POI_DEPTHBULGE) || defined(POI_DEPTH_FX)
#define POI_NEEDS_DEPTH_TEXTURE
#endif

#include "res://Shaders/Poiyomi/Core/PoiUniforms.gdshaderinc"

#if defined(POI_PASS_BASETWO)
// only the 2nd pass reads these, kept out of the generated uniform file so the other passes never see them -xlinka
uniform float _ModeTwoPass = 0.0;
uniform float _TwoPassFirstPassGlobalMaskIndex = 0.0;
uniform float _TwoPassFirtstPassApplyGlobalMaskBlendType = 0.0;
uniform float _TwoPassSecondPassGlobalMaskIndex = 0.0;
uniform float _TwoPassSecondPassApplyGlobalMaskBlendType = 0.0;
uniform float _TwoPassOverrideFirstPassColor = 0.0;
uniform vec4 _TwoPassColor : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float _TwoPassColorThemeIndex = 0.0;
uniform float _TwoPassAlphaOverride = 1.0;
uniform float _TwoPassAlphaCutoff = 0.5;
uniform float _TwoPassAlphaCutoffInvert = 0.0;
uniform float _AlphaPremultiply2 = 0.0;
uniform float _AlphaForceOpaque2 = 0.0;
uniform float _TwoPassAlphaPower = 1.0;
#elif defined(POI_TWOPASS_MASKS)
// the first pass of a two-pass material marks the same masks
uniform float _TwoPassFirstPassGlobalMaskIndex = 0.0;
uniform float _TwoPassFirtstPassApplyGlobalMaskBlendType = 0.0;
uniform float _TwoPassSecondPassGlobalMaskIndex = 0.0;
uniform float _TwoPassSecondPassApplyGlobalMaskBlendType = 0.0;
#endif
#if defined(POI_PASS_LILFUR)
// only the fur shells read these. poi_fur_layer is this shell's height along the strand, set per pass and not by the
// material, see MaterialAssetHook.Passes
uniform float poi_fur_layer = 0.0;
#if defined(PROP_FURMASK)
uniform sampler2D _FurMask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
#endif
#if defined(PROP_FURVECTORTEX)
uniform sampler2D _FurVectorTex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
#endif
#if defined(PROP_FURNOISEMASK)
uniform sampler2D _FurNoiseMask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
#endif
uniform float _FurRenderingMode = 0.0;
uniform vec4 _FurMask_ST = vec4(1.0, 1.0, 0.0, 0.0);
uniform vec2 _FurMaskPan = vec2(0.0, 0.0);
uniform int _FurMaskUV = 0;
uniform float _FurMaskStrengthR = 1.0;
uniform float _FurMaskStrengthG = 1.0;
uniform float _FurMaskStrengthB = 1.0;
uniform float _FurMaskStrengthA = 1.0;
uniform vec4 _FurVectorTex_ST = vec4(1.0, 1.0, 0.0, 0.0);
uniform float _FurVectorScale = 1.0;
uniform vec2 _FurVectorPan = vec2(0.0, 0.0);
uniform vec4 _FurVector = vec4(0.0, 0.0, 1.0, 0.02);
uniform int _FurLengthChannel = 4;
uniform float _FurCutoutLength = 0.8;
uniform float _VertexColor2FurVector = 0.0;
uniform float _FurGravity = 0.25;
uniform float _FurRandomize = 0.0;
uniform vec4 _FurNoiseMask_ST = vec4(1.0, 1.0, 0.0, 0.0);
uniform vec2 _FurNoiseMaskPan = vec2(0.0, 0.0);
uniform int _FurNoiseMaskUV = 0;
uniform int _FurAlphaChannel = 4;
uniform float _FurAO = 0.0;
uniform float _FurRootOffset = 0.0;
uniform float _FurWidth = 0.15;
uniform float _FurWindEnabled = 0.0;
uniform vec4 _FurWindPrimaryDirection = vec4(1.0, 0.0, 0.0, 0.0);
uniform float _FurWindPrimaryAmplitude = 0.2;
uniform float _FurWindPrimarySpeed = 1.0;
uniform float _FurWindPrimaryFrequency = 1.0;
uniform vec4 _FurWindDetailDirection = vec4(0.0, 0.0, 1.0, 0.0);
uniform float _FurWindDetailAmplitude = 0.1;
uniform float _FurWindDetailSpeed = 2.5;
uniform float _FurWindDetailFrequency = 5.0;
uniform vec4 _FurRimColor : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform float _FurRimFresnelPower = 3.0;
uniform float _FurRimAntiLight = 0.5;
// Poiyomi's fur pass reads this where the surface reads its rendering preset, so alpha to coverage sharpening follows
// that switch and not the preset. same swap here, every use comes after this line
#define _Mode _RenderingReduceClipDistance
#endif
#include "res://Shaders/Poiyomi/Core/PoiCore.gdshaderinc"
#include "res://Shaders/Poiyomi/Core/PoiHelpers.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiVertexMods.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiDissolve.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiVertex.gdshaderinc"
#include "res://Shaders/Poiyomi/Core/PoiStochastic.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiLightData.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiMain.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiShading.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiDecals.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiAniso.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiMatcap.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiCubemap.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiFlipbook.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiEmission.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiRimLighting.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiGlitter.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiSSS.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiReflections.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiStylizedSpecular.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiEffects.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiNormalCorrect.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiBacklight.gdshaderinc"
#include "res://Shaders/Poiyomi/Modules/PoiVoronoi.gdshaderinc"
#include "res://Shaders/Poiyomi/PoiFragment.gdshaderinc"
