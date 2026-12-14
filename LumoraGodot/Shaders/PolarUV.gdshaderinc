// angle measured with V up (imported UVs), turned back to top-down V to sample or radial gradients invert
// seam derivative spans the texture so the gradient comes from plain or half-turned coord, whichever changes less -xlinka

vec2 polar_uv(vec2 uv, float radius_pow) {
	vec2 raw = vec2(uv.x, 1.0 - uv.y) * 2.0 - 1.0;
	float radius = pow(length(raw), radius_pow);
	float angle = atan(raw.x, raw.y) + PI;
	return vec2(angle / TAU, radius);
}

// scale and offset applied, still in the upward-V orientation polar_uv returns
vec2 polar_transform(vec2 polar, vec2 scale, vec2 offset, out vec2 grad_x, out vec2 grad_y) {
	vec2 p = polar * scale + offset;
	vec2 turned = vec2(mod(abs(p.x) + 0.5, 1.0), p.y);
	grad_x = dFdx(p);
	grad_y = dFdy(p);
	vec2 turned_x = dFdx(turned);
	vec2 turned_y = dFdy(turned);
	if (length(turned_x) + length(turned_y) < length(grad_x) + length(grad_y)) {
		grad_x = turned_x;
		grad_y = turned_y;
	}
	return p;
}

vec4 polar_sample(sampler2D tex, vec2 p, vec2 grad_x, vec2 grad_y) {
	return textureGrad(tex, vec2(p.x, 1.0 - p.y), vec2(grad_x.x, -grad_x.y), vec2(grad_y.x, -grad_y.y));
}
