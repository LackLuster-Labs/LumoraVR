uniform vec4 outline_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
// metres in MODEL space, scales with the slot. useful range is millimetres, 0.1 extrudes a ten centimetre shell
uniform float outline_width : hint_range(0.0, 0.005) = 0.0;
// scales width per vertex and gates where the outline shows
uniform sampler2D outline_mask : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_outline_mask = false;
// surface albedo texture on its own tiling, for outlines tinted by the albedo
uniform sampler2D outline_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_outline_texture = false;
uniform vec2 outline_texture_scale = vec2(1.0);
uniform vec2 outline_texture_offset = vec2(0.0);

#ifdef OUTLINE_LIT
varying vec3 shell_normal;
#endif

void vertex() {
	vec3 view_pos = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 view_normal = normalize(MODELVIEW_NORMAL_MATRIX * NORMAL);
	float authored_width = outline_width * length((MODELVIEW_MATRIX * vec4(normalize(NORMAL), 0.0)).xyz);
	float pixel_size = 2.0 * max(-view_pos.z, 0.01) / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float width = min(authored_width, min(0.002, 1.5 * pixel_size));
	if (use_outline_mask) {
		width *= textureLod(outline_mask, UV, 0.0).r;
	}
	view_pos += view_normal * width;
	POSITION = PROJECTION_MATRIX * vec4(view_pos, 1.0);
	// zero width = no hull. all corners on one point outside the view rasterise nothing, a discard would still shade
	// every back-face pixel in every pass -xlinka
	if (outline_width <= 0.0) {
		POSITION = vec4(2.0, 2.0, 2.0, 1.0);
	}
#ifdef OUTLINE_LIT
	shell_normal = view_normal;
#endif
}

void fragment() {
	
	if (use_outline_mask && texture(outline_mask, UV).r < 0.5) {
		discard;
	}
	ALBEDO = outline_color.rgb;
	if (use_outline_texture) {
		ALBEDO *= texture(outline_texture, UV * outline_texture_scale + outline_texture_offset).rgb;
	}
#ifdef TRANSPARENT_PASS
	// a hull reading the stencil has to be in the alpha pass to get tested, still drawn solid - xlinka
	ALPHA = 1.0;
#endif
#ifdef OUTLINE_LIT
	// the visible shell faces away from the viewer, light it by its real facing, not the flipped back-face normal
	NORMAL = normalize(shell_normal);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
#endif
}

#ifdef OUTLINE_LIT
// shadowed light on the shell only, no highlight. LIGHT_COLOR comes in scaled by PI
void light() {
	DIFFUSE_LIGHT += LIGHT_COLOR * clamp(ATTENUATION * dot(NORMAL, LIGHT), 0.0, 1.0) / PI;
}
#endif
