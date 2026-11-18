shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_front;
stencil_mode write, compare_always, 1;

uniform vec4 albedo_color : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform bool use_albedo_texture = false;
uniform vec2 uv_scale = vec2(1.0);
uniform vec2 uv_offset = vec2(0.0);
uniform bool use_vertex_color = true;

// show_mask_graphic toggles color only; stencil writes are compile-time and remain enabled.
uniform bool show_mask_graphic = false;
// mask shape = where texture alpha * color alpha >= this cutoff -xlinka
uniform float mask_cutoff : hint_range(0.0, 1.0) = 0.5;

// Stencil writer must share scroll and clipping transforms with its content.
uniform bool rect_clip = false;
uniform vec4 rect = vec4(0.0);
uniform vec2 clip_offset = vec2(0.0);

varying vec2 local_pos;

void vertex() {
	VERTEX.xy += clip_offset;
	local_pos = VERTEX.xy;
	UV = UV * uv_scale + uv_offset;
}

void fragment() {
	vec4 tex = use_albedo_texture ? texture(albedo_texture, UV) : vec4(1.0);
	vec4 out_color = albedo_color * tex;
	if (use_vertex_color) {
		out_color *= COLOR;
	}
	if (out_color.a < mask_cutoff) {
		discard;
	}
	if (rect_clip && (local_pos.x < rect.x || local_pos.y < rect.y || local_pos.x > rect.z || local_pos.y > rect.w)) {
		discard;
	}
	ALBEDO = out_color.rgb;
	// alpha 0 by default but the fragment isn't discarded, so the stencil still writes
	ALPHA = show_mask_graphic ? out_color.a : 0.0;
}
