shader_type spatial;
// next_pass outline. outline_color alpha is unused; blended shells would paint interior faces over the model.
render_mode unshaded, cull_front;

uniform vec4 outline_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
// metres in MODEL space, scales with the slot. useful range is millimetres, 0.1 is ten centimetres
uniform float outline_width : hint_range(0.0, 0.005) = 0.0;

void vertex() {
	VERTEX += normalize(NORMAL) * outline_width;
	// no width no hull, every corner on one point rasterises nothing. a discard would still shade every back-face pixel
	// in every pass -xlinka
	if (outline_width <= 0.0) {
		VERTEX = vec3(0.0);
	}
}

void fragment() {
	ALBEDO = outline_color.rgb;
}
