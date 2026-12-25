shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
// the simple menu on a panel of its own, as captured. its back is one solid colour, a hand turns it round and mirrored
// text looks broken - xlinka
uniform sampler2D dash_tex : source_color, filter_linear, repeat_disable;
uniform vec4 backing_color : source_color = vec4(0.110, 0.104, 0.157, 1.0);

void fragment() {
	vec4 dash = texture(dash_tex, UV);
	if (dash.a <= 0.001) {
		discard;
	}
	// the capture colour is premultiplied by alpha, divide it back out
	ALBEDO = FRONT_FACING ? dash.rgb / dash.a : backing_color.rgb;
	ALPHA = dash.a;
}
