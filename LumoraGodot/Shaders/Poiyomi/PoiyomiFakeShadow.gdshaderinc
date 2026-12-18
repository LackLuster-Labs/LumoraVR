// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// fake hair shadow, the mesh again pushed away from the light and drawn only where the stencil test lets it
// a material shader writes blend, cull, depth and stencil modes plus FAKE_SHADOW_* defines, then includes this file - xlinka

render_mode unshaded, skip_vertex_transform;

uniform vec4 shadow_color : source_color = vec4(0.85, 0.65, 0.7, 1.0);
uniform sampler2D shadow_texture : source_color, hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_shadow_texture = false;
// saved tiling, offset and pan, applied with v running up from the bottom as they were made
uniform vec2 texture_scale = vec2(1.0);
uniform vec2 texture_offset = vec2(0.0);
uniform vec2 texture_pan = vec2(0.0);
uniform float shadow_distance = 0.05;
// object space, tips the light before the push
uniform vec3 direction_bias = vec3(0.0);
// world space toward the main directional light, zero when the world has none
uniform vec3 light_direction = vec3(0.0);
uniform float alpha_cutoff = 0.5;

// the Poiyomi toon port lights from here when nothing else does
const vec3 FAKE_SHADOW_FALLBACK_LIGHT = vec3(0.4, 1.0, 0.4);

void vertex() {
	vec3 toward = dot(light_direction, light_direction) > 1e-8 ? normalize(light_direction) : normalize(FAKE_SHADOW_FALLBACK_LIGHT);
	float bias = length(direction_bias);
	vec3 tilt = mat3(MODEL_MATRIX) * direction_bias;
	if (bias > 0.001 && dot(tilt, tilt) > 1e-12) {
		toward = normalize(toward + bias * normalize(tilt));
	}
#ifdef FAKE_SHADOW_KEEP_DEPTH
	// the same push seen on screen, only x and y move so the copy keeps the meshes own depth
	VERTEX = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec4 clip = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
	clip.xy -= (PROJECTION_MATRIX * vec4(mat3(VIEW_MATRIX) * toward * shadow_distance, 0.0)).xy;
	POSITION = clip;
#else
	// a world space push so the distance stays in metres however the mesh is scaled
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - toward * shadow_distance;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
#endif
	NORMAL = normalize(mat3(MODELVIEW_MATRIX) * NORMAL);
	vec2 uv = vec2(UV.x, 1.0 - UV.y) * texture_scale + texture_offset + TIME * texture_pan;
	UV = vec2(uv.x, 1.0 - uv.y);
}

void fragment() {
#ifdef FAKE_SHADOW_NEVER
	discard;
#endif
	vec4 col = shadow_color;
	if (use_shadow_texture) {
		col *= texture(shadow_texture, UV);
	}
	if (col.a < alpha_cutoff) {
		discard;
	}
	ALBEDO = col.rgb;
	// always written, a stencil read has to draw in the alpha pass and the write is what puts it there
#ifdef FAKE_SHADOW_KEEPS_ALPHA
	ALPHA = col.a;
#else
	ALPHA = 1.0;
#endif
}
