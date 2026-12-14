// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Xiexe's Unity Shaders (XSToon), Copyright (c) 2019 Xiexe, MIT: see THIRD_PARTY_NOTICES.md.
// Culling is a compile-time render_mode in Godot 4: thin variant shaders differ only in that line
// non-prepass depth write or bias: generated source over this body (ToonExtendedMaterial), DEPTH_OFFSET for bias -xlinka

#if CURRENT_RENDERER == RENDERER_MOBILE && !defined(EXPLICIT_DEPTH_WRITE)
render_mode depth_draw_always;
#endif

#include "res://Shaders/MeshUV.gdshaderinc"
#include "res://Shaders/VertexColorSpace.gdshaderinc"
#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif
#include "res://Shaders/TextureProfile.gdshaderinc"

// ALBEDO
uniform vec4 base_color : source_color = vec4(1.0);
uniform sampler2D main_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_main_texture = false;
uniform vec2 main_texture_scale = vec2(1.0);
uniform vec2 main_texture_offset = vec2(0.0);
uniform bool use_vertex_colors = false;

// MAP COORDINATES
// each map reads its own UV set 0..3. maps_follow_albedo on = every map tiles with the albedo, off = each map keeps
// its own scale and offset
uniform bool maps_follow_albedo = true;
uniform int albedo_uv_set = 0;
uniform int normal_uv_set = 0;
uniform int metallic_uv_set = 0;
uniform int occlusion_uv_set = 0;
uniform int emission_uv_set = 0;
uniform int thickness_uv_set = 0;
uniform vec2 normal_map_scale = vec2(1.0);
uniform vec2 normal_map_offset = vec2(0.0);
uniform vec2 metallic_gloss_map_scale = vec2(1.0);
uniform vec2 metallic_gloss_map_offset = vec2(0.0);
uniform vec2 occlusion_map_scale = vec2(1.0);
uniform vec2 occlusion_map_offset = vec2(0.0);
uniform vec2 emission_map_scale = vec2(1.0);
uniform vec2 emission_map_offset = vec2(0.0);
uniform vec2 thickness_map_scale = vec2(1.0);
uniform vec2 thickness_map_offset = vec2(0.0);
// albedo hue shift, in turns of the colour wheel
uniform float hue_shift : hint_range(0.0, 1.0) = 0.0;
// albedo toward or away from its own luminance, before lighting
uniform float saturation : hint_range(-1.0, 1.0) = 0.0;

// NORMAL
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale : hint_range(0.0, 4.0) = 1.0;

uniform sampler2D shadow_ramp : source_color, filter_linear, repeat_disable;
uniform bool use_shadow_ramp = false;
uniform float ramp_row : hint_range(0.0, 1.0) = 0.0;
// per-pixel ramp row instead, red = height up the ramp from the bottom row, 0 bottom, 1 top
uniform sampler2D shadow_ramp_mask : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_shadow_ramp_mask = false;
uniform vec2 shadow_ramp_mask_scale = vec2(1.0);
uniform vec2 shadow_ramp_mask_offset = vec2(0.0);
// fallback with no ramp bound, hard-ish step with a soft edge
uniform float shadow_sharpness : hint_range(0.0, 1.0) = 0.5;

// RIM (LIT SIDE)
uniform vec4 rim_color : source_color = vec4(1.0);
uniform float rim_intensity : hint_range(0.0, 4.0) = 0.0;
uniform float rim_range : hint_range(0.0, 1.0) = 0.7;
uniform float rim_threshold : hint_range(0.0, 1.0) = 0.1;
uniform float rim_sharpness : hint_range(0.0, 1.0) = 0.1;
uniform float rim_albedo_tint : hint_range(0.0, 1.0) = 0.0;
uniform float rim_attenuation_effect : hint_range(0.0, 1.0) = 0.0;

