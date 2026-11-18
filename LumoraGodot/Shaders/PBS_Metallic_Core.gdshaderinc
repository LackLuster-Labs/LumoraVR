// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Unity's built-in Standard shader, Copyright (c) 2016 Unity Technologies, MIT: see THIRD_PARTY_NOTICES.md.
// no light() here: Godot's built-in PBR does the same F0 derivation, same GGX and Smith visibility
// fixed: gloss scale 1, smoothness from metallic map ALPHA, full occlusion, no detail mask, detail on UV0 -xlinka
#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif

// ALBEDO
uniform vec4 albedo_color : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_albedo_texture = false;
uniform vec2 texture_scale = vec2(1.0);
uniform vec2 texture_offset = vec2(0.0);
uniform int albedo_uv : hint_enum("UV1", "UV2", "UV3", "UV4") = 0;
uniform int emissive_uv : hint_enum("UV1", "UV2", "UV3", "UV4") = 0;
#include "res://Shaders/MeshUV.gdshaderinc"
#include "res://Shaders/TextureProfile.gdshaderinc"

// Map red=metallic, alpha=smoothness; unlike glTF packing. Keep the metallic slider linear.
uniform float metallic : hint_range(0.0, 1.0) = 0.0;
uniform float smoothness : hint_range(0.0, 1.0) = 0.25;
uniform sampler2D metallic_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_metallic_map = false;
uniform int metallic_map_profile = 0;
uniform bool sliders_scale_map = false;

// NORMAL
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale : hint_range(0.0, 4.0) = 1.0;

uniform sampler2D height_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_height_map = false;
uniform float height_scale : hint_range(0.005, 0.08) = 0.02;

// OCCLUSION / EMISSION
// Occlusion reads green.
uniform sampler2D occlusion_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_occlusion_map = false;
uniform int occlusion_map_profile = 0;

uniform vec4 emissive_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform sampler2D emissive_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_emissive_map = false;

// DETAIL
// detail albedo is a 2x multiply in gamma space so a neutral detail texture is mid GREY, not white. texels arrive
// linear here where that grey is 0.2159, so the factor is 4.5948, not 2
uniform sampler2D detail_albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_detail_albedo_texture = false;
uniform sampler2D detail_normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_detail_normal_map = false;
uniform float detail_normal_scale : hint_range(0.0, 4.0) = 1.0;
uniform vec2 detail_texture_scale = vec2(1.0);
uniform vec2 detail_texture_offset = vec2(0.0);

// BLENDING
uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;
// set by the material hook from BlendMode. 0 Opaque, 1 Cutout, 2 Alpha, 3 Transparent, 4 Additive, 5 Multiply
// only cutout changes anything here, the rest is a compile-time render_mode handled by which variant the hook loaded
uniform int blend_mode = 0;

// tangent-space map, the scale only leans XY
vec3 unpack_scale_normal(vec4 packed_normal, float scale) {
	vec2 slope = packed_normal.xy * 2.0 - 1.0;
	return vec3(slope * scale, sqrt(max(1.0 - dot(slope, slope), 0.0)));
}

// whiteout blend, add the slopes, multiply the heights
vec3 blend_normals(vec3 n1, vec3 n2) {
	return normalize(vec3(n1.xy + n2.xy, n1.z * n2.z));
}

// Parallax +0.42 Z bias bounds grazing-angle offsets.
vec2 parallax_offset(float h, float height, vec3 view_dir) {
	h = h * height - height * 0.5;
	vec3 v = normalize(view_dir);
	v.z += 0.42;
	return h * (v.xy / v.z);
}

void vertex() {
	lm_uv34 = CUSTOM1;
}

void fragment() {
	vec2 base_uv = UV * texture_scale + texture_offset;
	vec2 detail_uv = UV * detail_texture_scale + detail_texture_offset;
	vec2 albedo_coords = mesh_uv(albedo_uv, UV, UV2, lm_uv34) * texture_scale + texture_offset;
	vec2 emissive_coords = mesh_uv(emissive_uv, UV, UV2, lm_uv34) * texture_scale + texture_offset;

	// parallax shifts BOTH uv sets together, offsetting only the base slides the detail layer off the surface it details
	if (use_height_map) {
		vec3 view_tangent = vec3(dot(VIEW, TANGENT), dot(VIEW, BINORMAL), dot(VIEW, NORMAL));
		vec2 offset = parallax_offset(
			texture(height_map, base_uv).g,
			clamp(height_scale, 0.005, 0.08),
			view_tangent);
		base_uv += offset;
		detail_uv += offset;
		albedo_coords += offset;
		emissive_coords += offset;
	}

	vec4 base = albedo_color;
	if (use_albedo_texture) {
		base *= texture(albedo_texture, albedo_coords);
	}

	if (use_detail_albedo_texture) {
		base.rgb *= texture(detail_albedo_texture, detail_uv).rgb * 4.5947938;
	}

	// only the cutout files compile the discard. one anywhere in a shader, taken or not, and godot wont draw its depth
	// and shadow passes with the shared depth material, ffs -xlinka
#ifdef ALPHA_CUTOUT
	if (blend_mode == 1 && base.a < alpha_cutoff) {
		discard;
	}
#endif

	float metal = metallic;
	float gloss = smoothness;
	if (use_metallic_map) {
		vec4 mg = profile_data(texture(metallic_map, base_uv), metallic_map_profile);
		metal = sliders_scale_map ? mg.r * metallic : mg.r;
		gloss = sliders_scale_map ? mg.a * smoothness : mg.a;
	}

	ALBEDO = base.rgb;
	// even one fucking ALPHA write puts this in the transparent pass compile every one out for opaque - xlinka
#if defined(TRANSPARENT_PASS) && defined(PREMULTIPLIED)
	// transparent is premultiplied, glass not a fade. only diffuse is scaled by alpha so reflections stay full strength,
	// alpha grows by what the surface reflects -xlinka
	float reflectivity = mix(0.04, 1.0, clamp(metal, 0.0, 1.0));
	ALBEDO = base.rgb * base.a;
	ALPHA = reflectivity + base.a * (1.0 - reflectivity);
#elif defined(TRANSPARENT_PASS)
	ALPHA = base.a;
#endif
	METALLIC = clamp(metal, 0.0, 1.0);
	ROUGHNESS = clamp(1.0 - gloss, 0.0, 1.0);

	
	vec3 emission = emissive_color.rgb;
	if (use_emissive_map) {
		emission *= texture(emissive_map, emissive_coords).rgb;
	}
	EMISSION = emission;

	// Occlusion affects ambient/reflections, never direct lights.
	if (use_occlusion_map) {
		AO = profile_data(texture(occlusion_map, base_uv), occlusion_map_profile).g;
		AO_LIGHT_AFFECT = 0.0;
	}

	// detail normal still applies with no base normal map, blended over a flat tangent normal, not skipped
	if (use_normal_map || use_detail_normal_map) {
		vec3 tn = vec3(0.0, 0.0, 1.0);
		if (use_normal_map) {
			tn = unpack_scale_normal(texture(normal_map, base_uv), normal_scale);
		}
		if (use_detail_normal_map) {
			tn = blend_normals(tn, unpack_scale_normal(texture(detail_normal_map, detail_uv), detail_normal_scale));
		}
		NORMAL = normalize(TANGENT * tn.x + BINORMAL * tn.y + NORMAL * tn.z);
	}

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}
