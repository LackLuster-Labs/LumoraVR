shader_type spatial;
// the mesh is re-centred on the camera every frame, so a model-space vertex is the view direction -xlinka
render_mode unshaded, cull_front, depth_draw_never, depth_test_disabled, blend_mix;

uniform vec4 top_color : source_color = vec4(0.045, 0.035, 0.11, 1.0);
uniform vec4 horizon_color : source_color = vec4(0.19, 0.14, 0.42, 1.0);
uniform vec4 bottom_color : source_color = vec4(0.02, 0.015, 0.05, 1.0);
uniform vec4 accent_color : source_color = vec4(0.47, 0.37, 0.94, 1.0);
uniform float horizon_width : hint_range(0.02, 0.6) = 0.2;
uniform float pulse_speed : hint_range(0.0, 2.0) = 0.3;
uniform float opacity : hint_range(0.0, 1.0) = 1.0;

varying vec3 v_dir;

void vertex() {
	v_dir = VERTEX;
}

void fragment() {
	vec3 dir = normalize(v_dir);
	float h = dir.y;

	vec3 col;
	if (h >= 0.0) {
		col = mix(horizon_color.rgb, top_color.rgb, smoothstep(0.0, 0.85, h));
	} else {
		col = mix(horizon_color.rgb, bottom_color.rgb, smoothstep(0.0, 0.6, -h));
	}

	
	float band = 1.0 - smoothstep(0.0, horizon_width, abs(h));
	float pulse = 0.5 + 0.5 * sin(TIME * pulse_speed * 6.2831853);
	float az = atan(dir.x, -dir.z);
	float drift = 0.5 + 0.5 * sin(az * 3.0 + TIME * 0.4);
	col += accent_color.rgb * band * (0.08 + 0.08 * pulse + 0.05 * drift);

	ALBEDO = col;
	ALPHA = opacity;
}
