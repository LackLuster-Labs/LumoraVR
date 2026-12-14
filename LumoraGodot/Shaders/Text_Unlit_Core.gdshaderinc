#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif

uniform vec4 albedo_color : source_color = vec4(1.0);
// plain bilinear, no mips, no aniso. mip selection at glancing angles wrecks glyph alpha, see UI_Text.gdshader -xlinka
uniform sampler2D albedo_texture : filter_linear, repeat_disable;
uniform bool use_albedo_texture = true;
uniform bool use_vertex_color = true;

uniform vec2 uv_scale = vec2(1.0);
uniform vec2 uv_offset = vec2(0.0);

// MSDF field span in atlas texels (font's msdf_pixel_range), set by the material from the atlas
// drives the screen-space edge width in the MSDF branch -xlinka
uniform float pixel_range = 8.0;
uniform float coverage_gamma : hint_range(0.5, 2.0) = 0.9;
// atlas is MSDF (RGB, opaque alpha) OR coverage (alpha). labels share the Helio atlas, branch per material
// MSDF uses median(RGB), coverage alpha. reading alpha on MSDF fills the whole bloody quad solid. set from
// atlas.IsMSDF - xlinka
uniform bool use_msdf = false;

// outline ring outside the face for floating text, thickness in atlas texels, 0 = off
// face draws over the ring, so a near-zero alpha face leaves the glyph hollow
uniform vec4 outline_color : source_color = vec4(0.0);
uniform float outline_thickness = 0.0;
// face edge shift in atlas texels (+ bolder, - thinner) and extra edge softening in texels
// distance-field atlases only, coverage has no distance to move
uniform float face_dilate = 0.0;
uniform float face_softness = 0.0;
// fill for the glyph quad outside the letter, tinted by vertex colour like the face
// off = edge fades out in the face colour. distance-field atlases only
uniform bool use_background_color = false;
uniform vec4 background_color : source_color = vec4(0.0);

// Text-space clock keeps the highlight aligned in mirrors and cameras; 0 disables it.
uniform float shimmer = 0.0;
uniform vec4 shimmer_color : source_color = vec4(1.0);

// smoothstep across the half-coverage threshold with fwidth, edge stays ~1px in screen space at any distance -xlinka
uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;
uniform bool alpha_clip = true;

uniform bool rect_clip = false;
uniform vec4 rect = vec4(0.0);

uniform int color_mask = 15;
uniform int stencil_comparison = 8;
uniform int stencil_operation = 0;
uniform int stencil_id = 0;
uniform int stencil_write_mask = 255;
uniform int stencil_read_mask = 255;
uniform int z_write = 0;
uniform int z_test = 4;

varying vec2 local_pos;
// per-glyph bold edge push from UV2.x, in distance-field units, 0 for regular text
varying float glyph_dilate;

float rect_alpha(vec2 pos, vec4 clip_rect) {
	vec2 edge = max(fwidth(pos), vec2(0.0001));
	float left = smoothstep(clip_rect.x - edge.x, clip_rect.x + edge.x, pos.x);
	float bottom = smoothstep(clip_rect.y - edge.y, clip_rect.y + edge.y, pos.y);
	float right = 1.0 - smoothstep(clip_rect.z - edge.x, clip_rect.z + edge.x, pos.x);
	float top = 1.0 - smoothstep(clip_rect.w - edge.y, clip_rect.w + edge.y, pos.y);
	return clamp(left * bottom * right * top, 0.0, 1.0);
}

float median3(float a, float b, float c) {
	return max(min(a, b), min(max(a, b), c));
}

// screen pixels pixel_range covers at this fragment, keeps the smoothstep edge ~1px at any size or angle
// that's what keeps world MSDF text crisp without mips, same as UI_Text -xlinka
float msdf_screen_range(vec2 uv) {
	vec2 unit_range = vec2(pixel_range) / vec2(textureSize(albedo_texture, 0));
	vec2 screen_tex_size = vec2(1.0) / max(fwidth(uv), vec2(1e-6));
	return max(0.5 * dot(unit_range, screen_tex_size), 1.0);
}

// four samples once a pixel spans more than two atlas texels, same as UI_Text.gdshader -xlinka
float msdf_face(vec2 uv, float edge, float aa, float softness) {
	vec2 dx = dFdx(uv);
	vec2 dy = dFdy(uv);
	vec2 atlas = vec2(textureSize(albedo_texture, 0));
	if (max(length(dx * atlas), length(dy * atlas)) < 2.0) {
		vec3 m = textureLod(albedo_texture, uv, 0.0).rgb;
		return clamp((median3(m.r, m.g, m.b) - edge) / (aa + softness) + 0.5, 0.0, 1.0);
	}
	float spread = aa * 0.5 + softness;
	vec3 a = textureLod(albedo_texture, uv + dx * 0.125 + dy * 0.375, 0.0).rgb;
	vec3 b = textureLod(albedo_texture, uv - dx * 0.125 - dy * 0.375, 0.0).rgb;
	vec3 c = textureLod(albedo_texture, uv + dx * 0.375 - dy * 0.125, 0.0).rgb;
	vec3 d = textureLod(albedo_texture, uv - dx * 0.375 + dy * 0.125, 0.0).rgb;
	return 0.25 * (clamp((median3(a.r, a.g, a.b) - edge) / spread + 0.5, 0.0, 1.0)
		+ clamp((median3(b.r, b.g, b.b) - edge) / spread + 0.5, 0.0, 1.0)
		+ clamp((median3(c.r, c.g, c.b) - edge) / spread + 0.5, 0.0, 1.0)
		+ clamp((median3(d.r, d.g, d.b) - edge) / spread + 0.5, 0.0, 1.0));
}

