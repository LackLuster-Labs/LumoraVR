shader_type spatial;
// a bare nameplate badge: the icon in its colour over a soft dark halo, so it reads on a bright room, a dark one and
// far off. the colour arrives in vertex COLOR, the quad runs SPAN times the icon so the halo has room round it
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

uniform sampler2D icon : source_color, filter_linear_mipmap, repeat_disable;

const float SPAN = 1.4;
const vec3 HALO = vec3(0.012, 0.012, 0.02);

float art(vec2 uv, float lod) {
	if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) {
		return 0.0;
	}
	return textureLod(icon, uv, lod).a;
}

void fragment() {
	vec2 uv = (UV - 0.5) * SPAN + 0.5;
	// the mip level worked out up here, the taps below sit behind a branch where the card cant take its own
	vec2 texels = vec2(textureSize(icon, 0));
	vec2 dx = dFdx(uv) * texels;
	vec2 dy = dFdy(uv) * texels;
	float lod = max(0.0, 0.5 * log2(max(dot(dx, dx), dot(dy, dy))));
	float ink = art(uv, lod) * COLOR.a;
	float halo = 0.0;
	for (int i = 0; i < 12; i++) {
		float turn = float(i) * 0.5235988;
		vec2 dir = vec2(cos(turn), sin(turn));
		halo += art(uv + dir * 0.035, lod) + art(uv + dir * 0.07, lod + 0.5) * 0.8 + art(uv + dir * 0.11, lod + 1.0) * 0.5;
	}
	float shade = clamp(halo / 6.0, 0.0, 1.0) * 0.75 * COLOR.a;
	float alpha = ink + shade * (1.0 - ink);
	ALBEDO = mix(HALO, COLOR.rgb, ink / max(alpha, 1e-4));
	ALPHA = alpha;
}
