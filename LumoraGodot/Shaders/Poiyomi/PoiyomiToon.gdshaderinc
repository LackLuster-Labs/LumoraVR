// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Poiyomi Toon Shader 10.0.24, Copyright (c) 2026 Poiyomi Labs, MIT: see LICENSE.txt in Shaders/Poiyomi and THIRD_PARTY_NOTICES.md.
// a material shader defines POI_*, PROP_*, POI_ALPHA_* and render modes, then includes this file

#if defined(POI_DEPTH_RIM) || defined(POI_DEPTHBULGE) || defined(POI_DEPTH_FX)
#define POI_NEEDS_DEPTH_TEXTURE
#endif

#include "res://Shaders/Poiyomi/Core/PoiUniforms.gdshaderinc"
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
