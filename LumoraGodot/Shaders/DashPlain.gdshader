shader_type spatial;
render_mode unshaded, blend_mix, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
// the simple menu's panel as it was captured. no blur and no glass, and the room behind is never read - xlinka
uniform sampler2D dash_tex : source_color, filter_linear, repeat_disable;

void fragment() {
	vec4 dash = texture(dash_tex, UV);
	if (dash.a <= 0.001) {
		discard;
	}
	// the capture colour is premultiplied by alpha, divide it back out
	ALBEDO = dash.rgb / dash.a;
	ALPHA = dash.a;
}
