shader_type spatial;
// next_pass outline. outline_color alpha is unused; blended shells would paint interior faces over the model.
render_mode unshaded, cull_front;

uniform vec4 outline_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
// metres at one metre from the camera. closer scales with view depth and holds screen width, past is fixed metres -xlinka
uniform float outline_width : hint_range(0.0, 0.1) = 0.0;

void vertex() {
	vec3 view_normal = normalize(MODELVIEW_NORMAL_MATRIX * NORMAL);
	vec3 view_pos = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	view_pos += view_normal * outline_width * clamp(-view_pos.z, 0.01, 1.0);
	POSITION = PROJECTION_MATRIX * vec4(view_pos, 1.0);
	// no width no hull, every corner on one point outside the view rasterises nothing. a discard would still shade every
	// back-face pixel in every pass -xlinka
	if (outline_width <= 0.0) {
		POSITION = vec4(2.0, 2.0, 2.0, 1.0);
	}
}

void fragment() {
	ALBEDO = outline_color.rgb;
}
