// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Unity's built-in Standard shader, Copyright (c) 2016 Unity Technologies, MIT: see THIRD_PARTY_NOTICES.md.
// Godot PBR has no coloured F0: own light() for direct, ambient/reflections fed closest metallic equivalent
// specular map through a metallic slot inverts the look: blue channel reads as metal, diffuse near-black -xlinka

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

// RGB reflectance at normal incidence, A smoothness
// a set map replaces the colour, multiplying would darken every mapped surface
uniform vec4 specular_color : source_color = vec4(0.5, 0.5, 0.5, 1.0);
uniform sampler2D specular_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_specular_map = false;
uniform int specular_map_profile = 0;

// NORMAL
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale : hint_range(0.0, 4.0) = 1.0;

// EMISSION / OCCLUSION
uniform vec4 emissive_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform sampler2D emissive_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_emissive_map = false;

uniform sampler2D occlusion_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_occlusion_map = false;
uniform int occlusion_map_profile = 0;

// detail albedo doubled in GAMMA, sample is linear, mid grey 0.214, so 2^2.2. a plain 2 darkens to 43 percent
const float DETAIL_DOUBLE = 4.59479380;
uniform sampler2D detail_albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_detail_albedo_texture = false;
uniform sampler2D detail_normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_detail_normal_map = false;
uniform float detail_normal_scale : hint_range(0.0, 4.0) = 1.0;
uniform vec2 detail_texture_scale = vec2(1.0);
uniform vec2 detail_texture_offset = vec2(0.0);

// PARALLAX
// height clamped to 0.005..0.08 in UV units, anything wider smears the surface into streaks with no depth. height reads GREEN
uniform sampler2D height_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_height_map = false;
uniform float height_scale : hint_range(0.005, 0.08) = 0.02;

uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;
// set by the material hook from BlendMode. 0 Opaque, 1 Cutout, 2 Alpha, 3 Transparent, 4 Additive, 5 Multiply
// only cutout changes anything here, blending is a compile-time render_mode so the rest is which variant the hook loaded
uniform int blend_mode = 0;


#include "res://Shaders/PBS_Specular_Light.gdshaderinc"

// tangent-space map, the scale only leans XY
vec3 unpack_scale_normal(vec4 packed_normal, float scale) {
	vec2 slope = packed_normal.xy * 2.0 - 1.0;
	return vec3(slope * scale, sqrt(max(1.0 - dot(slope, slope), 0.0)));
}

// whiteout blend, add the slopes, multiply the heights
vec3 blend_normals(vec3 n1, vec3 n2) {
	return normalize(vec3(n1.xy + n2.xy, n1.z * n2.z));
}

// one-step parallax offset. the +0.42 on z stops the offset exploding at grazing angles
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

	// shifts BOTH uv sets so the detail stays on the surface it details
	if (use_height_map) {
		vec3 view_tangent = vec3(dot(VIEW, TANGENT), dot(VIEW, BINORMAL), dot(VIEW, NORMAL));
		vec2 offset = parallax_offset(texture(height_map, base_uv).g, clamp(height_scale, 0.005, 0.08), view_tangent);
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
		base.rgb *= texture(detail_albedo_texture, detail_uv).rgb * DETAIL_DOUBLE;
	}

	vec4 spec = specular_color;
	if (use_specular_map) {
		spec = profile_color(texture(specular_map, base_uv), specular_map_profile);
	}
	float gloss = spec.a;

	// energy conservation, what the specular lobe reflects isnt available to the diffuse, the strongest channel sets that budget
	float reflectivity = max(max(spec.r, spec.g), spec.b);

	spec_f0 = spec.rgb;

	// only the cutout variants compile the discard, one anywhere in a shader costs it godots shared depth and shadow material, ffs
#ifdef ALPHA_CUTOUT
	if (blend_mode == 1 && base.a < alpha_cutoff) {
		discard;
	}
#endif

	ALBEDO = base.rgb * (1.0 - reflectivity);
	// any ALPHA write files the material in the blended pass, so only blended variants write it
	// transparent is premultiplied -xlinka
#if defined(TRANSPARENT_PASS) && defined(PREMULTIPLIED)
	ALBEDO *= base.a;
	ALPHA = reflectivity + base.a * (1.0 - reflectivity);
#elif defined(TRANSPARENT_PASS)
	ALPHA = base.a;
#endif
	ROUGHNESS = clamp(1.0 - gloss, 0.0, 1.0);

	// Indirect lighting rebuilds dielectric F0 as 0.16 * SPECULAR^2; solve SPECULAR from actual reflectivity.
	METALLIC = 0.0;
	SPECULAR = clamp(sqrt(reflectivity / 0.16), 0.0, 1.0);

	// the emission colour's alpha isn't a strength
	vec3 emission = emissive_color.rgb;
	if (use_emissive_map) {
		emission *= texture(emissive_map, emissive_coords).rgb;
	}
	EMISSION = emission;

	// GREEN, same as the metallic material, and only for light from the surroundings, direct lights are untouched
	if (use_occlusion_map) {
		AO = profile_data(texture(occlusion_map, base_uv), occlusion_map_profile).g;
		AO_LIGHT_AFFECT = 0.0;
	}

	// a detail normal still applies with no base normal map, blended over a flat one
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
