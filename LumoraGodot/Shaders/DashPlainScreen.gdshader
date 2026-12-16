shader_type canvas_item;
// the simple menu's panel as it was captured. no blur and no glass, and the frame behind is never read - xlinka
render_mode unshaded, blend_mix;

vec3 to_linear(vec3 c) {
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec3 to_srgb(vec3 c) {
	c = clamp(c, 0.0, 1.0);
	return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

void fragment() {
	vec4 dash = texture(TEXTURE, UV);
	if (dash.a <= 0.001) {
		discard;
	}
	// the capture colour is premultiplied by alpha in linear light, so it has to be divided back out there
	COLOR = vec4(to_srgb(to_linear(dash.rgb) / dash.a), dash.a);
}
