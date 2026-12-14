// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

// COLOR is tint; INSTANCE_CUSTOM = (wetness, cure, film, volume in mL).
// Premultiplied blend; opaque coats write ALPHA=1. Film adds reflections over the skin.

shader_type spatial;
render_mode cull_back, depth_prepass_alpha, blend_premul_alpha, diffuse_burley, specular_schlick_ggx;

#include "res://Modules/Fluids/Shaders/FluidLook.gdshaderinc"

// how much a soaked film darkens what is under it
uniform float film_cover : hint_range(0.0, 1.0) = 0.26;

varying vec4 spot_state;
varying vec3 spot_local;
// the instances axes in view space = the pole (skin normal), downhill, across
varying vec3 spot_up;
varying vec3 spot_run;
varying vec3 spot_across;

void vertex()
{
	spot_state = INSTANCE_CUSTOM;
	spot_local = VERTEX;
	spot_up = (MODELVIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz;
	spot_run = (MODELVIEW_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xyz;
	spot_across = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 1.0, 0.0)).xyz;
}

void fragment()
{
	float wetness = clamp(spot_state.x, 0.0, 1.0);
	float cure = spot_state.y;
	if (spot_state.z > 0.5)
	{
		// the mesh's pole (y) is the normal, x runs downhill, z across
		float r = length(spot_local.xz);
		float edge = 1.0 - smoothstep(0.45, 1.0, r);
		float soak = clamp(spot_state.w / 0.1, 0.35, 1.0);
		float cover = film_cover * edge * soak * wetness;
		// Rebuild normals after lens flattening; transformed mesh normals would collapse toward the skin normal.
		float streak = sin(spot_local.z * 9.0 + sin(spot_local.x * 2.5) * 1.5);
		vec3 across = normalize(spot_across);
		NORMAL = normalize(normalize(spot_up) + normalize(spot_run) * (spot_local.x * 0.2) + across * (spot_local.z * 0.2 + streak * 0.25 * edge));
		// premultiplied by hand, the Mobile renderer cant compile PREMUL_ALPHA_FACTOR ffs
		ALBEDO = tint.rgb * COLOR.rgb * 0.1 * cover;
		ROUGHNESS = mix(0.45, 0.05, wetness);
		METALLIC = 0.0;
		SPECULAR = 0.5 * edge * wetness;
		EMISSION = emission.rgb * cover;
		ALPHA = cover;
	}
	else
	{
		ALBEDO = tint.rgb * COLOR.rgb;
		ROUGHNESS = fluid_filtered_roughness(NORMAL, mix(fluid_roughness(wetness), 0.85, cure));
		METALLIC = 0.0;
		SPECULAR = 0.5;
		CLEARCOAT = clearcoat * wetness * (1.0 - cure);
		CLEARCOAT_ROUGHNESS = ROUGHNESS;
		BACKLIGHT = fluid_backlight(COLOR.rgb, 0.002);
		EMISSION = emission.rgb;
		ALPHA = 1.0;
	}
}