void vertex() {
	local_pos = VERTEX.xy;
	glyph_dilate = UV2.x;
	UV = UV * uv_scale + uv_offset;
}

void fragment() {
	float clip_alpha = rect_clip ? rect_alpha(local_pos, rect) : 1.0;

	vec4 out_color = albedo_color;
	if (use_vertex_color) {
		out_color *= COLOR;
	}

	
	float shape = 1.0;
	if (use_msdf) {
		// coverage from the median of the 3 MSDF channels, AA in screen space so the edge stays ~1px at any size
		// alpha is opaque on an MSDF atlas, the texture().a path below would fill the whole quad solid -xlinka
		float range_px = max(pixel_range, 0.0001);
		// atlas texel shifts divide by pixel_range keep max(dilate, 0) + ring <= 0.35
		// push the outline further and it spills into the bloody quad padding - xlinka
		float dilate = clamp(face_dilate / range_px + glyph_dilate, -0.45, 0.3);
		float ring = clamp(outline_thickness / range_px, 0.0, 0.35 - max(dilate, 0.0));
		float aa = 1.0 / msdf_screen_range(UV);
		float softness = max(face_softness, 0.0) / range_px;
		float face_edge = 0.5 - dilate;
		float face = msdf_face(UV, face_edge, aa, softness);
		shape = face;

		if (outline_thickness > 0.0) {
			float outer = msdf_face(UV, face_edge - ring, aa, softness);
			shape = outer;
			// face colour inside the face, outline colour in the ring, alpha follows whichever shows
			// so a near-zero alpha face leaves an outlined glyph hollow -xlinka
			vec4 ringed = mix(out_color, outline_color, 1.0 - face);
			out_color = vec4(ringed.rgb, ringed.a * outer);
		} else {
			out_color.a *= face;
		}

		if (use_background_color) {
			vec4 bg = use_vertex_color ? background_color * COLOR : background_color;
			out_color = vec4(mix(bg.rgb, out_color.rgb, shape), out_color.a + bg.a * (1.0 - shape));
		}
	} else {
		float coverage = 1.0;
		if (use_albedo_texture) {
			coverage = texture(albedo_texture, UV).a;
			coverage = pow(clamp(coverage, 0.0, 1.0), coverage_gamma);
			// crisp on raw glyph coverage before the colour, same as UI_Text.gdshader -xlinka
			if (alpha_clip) {
				float width = max(fwidth(coverage), 0.001);
				coverage *= smoothstep(alpha_cutoff - width, alpha_cutoff + width, coverage);
			}
		}
		out_color.a *= coverage;

		// outline post-step, fills the dilated ring with outline_color, face untouched (face_a wins where the glyph is solid)
		if (outline_thickness > 0.0 && use_albedo_texture) {
			vec2 ts = outline_thickness / vec2(textureSize(albedo_texture, 0));
			float dil = 0.0;
			dil = max(dil, texture(albedo_texture, UV + vec2(ts.x, 0.0)).a);
			dil = max(dil, texture(albedo_texture, UV + vec2(-ts.x, 0.0)).a);
			dil = max(dil, texture(albedo_texture, UV + vec2(0.0, ts.y)).a);
			dil = max(dil, texture(albedo_texture, UV + vec2(0.0, -ts.y)).a);
			dil = max(dil, texture(albedo_texture, UV + ts).a);
			dil = max(dil, texture(albedo_texture, UV - ts).a);
			dil = max(dil, texture(albedo_texture, UV + vec2(ts.x, -ts.y)).a);
			dil = max(dil, texture(albedo_texture, UV + vec2(-ts.x, ts.y)).a);
			float out_a = pow(clamp(dil, 0.0, 1.0), coverage_gamma) * outline_color.a;
			float face_a = out_color.a;
			float comb_a = max(face_a, out_a);
			vec3 comb_rgb = mix(outline_color.rgb, out_color.rgb, face_a / max(comb_a, 0.0001));
			out_color = vec4(comb_rgb, comb_a);
		}
		shape = out_color.a;
	}

	out_color.a *= clip_alpha;

	if (shimmer > 0.0) {
		// Sweep extends beyond both ends so letters remain unlit between passes.
		float sweep = fract(TIME * 0.4) * 1.6 - 0.8;
		float d = (local_pos.x + local_pos.y * 0.5 - sweep) / 0.06;
		float band = exp(-d * d);
		out_color.rgb = mix(out_color.rgb, shimmer_color.rgb, clamp(band * shimmer, 0.0, 1.0) * 0.75);
	}

#ifdef TEXT_STAMP
	if (shape * clip_alpha < 0.5) {
		discard;
	}
#endif

	if ((color_mask % 2) == 0) out_color.r = 0.0;
	if (((color_mask / 2) % 2) == 0) out_color.g = 0.0;
	if (((color_mask / 4) % 2) == 0) out_color.b = 0.0;
	if (((color_mask / 8) % 2) == 0) out_color.a = 0.0;

#if !defined(TEXT_STAMP) && !defined(TEXT_HIDDEN)
	// empty atlas padding and glyph holes must not write depth, partial edge pixels stay blended
	// stencil-only text uses the shape test above even when its colour is invisible
	if (out_color.a <= 0.001) {
		discard;
	}
#endif

	ALBEDO = out_color.rgb;
#ifdef TEXT_HIDDEN
	ALPHA = 0.0;
#else
	ALPHA = out_color.a;
#endif
#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}
