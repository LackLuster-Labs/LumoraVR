// Near is head-on, far is grazing. abs(dot) handles back faces and avoids undefined negative-base pow. Unlit preserves rim colors.

#include "res://Shaders/PolarUV.gdshaderinc"
#include "res://Shaders/VertexColorSpace.gdshaderinc"
#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif

uniform float exponent = 1.0;
uniform float gamma_curve = 1.0;
uniform bool use_vertex_color = false;


uniform vec4 near_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform vec4 far_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);

uniform sampler2D near_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_near_texture = false;
uniform vec2 near_texture_scale = vec2(1.0);
uniform vec2 near_texture_offset = vec2(0.0);

uniform sampler2D far_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_far_texture = false;
uniform vec2 far_texture_scale = vec2(1.0);
uniform vec2 far_texture_offset = vec2(0.0);

// wraps both colour textures around the centre of the UV square, each under its own tiling. mask and normal map keep
// the plain UV
uniform bool polar_mapping = false;
uniform float polar_power = 1.0;

uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale : hint_range(0.0, 4.0) = 1.0;

// mask folds RGB to one factor times its own alpha, (r + g + b) / 3 * a
// 0 MultiplyAlpha, 1 AlphaClip, only applies when a mask is bound
uniform sampler2D mask_texture : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_mask_texture = false;
uniform vec2 mask_scale = vec2(1.0);
uniform vec2 mask_offset = vec2(0.0);
uniform int mask_mode = 0;

uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;
// 0 Opaque, 1 Cutout, 2 Alpha, 3 Transparent, 4 Additive, 5 Multiply
// blending is a compile-time render_mode so this only decides the cutout discard and whether alpha is carried
uniform int blend_mode = 0;

void vertex() {
	COLOR = vertex_color_encode(COLOR);
}

void fragment() {
#ifdef ZTEST_NEVER
	discard;
#endif
	vec3 n = normalize(NORMAL);

	if (use_normal_map) {
		vec3 tn = texture(normal_map, UV).xyz * 2.0 - 1.0;
		tn.z = sqrt(max(1.0 - dot(tn.xy, tn.xy), 0.0));
		tn.xy *= normal_scale;
		n = normalize(TANGENT * tn.x + BINORMAL * tn.y + NORMAL * tn.z);
	}

	// NORMAL and VIEW are view-space; their dot is invariant under a shared rotation.
	float f = pow(1.0 - abs(dot(n, normalize(VIEW))), exponent);
	f = pow(f, gamma_curve);

	vec4 near = near_color;
	vec4 far = far_color;
	if (polar_mapping) {
		vec2 polar = polar_uv(UV, polar_power);
		vec2 grad_x;
		vec2 grad_y;
		if (use_near_texture) {
			vec2 p = polar_transform(polar, near_texture_scale, near_texture_offset, grad_x, grad_y);
			near *= polar_sample(near_texture, p, grad_x, grad_y);
		}
		if (use_far_texture) {
			vec2 p = polar_transform(polar, far_texture_scale, far_texture_offset, grad_x, grad_y);
			far *= polar_sample(far_texture, p, grad_x, grad_y);
		}
	} else {
		if (use_near_texture) {
			near *= texture(near_texture, UV * near_texture_scale + near_texture_offset);
		}
		if (use_far_texture) {
			far *= texture(far_texture, UV * far_texture_scale + far_texture_offset);
		}
	}

	vec4 col = mix(near, far, f);
	if (use_vertex_color) {
		col *= vertex_color_decode(COLOR);
	}

	if (use_mask_texture) {
		vec4 m = texture(mask_texture, UV * mask_scale + mask_offset);
		float factor = (m.r + m.g + m.b) * 0.3333333 * m.a;
		if (mask_mode == 1) {
			if (factor - alpha_cutoff <= 0.0) {
				discard;
			}
		} else {
			col.a *= factor;
		}
	}

	if (blend_mode == 1 && col.a < alpha_cutoff) {
		discard;
	}

	ALBEDO = col.rgb;
	// Opaque variants must compile out every ALPHA write to remain in the opaque pass.
#ifdef TRANSPARENT_PASS
	ALPHA = col.a;
#endif

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}
