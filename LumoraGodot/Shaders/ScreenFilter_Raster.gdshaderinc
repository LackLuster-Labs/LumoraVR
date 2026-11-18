// transparent pass + plain replace always, additive and multiply act on the read not the blend unit
// screen copy holds the opaque scene only, earlier transparent surfaces arent in it
// colour mask needs no blend state, masked channel keeps what it read. all masked still writes depth and stencil -xlinka

uniform sampler2D screen_behind : hint_screen_texture, filter_linear;

// set by the material hook. 0 Opaque, 1 Cutout, 2 Alpha, 3 Transparent, 4 Additive, 5 Multiply
uniform int blend_mode = 0;
// set by the material hook. 0 culls back faces, 1 front faces, 2 neither
uniform int cull_mode = 0;

// set by the material, x and y in the meshs own space, min then max. nothing draws outside it
uniform bool rect_clip = false;
uniform vec4 rect = vec4(0.0);
// set by the material, bits 1 red 2 green 4 blue 8 alpha
uniform int color_mask = 15;

varying vec2 filter_local;

void vertex() {
	filter_local = VERTEX.xy;
}

bool filter_skipped(bool front_facing) {
#ifdef SCREEN_FILTER_NEVER
	return true;
#else
	if ((cull_mode == 0 && !front_facing) || (cull_mode == 1 && front_facing)) {
		return true;
	}
	return rect_clip && (any(lessThan(filter_local, rect.xy)) || any(greaterThan(filter_local, rect.zw)));
#endif
}

// scene behind is opaque (alpha 1), so alpha and premultiplied blend output the filtered colour unchanged
vec3 filter_output(vec3 filtered, vec3 behind) {
	vec3 blended = filtered;
	if (blend_mode == 4) {
		blended = behind + filtered;
	} else if (blend_mode == 5) {
		blended = behind * filtered;
	}
	vec3 written = vec3(
		(color_mask & 1) != 0 ? 1.0 : 0.0,
		(color_mask & 2) != 0 ? 1.0 : 0.0,
		(color_mask & 4) != 0 ? 1.0 : 0.0);
	return mix(behind, blended, written);
}

float filter_output_alpha() {
	return (color_mask & 7) == 0 ? 0.0 : 1.0;
}
