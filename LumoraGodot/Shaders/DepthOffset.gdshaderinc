// negative pulls toward the camera. depth is reversed, near 1 far 0, so closer raises the stored value
// writing DEPTH costs early depth rejection so only the generated variant with a bias includes this -xlinka
uniform float offset_factor = 0.0;
uniform float offset_units = 0.0;

float offset_depth(float z) {
	float slope = max(abs(dFdx(z)), abs(dFdy(z)));
	float step_size = exp2(floor(log2(max(z, 1e-30))) - 23.0);
	return clamp(z - (offset_factor * slope + offset_units * step_size), 0.0, 1.0);
}
