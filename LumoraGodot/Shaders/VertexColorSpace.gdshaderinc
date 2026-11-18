uniform int vertex_color_interpolation_space = 0;

vec3 encode_srgb(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

vec3 decode_srgb(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

// call in vertex(), before interpolation
vec4 vertex_color_encode(vec4 c) {
	return vertex_color_interpolation_space == 1 ? vec4(encode_srgb(c.rgb), c.a) : c;
}

// call in fragment(), on the interpolated colour
vec4 vertex_color_decode(vec4 c) {
	return vertex_color_interpolation_space == 1 ? vec4(decode_srgb(c.rgb), c.a) : c;
}
