uniform sampler2D screen_behind : hint_screen_texture, filter_linear;

// set by the material hook. 0 Opaque, 1 Cutout, 2 Alpha, 3 Transparent, 4 Additive, 5 Multiply
uniform int blend_mode = 0;
// set by the material hook. 0 culls back faces, 1 front faces, 2 neither
uniform int cull_mode = 0;

bool filter_culled(bool front_facing) {
	return (cull_mode == 0 && !front_facing) || (cull_mode == 1 && front_facing);
}

// the opaque scene behind has full alpha, so alpha and premultiplied blending land on the filtered colour unchanged
vec3 filter_blend(vec3 filtered, vec3 behind) {
	if (blend_mode == 4) {
		return behind + filtered;
	}
	if (blend_mode == 5) {
		return behind * filtered;
	}
	return filtered;
}