// RIM (SHADOW SIDE)
uniform vec4 shadow_rim_color : source_color = vec4(1.0);
uniform float shadow_rim_range : hint_range(0.0, 1.0) = 0.0;
uniform float shadow_rim_threshold : hint_range(0.0, 1.0) = 0.1;
uniform float shadow_rim_sharpness : hint_range(0.0, 1.0) = 0.1;
uniform float shadow_rim_albedo_tint : hint_range(0.0, 1.0) = 0.0;

// SPECULAR
uniform float specular_intensity : hint_range(0.0, 4.0) = 0.0;
// 0 = hard toon dot, 1 = lobe spreads into a normal highlight
uniform float specular_area : hint_range(0.0, 1.0) = 0.5;
uniform float metallic : hint_range(0.0, 1.0) = 0.0;
uniform float glossiness : hint_range(0.0, 1.0) = 0.5;
uniform float reflectivity : hint_range(0.0, 1.0) = 0.0;
uniform sampler2D metallic_gloss_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_metallic_gloss_map = false;
uniform bool sliders_scale_map = false;
uniform int metallic_gloss_map_profile = 0;

// MATCAP / EMISSION / OCCLUSION
uniform sampler2D matcap : source_color, filter_linear_mipmap, repeat_disable;
uniform bool use_matcap = false;
uniform vec4 matcap_tint : source_color = vec4(1.0);
uniform vec2 matcap_scale = vec2(1.0);
uniform vec2 matcap_offset = vec2(0.0);
// 0 additive, 1 multiply, 2 subtract, 3 emission
uniform int matcap_blend = 0;
uniform bool matcap_stabilize = true;
uniform float matcap_strength = 1.0;
uniform float matcap_albedo_tint : hint_range(0.0, 1.0) = 0.0;
uniform sampler2D matcap_mask : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_matcap_mask = false;
uniform int matcap_mask_profile = 0;
uniform vec2 matcap_mask_scale = vec2(1.0);
uniform vec2 matcap_mask_offset = vec2(0.0);
uniform int matcap_mask_uv_set = 0;

uniform sampler2D emission_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_emission_map = false;
uniform vec4 emission_color : source_color = vec4(0.0);

uniform sampler2D occlusion_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_occlusion_map = false;
uniform int occlusion_map_profile = 0;
uniform vec4 occlusion_color : source_color = vec4(1.0);

// black transmission colours get skipped to save the extra lighting work
uniform sampler2D thickness_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_thickness_map = false;
uniform vec4 subsurface_color : source_color = vec4(0.0);
uniform float subsurface_distortion : hint_range(0.0, 1.0) = 0.2;
uniform float subsurface_power : hint_range(0.0, 16.0) = 1.0;
uniform float subsurface_scale : hint_range(0.0, 8.0) = 1.0;

// 0 opaque, 1 cutout, 2 blend
uniform int alpha_mode : hint_range(0, 2) = 0;
uniform float alpha_clip : hint_range(0.0, 1.0) = 0.5;

varying vec3 vertex_color;
// read per pixel here and passed to light(), which has no UV sets
varying float lit_thickness;
varying float lit_ramp_row;
varying vec3 lit_base_color;
varying vec3 lit_diffuse_color;
varying vec3 lit_matcap_add;
varying float lit_metallic;
varying float lit_occlusion;

vec2 map_coords(int set, vec2 scale, vec2 offset, vec2 uv0, vec2 uv1, vec4 uv34) {
	vec2 uv = mesh_uv(set, uv0, uv1, uv34);
	return maps_follow_albedo ? uv * main_texture_scale + main_texture_offset : uv * scale + offset;
}

vec2 stable_matcap_uv(vec3 normal, vec3 view_direction) {
	vec3 up = vec3(0.0, 1.0, 0.0);
	// world-up has no projection when looking straight down or up - xlinka
	if (abs(dot(view_direction, up)) > 0.9999) {
		up = vec3(0.0, 0.0, 1.0);
	}
	vec3 right = normalize(cross(up, view_direction));
	up = cross(view_direction, right);
	return vec2(dot(right, normal), dot(up, normal)) * 0.5 + 0.5;
}

