// MIND THE MATRIX ORDER. levels_r, levels_g, levels_b are ROWS and GLSL's mat3(a, b, c) takes fucking COLUMNS
// and gives the transpose, so each channel is its own row dotted with the input -xlinka

#include "res://Shaders/ScreenFilter_Raster.gdshaderinc"

// one matrix row per output channel, xyz weights the incoming rgb, w is a flat offset added after
uniform vec4 levels_r = vec4(1.0, 0.0, 0.0, 0.0);
uniform vec4 levels_g = vec4(0.0, 1.0, 0.0, 0.0);
uniform vec4 levels_b = vec4(0.0, 0.0, 1.0, 0.0);

uniform vec3 clamp_min = vec3(0.0);
uniform vec3 clamp_max = vec3(2.0);

// the lens can still carry its own tint and fade over the filtered result
uniform vec4 tint : source_color = vec4(1.0);

void fragment() {
	if (filter_skipped(FRONT_FACING)) {
		discard;
	}

	vec3 behind = texture(screen_behind, SCREEN_UV).rgb;
	vec3 c = behind;

	c = vec3(
		dot(levels_r.xyz, c) + levels_r.w,
		dot(levels_g.xyz, c) + levels_g.w,
		dot(levels_b.xyz, c) + levels_b.w);

	c = clamp(c, clamp_min, clamp_max);

	ALBEDO = filter_output(c * tint.rgb, behind);
	ALPHA = tint.a * filter_output_alpha();
}
