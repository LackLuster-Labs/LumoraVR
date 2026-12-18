shader_type spatial;
// the profile picture in the nameplate's circle. cover fit and the frame sheet of a moving picture run here, so the
// frames advance with no work on the cpu. the circle itself is the mesh
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

uniform sampler2D picture : source_color, filter_linear_mipmap, repeat_disable;
// xy scale, zw offset of the cover fit inside one frame
uniform vec4 fit = vec4(1.0, 1.0, 0.0, 0.0);
// columns, rows, frames, frames a second. a rate of 0 holds the first frame
uniform vec4 sheet = vec4(1.0, 1.0, 1.0, 0.0);

void fragment() {
	vec2 uv = UV * fit.xy + fit.zw;
	float columns = max(sheet.x, 1.0);
	float rows = max(sheet.y, 1.0);
	float frames = max(sheet.z, 1.0);
	float frame = sheet.w > 0.0 ? mod(floor(TIME * sheet.w), frames) : 0.0;
	vec2 cell = vec2(mod(frame, columns), floor(frame / columns));
	vec4 tex = texture(picture, (cell + uv) / vec2(columns, rows));
	ALBEDO = tex.rgb * COLOR.rgb;
	ALPHA = tex.a * COLOR.a;
}