void vertex() {
	lm_uv34 = CUSTOM1;
	vertex_color = vertex_color_encode(COLOR).rgb;
}

void fragment() {
	vec4 base = base_color;
	if (use_main_texture) {
		base *= texture(main_texture, mesh_uv(albedo_uv_set, UV, UV2, lm_uv34) * main_texture_scale + main_texture_offset);
	}
	if (use_vertex_colors) {
		base.rgb *= vertex_color_decode(vec4(vertex_color, 1.0)).rgb;
	}

	// hue = rotation about the grey axis, red to yellow to green as the shift grows. greys stay put, brightness barely moves
	float hue_turn = fract(hue_shift);
	if (hue_turn > 0.0005 && hue_turn < 0.9995) {
		float angle = hue_turn * 6.28318530718;
		vec3 axis = vec3(0.57735026919);
		float ca = cos(angle);
		base.rgb = max(base.rgb * ca + cross(axis, base.rgb) * sin(angle) + axis * dot(axis, base.rgb) * (1.0 - ca), vec3(0.0));
	}

	// saturation around the albedo's own luminance, before lighting, so a desaturated ramp still reads against the original hue
	if (abs(saturation) > 0.001) {
		float luma = dot(base.rgb, vec3(0.2126, 0.7152, 0.0722));
		base.rgb = clamp(mix(vec3(luma), base.rgb, 1.0 + saturation), 0.0, 8.0);
	}

	if (alpha_mode == 1 && base.a < alpha_clip) {
		discard;
	}
#if CURRENT_RENDERER == RENDERER_MOBILE && !defined(EXPLICIT_DEPTH_WRITE)
	if (alpha_mode == 2 && base.a <= 0.0) { discard; }
#endif

	if (use_normal_map) {
		vec2 at = map_coords(normal_uv_set, normal_map_scale, normal_map_offset, UV, UV2, lm_uv34);
		vec3 tn = texture(normal_map, at).xyz * 2.0 - 1.0;
		tn.z = sqrt(max(1.0 - dot(tn.xy, tn.xy), 0.0));
		tn.xy *= normal_scale;
		NORMAL = normalize(TANGENT * tn.x + BINORMAL * tn.y + NORMAL * tn.z);
	}

	float occlusion = 1.0;
	if (use_occlusion_map) {
		vec2 at = map_coords(occlusion_uv_set, occlusion_map_scale, occlusion_map_offset, UV, UV2, lm_uv34);
		occlusion = profile_data(texture(occlusion_map, at), occlusion_map_profile).r;
		base.rgb *= mix(occlusion_color.rgb, vec3(1.0), occlusion);
	}

	vec3 emission = emission_color.rgb;
	if (use_emission_map) {
		vec2 at = map_coords(emission_uv_set, emission_map_scale, emission_map_offset, UV, UV2, lm_uv34);
		emission *= texture(emission_map, at).rgb;
	}

	float m = metallic;
	float g = glossiness;
	if (use_metallic_gloss_map) {
		vec2 at = map_coords(metallic_uv_set, metallic_gloss_map_scale, metallic_gloss_map_offset, UV, UV2, lm_uv34);
		vec4 packed = profile_data(texture(metallic_gloss_map, at), metallic_gloss_map_profile);
		// metallic in R, smoothness in A, not the glTF packing
		m = packed.r * (sliders_scale_map ? m : 1.0);
		g = packed.a * (sliders_scale_map ? g : 1.0);
	}

	lit_base_color = base.rgb;
	lit_metallic = m;
	lit_occlusion = occlusion;
	lit_diffuse_color = base.rgb * (1.0 - m);
	lit_matcap_add = vec3(0.0);
	bool lit_matcap = use_matcap && matcap_blend != 3;
	if (use_matcap) {
		vec2 cap_uv = normalize(NORMAL).xy * 0.5 + 0.5;
		if (matcap_stabilize) {
			vec3 world_normal = normalize(mat3(INV_VIEW_MATRIX) * NORMAL);
			// from the eye being drawn and never its rotation, turning the head leaves it put and each eye keeps
			// its own parallax - xlinka
			vec3 view_delta = mat3(INV_VIEW_MATRIX) * (EYE_OFFSET - VERTEX);
			vec3 view_direction = PROJECTION_MATRIX[3][3] > 0.5 || dot(view_delta, view_delta) < 0.000001
				? normalize(INV_VIEW_MATRIX[2].xyz) : normalize(view_delta);
			cap_uv = stable_matcap_uv(world_normal, view_direction);
		}
		cap_uv = cap_uv * matcap_scale + matcap_offset;
		float cap_roughness = 1.0 - clamp(g, 0.0, 1.0);
		cap_roughness *= 1.7 - 0.7 * cap_roughness;
		vec3 cap = lit_matcap ? textureLod(matcap, cap_uv, (1.0 - cap_roughness) * 6.0).rgb
			: texture(matcap, cap_uv).rgb;
		cap *= matcap_tint.rgb;
		cap *= mix(vec3(1.0), base.rgb, clamp(matcap_albedo_tint, 0.0, 1.0));
		float strength = max(matcap_strength, 0.0) * matcap_tint.a;
		if (use_matcap_mask) {
			vec2 at = mesh_uv(matcap_mask_uv_set, UV, UV2, lm_uv34) * matcap_mask_scale + matcap_mask_offset;
			strength *= profile_data(texture(matcap_mask, at), matcap_mask_profile).r;
		}
		if (matcap_blend == 3) {
			emission += cap * strength;
		} else if (matcap_blend == 1) {
			lit_diffuse_color *= mix(vec3(1.0), cap, clamp(strength, 0.0, 1.0));
		} else {
			lit_matcap_add = cap * strength * (matcap_blend == 2 ? -1.0 : 1.0);
		}
	}

	lit_thickness = 1.0;
	if (use_thickness_map && dot(subsurface_color.rgb, vec3(1.0)) > 0.0) {
		vec2 at = map_coords(thickness_uv_set, thickness_map_scale, thickness_map_offset, UV, UV2, lm_uv34);
		lit_thickness = texture(thickness_map, at).r;
	}

	// our rows run top down, so height up the ramp reads from the far end
	lit_ramp_row = ramp_row;
	if (use_shadow_ramp_mask) {
		vec2 at = map_coords(0, shadow_ramp_mask_scale, shadow_ramp_mask_offset, UV, UV2, lm_uv34);
		lit_ramp_row = 1.0 - texture(shadow_ramp_mask, at).r;
	}

	// ambient multiplies ALBEDO, the lit matcaps direct share gets added in light() - xlinka
	// a subtracting matcap stops at black, below zero the frame hands the indirect lighting a colour it blows up on
	ALBEDO = lit_matcap ? max(lit_diffuse_color + lit_matcap_add, vec3(0.0)) : base.rgb;
	ALPHA = alpha_mode == 2 ? base.a : 1.0;
	EMISSION = emission;
	METALLIC = lit_matcap ? 0.0 : m;
	ROUGHNESS = clamp(1.0 - g, 0.0, 1.0);
	SPECULAR = lit_matcap ? 0.0 : reflectivity;
	AO = occlusion;

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}

