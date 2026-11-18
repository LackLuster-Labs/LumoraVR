// surfaces that never wrote depth like other overlays or the sky dont cover
// colour clamped to one, a blended overlay must never feed the glow pass as light -xlinka

#include "res://Shaders/PolarUV.gdshaderinc"
#include "res://Shaders/VertexColorSpace.gdshaderinc"
#include "res://Shaders/DepthOffset.gdshaderinc"

uniform vec4 front_color : source_color = vec4(1.0);
uniform vec4 behind_color : source_color = vec4(0.5, 0.5, 0.5, 0.5);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_albedo_texture = false;

// behind state's own texture, without one it reads the front's
uniform sampler2D behind_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_behind_texture = false;

uniform vec2 front_uv_scale = vec2(1.0);
uniform vec2 front_uv_offset = vec2(0.0);
uniform vec2 behind_uv_scale = vec2(1.0);
uniform vec2 behind_uv_offset = vec2(0.0);
uniform bool use_vertex_color = true;

// wraps the textures around the centre of the UV square, each under its own tiling
uniform bool polar_mapping = false;
uniform float polar_power = 1.0;

// set by the material hook. Cutout (1) drops what falls under the cutoff, before the vertex colour
uniform int blend_mode = 2;
uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;

// metres of slack on the occlusion test so a surface resting on the geometry behind doesn't flicker between the two colours
uniform float depth_bias : hint_range(0.0, 0.5) = 0.005;

uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;

// Per-instance local values: xyz=mesh-space scale, w=alpha scale. Default is all ones.
instance uniform vec4 instance_params = vec4(1.0);

void vertex() {
	VERTEX *= instance_params.xyz;
	COLOR = vertex_color_encode(COLOR);
}

void fragment() {
	float raw = texture(scene_depth, SCREEN_UV).r;
	vec4 unprojected = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
	float scene_dist = -(unprojected.z / unprojected.w);
	float frag_dist = -VERTEX.z;
	if (offset_factor != 0.0 || offset_units != 0.0) {
		vec4 biased = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, offset_depth(FRAGCOORD.z), 1.0);
		frag_dist = -(biased.z / biased.w);
	}
	bool behind = frag_dist > scene_dist + depth_bias;

	vec2 scale = behind ? behind_uv_scale : front_uv_scale;
	vec2 offset = behind ? behind_uv_offset : front_uv_offset;
	bool own_behind = behind && use_behind_texture;
	vec4 tex = vec4(1.0);
	if (use_albedo_texture || own_behind) {
		if (polar_mapping) {
			vec2 grad_x;
			vec2 grad_y;
			vec2 p = polar_transform(polar_uv(UV, polar_power), scale, offset, grad_x, grad_y);
			tex = own_behind ? polar_sample(behind_texture, p, grad_x, grad_y) : polar_sample(albedo_texture, p, grad_x, grad_y);
		} else {
			vec2 uv = UV * scale + offset;
			tex = own_behind ? texture(behind_texture, uv) : texture(albedo_texture, uv);
		}
	}
	vec4 out_color = (behind ? behind_color : front_color) * tex;

	if (blend_mode == 1 && out_color.a < alpha_cutoff) {
		discard;
	}

	if (use_vertex_color) {
		out_color *= vertex_color_decode(COLOR);
	}

	ALBEDO = clamp(out_color.rgb, vec3(0.0), vec3(1.0));
	ALPHA = clamp(out_color.a * instance_params.w, 0.0, 1.0);
}
