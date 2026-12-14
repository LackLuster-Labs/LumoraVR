// rectangular mirrors sample surface UVs from a plane-aligned capture, legacy portals use screen UVs
// VIEW_INDEX picks the eye texture in VR, each capture is already lit

#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif
uniform sampler2D reflection_texture : source_color, filter_linear, repeat_disable;
uniform bool use_reflection_texture = false;
uniform sampler2D reflection_texture_right : source_color, filter_linear, repeat_disable;
uniform bool use_reflection_texture_right = false;

uniform bool mirror_sampling = true;
uniform bool surface_uv_sampling = false;

// the part of the glass or screen each eyes capture holds, as offset and size in the uv sampled below
// set per frame by the mirror on this instance, the whole thing by default
instance uniform vec4 reflection_window = vec4(0.0, 0.0, 1.0, 1.0);
instance uniform vec4 reflection_window_right = vec4(0.0, 0.0, 1.0, 1.0);

// Portal hook supplies per-eye world-to-clip rows X/Y/W; project glass points through that lens to align captures across viewing cameras. When disabled, use the screen/window mapping above.
instance uniform float reflection_projective = 0.0;
instance uniform vec4 reflection_lens_x = vec4(0.0);
instance uniform vec4 reflection_lens_y = vec4(0.0);
instance uniform vec4 reflection_lens_w = vec4(0.0);
instance uniform vec4 reflection_lens_right_x = vec4(0.0);
instance uniform vec4 reflection_lens_right_y = vec4(0.0);
instance uniform vec4 reflection_lens_right_w = vec4(0.0);

uniform vec4 tint_color : source_color = vec4(1.0);

// Normal map distorts sampling only. Authored distort range 0-2 is scaled by 0.1.
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform vec2 normal_map_scale = vec2(1.0);
uniform vec2 normal_map_offset = vec2(0.0);
uniform float distort : hint_range(0.0, 2.0) = 0.0;

uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;
// set by the material hook from BlendMode. 0 Opaque, 1 Cutout, 2 Alpha, 3 Transparent, 4 Additive, 5 Multiply
// blending itself is a compile-time render_mode picked by the variant
uniform int blend_mode = 0;

// captures have no mip chain so integrate the screen pixel footprint or the damn thing sparkles when it shrinks - xlinka
vec4 sample_reflection(sampler2D source, vec2 uv) {
	if (!surface_uv_sampling) {
		return texture(source, uv);
	}
	vec2 dx = dFdx(uv);
	vec2 dy = dFdy(uv);
	vec2 pixels = vec2(textureSize(source, 0));
	float footprint = max(length(dx * pixels), length(dy * pixels));
	vec4 centre = texture(source, uv);
	if (footprint <= 1.0) {
		return centre;
	}
	vec2 a = 0.375 * dx + 0.125 * dy;
	vec2 b = 0.125 * dx - 0.375 * dy;
	vec4 filtered = (texture(source, uv + a) + texture(source, uv - a)
		+ texture(source, uv + b) + texture(source, uv - b)) * 0.25;
	return mix(centre, filtered, smoothstep(1.0, 2.0, footprint));
}

void fragment() {
	bool right_eye = VIEW_INDEX == 1 && use_reflection_texture_right;
	vec2 uv;
	if (!surface_uv_sampling && reflection_projective > 0.5) {
		// the capture's lens already holds the mirror's left right swap and the cut to what its eye sees
		vec4 glass_point = vec4((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, 1.0);
		vec4 lens_x = right_eye ? reflection_lens_right_x : reflection_lens_x;
		vec4 lens_y = right_eye ? reflection_lens_right_y : reflection_lens_y;
		vec4 lens_w = right_eye ? reflection_lens_right_w : reflection_lens_w;
		vec2 ndc = vec2(dot(lens_x, glass_point), dot(lens_y, glass_point)) / max(dot(lens_w, glass_point), 1e-6);
		uv = vec2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
		if (use_normal_map) {
			vec3 n = texture(normal_map, UV * normal_map_scale + normal_map_offset).xyz * 2.0 - 1.0;
			uv += n.xy * distort * 0.1;
		}
		uv = clamp(uv, vec2(0.0), vec2(1.0));
	} else {
		uv = surface_uv_sampling ? UV : SCREEN_UV;

		if (use_normal_map) {
			vec3 n = texture(normal_map, UV * normal_map_scale + normal_map_offset).xyz * 2.0 - 1.0;
			uv += n.xy * distort * 0.1;
		}

		if (mirror_sampling) {
			uv.x = 1.0 - uv.x;
		}
		vec4 window = right_eye ? reflection_window_right : reflection_window;
		uv = clamp((uv - window.xy) / window.zw, vec2(0.0), vec2(1.0));
	}

	
	vec4 c = vec4(0.0, 0.0, 0.0, 1.0);
	if (right_eye) {
		c = sample_reflection(reflection_texture_right, uv);
	} else if (use_reflection_texture) {
		c = sample_reflection(reflection_texture, uv);
	}
	c *= tint_color;

	if (blend_mode == 1 && c.a < alpha_cutoff) {
		discard;
	}

	ALBEDO = c.rgb;
#ifdef TRANSPARENT_PASS
	ALPHA = c.a;
#endif

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}