void light() {
	vec3 n = normalize(NORMAL);
	vec3 l = normalize(LIGHT);
	vec3 v = normalize(VIEW);

	float ndl = dot(n, l);
	float wrapped = ndl * 0.5 + 0.5;

	vec3 shade;
	if (use_shadow_ramp) {
		shade = texture(shadow_ramp, vec2(clamp(wrapped * ATTENUATION, 0.0, 1.0), lit_ramp_row)).rgb;
	} else {
		float edge = mix(0.35, 0.005, shadow_sharpness);
		shade = vec3(smoothstep(0.5 - edge, 0.5 + edge, wrapped));
	}

	// 1 - saturate(N.V), the rim factor both rim terms use
	float svdn = 1.0 - clamp(dot(n, v), 0.0, 1.0);

	// LIT-SIDE RIM
// N.L gates the rim to the lit side.
	vec3 rim = vec3(0.0);
	if (rim_intensity > 0.0) {
		float ri = svdn * pow(clamp(ndl, 0.0, 1.0), max(rim_threshold, 0.001) * 8.0);
		ri = smoothstep(rim_range - rim_sharpness, rim_range + rim_sharpness, ri);
		rim = ri * rim_intensity * rim_color.rgb * mix(vec3(1.0), lit_base_color, rim_albedo_tint);
		rim *= mix(1.0, ATTENUATION, rim_attenuation_effect);
	}

	// shadow side rim tints diffuse instead of adding light
	vec3 shadow_rim = vec3(1.0);
	if (shadow_rim_range > 0.0) {
		float sri = svdn * pow(clamp(1.0 - ndl, 0.0, 1.0), max(shadow_rim_threshold, 0.001) * 2.0);
		sri = smoothstep(shadow_rim_range - shadow_rim_sharpness, shadow_rim_range + shadow_rim_sharpness, sri);
		shadow_rim = mix(vec3(1.0), shadow_rim_color.rgb * mix(vec3(1.0), lit_base_color, shadow_rim_albedo_tint), sri);
	}

	// SUBSURFACE
	// light from behind, wrapped round the surface by distortion, focused by power. skipped when the colour is black
	vec3 sss = vec3(0.0);
	if (dot(subsurface_color.rgb, vec3(1.0)) > 0.0) {
		vec3 h = normalize(l + n * subsurface_distortion);
		float vdh = pow(clamp(dot(v, -h), 0.0, 1.0), max(subsurface_power, 0.001));
		sss = subsurface_color.rgb * vdh * lit_thickness * subsurface_scale
		    * clamp(ATTENUATION * wrapped, 0.0, 1.0) * lit_base_color;
	}

	if (use_matcap && matcap_blend != 3) {
		// SPECULAR_LIGHT avoids multiplying this by the combined ambient albedo a second time - xlinka
		// only a sun lights the matcap, lamps and spots leave it alone. its half of the sun takes the occlusion map
		// like the ambient half already does
		vec3 cap_light = LIGHT_IS_DIRECTIONAL ? lit_matcap_add * (0.5 * lit_occlusion) : vec3(0.0);
		vec3 direct = max(lit_diffuse_color * shade + cap_light, vec3(0.0)) * shadow_rim * ATTENUATION;
		SPECULAR_LIGHT += LIGHT_COLOR * (direct + lit_base_color * (rim + sss)) / PI;
	} else {
		DIFFUSE_LIGHT += LIGHT_COLOR * shade * shadow_rim * ATTENUATION * (1.0 - METALLIC) / PI;
		DIFFUSE_LIGHT += LIGHT_COLOR * (rim + sss) / PI;
	}

	// SPECULAR
	// GGX lobe sharpened toward a hard toon dot by specular_area, gives the flat toon highlight
	if (specular_intensity > 0.0) {
		float rough = max(ROUGHNESS * ROUGHNESS, 0.0045);
		vec3 h = normalize(l + v);
		float ndh = clamp(dot(n, h), 0.0, 1.0);
		float d = rough * rough;
		float denom = ndh * ndh * (d - 1.0) + 1.0;
		float ggx = d / max(PI * denom * denom, 0.0001);
		float lobe = mix(smoothstep(0.5, 0.51, ggx), ggx, clamp(specular_area, 0.0, 1.0));
		SPECULAR_LIGHT += LIGHT_COLOR * lobe * specular_intensity
		                * mix(vec3(1.0), lit_base_color, lit_metallic) * ATTENUATION / PI;
	}
}
