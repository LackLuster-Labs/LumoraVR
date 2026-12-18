shader_type spatial;
// december snow round a nameplate: a few soft flakes drifting down past the plate, never over it, and a faint frost
// along its edge. sizes and speeds are counted in name heights so it scales with the plate. it all moves here, the
// cpu does nothing per frame
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

// panel half width, half height, corner radius in metres, then the height of this quad's middle over the panel's
uniform vec4 area = vec4(0.1, 0.05, 0.012, -0.06);
// the picture circle: centre x, centre y over the panel's middle, radius, all metres. then the name height in metres
uniform vec4 disc = vec4(-0.1, 0.0, 0.05, 0.06);

varying vec2 at;

void vertex() {
	at = VERTEX.xy + vec2(0.0, area.w);
}

float hash(vec2 cell, uint salt) {
	uvec2 q = uvec2(ivec2(cell) + ivec2(4096));
	uint h = (q.x * 1597334677u) ^ (q.y * 3812015801u) ^ (salt * 2654435761u);
	h = (h ^ (h >> 16u)) * 2246822519u;
	h ^= h >> 13u;
	return float(h & 65535u) / 65535.0;
}

// one layer, at most one flake to a cell. x core, y the faint cool ring that keeps a flake readable on a light room
// pixel = one screen pixel in name heights, measured in fragment() where every neighbour runs
vec2 flakes(vec2 p, float pixel, float cell, float fall, float size, float density, uint salt) {
	vec2 q = p / cell;
	q.y += TIME * fall / cell;
	float px = max(pixel / cell, 1e-5);
	vec2 id = floor(q);
	if (hash(id, salt) > density) {
		return vec2(0.0);
	}
	float phase = hash(id, salt + 1u) * 6.2831853;
	vec2 centre = vec2(hash(id, salt + 2u), hash(id, salt + 3u)) * 0.5 + 0.25;
	centre.x += sin(TIME * 0.6 + phase) * 0.12;
	float r = size * (0.7 + 0.6 * hash(id, salt + 4u)) / cell;
	float d = length(fract(q) - centre);
	// under a pixel a flake fades out instead of sparkling
	float small = clamp(r / (px * 1.5), 0.0, 1.0);
	float glow = 0.85 + 0.15 * sin(TIME * 1.7 + phase * 3.0);
	float core = (1.0 - smoothstep(r * 0.35, r + px, d)) * small * glow;
	float ring = (1.0 - smoothstep(r, r * 1.9 + px, d)) * small;
	return vec2(core, ring);
}

float rounded_box(vec2 p, vec2 half_size, float radius) {
	vec2 d = abs(p) - half_size + radius;
	return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - radius;
}

void fragment() {
	float unit = max(disc.w, 1e-4);
	vec2 p = at / unit;
	float pixel = max(fwidth(p.x), fwidth(p.y));
	// fades in just over the plate's top, out towards the bottom and the sides
	float shape = smoothstep(0.0, 0.2, UV.y) * (1.0 - smoothstep(0.5, 1.0, UV.y))
		* smoothstep(0.0, 0.14, UV.x) * (1.0 - smoothstep(0.86, 1.0, UV.x));

	// how far outside the plate, panel and picture both, in name heights. flakes only fall where this is above zero
	float edge = min(rounded_box(at, area.xy, area.z), length(at - disc.xy) - disc.z) / unit;
	float clear = smoothstep(0.0, 0.12, edge);

	vec2 near = flakes(p, pixel, 0.9, 0.3, 0.05, 0.36, 11u);
	vec2 far = flakes(p + vec2(0.37, 0.21), pixel, 0.62, 0.19, 0.032, 0.3, 29u);
	float core = max(near.x * 0.62, far.x * 0.4) * shape * clear;
	float ring = max(near.y, far.y) * 0.16 * shape * clear;

	// frost: a soft haze hugging the outline, strongest right at the edge
	float frost = (exp(-max(edge, 0.0) / 0.2) * 0.08 + exp(-abs(edge) / 0.045) * 0.1) * smoothstep(-0.02, 0.0, edge);

	vec3 snow = vec3(0.94, 0.97, 1.0);
	vec3 cool = vec3(0.3, 0.36, 0.48);
	vec3 ice = vec3(0.7, 0.84, 1.0);
	// frost under the ring under the core
	float a = frost;
	vec3 col = ice * frost;
	col = cool * ring + col * (1.0 - ring);
	a = ring + a * (1.0 - ring);
	col = snow * core + col * (1.0 - core);
	a = core + a * (1.0 - core);
	ALBEDO = col / max(a, 1e-4);
	ALPHA = clamp(a, 0.0, 1.0) * COLOR.a;
}
