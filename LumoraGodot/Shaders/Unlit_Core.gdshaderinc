#include "res://Shaders/PolarUV.gdshaderinc"
#include "res://Shaders/VertexColorSpace.gdshaderinc"
#include "res://Shaders/MeshUV.gdshaderinc"
#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif

uniform vec4 albedo_color : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap, repeat_enable;
uniform bool use_albedo_texture = false;

uniform vec2 uv_scale = vec2(1.0);
uniform vec2 uv_offset = vec2(0.0);
uniform int texture_uv : hint_enum("UV1", "UV2", "UV3", "UV4") = 0;
uniform bool use_vertex_color = false;

// the blend comes from the file. UNLIT_CUTOUT discards under the cutoff, UNLIT_BLEND writes alpha, UNLIT_ADDITIVE and
// UNLIT_MULTIPLY lay colour over whats behind. with none of them the surface stays opaque and writes no alpha, which
// keeps it in the opaque pass
uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;

// stereo frame = both eyes in one texture, each eye gets its own window
// while on, the pair REPLACES uv_scale/uv_offset, one transform not two multiplied -xlinka
uniform bool stereo_texture_transform = false;
uniform vec2 left_eye_texture_scale = vec2(1.0);
uniform vec2 left_eye_texture_offset = vec2(0.0);
uniform vec2 right_eye_texture_scale = vec2(1.0);
uniform vec2 right_eye_texture_offset = vec2(0.0);

// mask factor = (r + g + b) / 3 * a. mask_mode 0 scales alpha by it, 1 cuts where it's under alpha_cutoff
// sampled at the mesh UV with its own tiling, not the main texture's
uniform sampler2D mask_texture : source_color, filter_linear_mipmap, repeat_enable;
uniform bool use_mask_texture = false;
uniform vec2 mask_scale = vec2(1.0);
uniform vec2 mask_offset = vec2(0.0);
uniform int mask_mode = 0;

// offsets the main texture lookup by this texture's RG times offset_magnitude
// green pushes UP the picture, so it subtracts from our top-down V
uniform sampler2D offset_texture : filter_linear_mipmap, repeat_enable;
uniform bool use_offset_texture = false;
uniform vec2 offset_magnitude = vec2(0.0);
uniform vec2 offset_texture_scale = vec2(1.0);
uniform vec2 offset_texture_offset = vec2(0.0);

uniform bool polar_mapping = false;
uniform float polar_power = 1.0;

// show a normal map as its encoded colour, tangent normal remapped -1..1 to 0..1, alpha forced to 1
uniform bool decode_as_normal_map = false;

#ifdef BILLBOARD
// half width and height of the quad, metres before object scale
uniform vec2 billboard_size = vec2(0.005);
uniform bool use_per_billboard_scale = false;
uniform bool use_per_billboard_rotation = false;
uniform bool use_per_billboard_uv = false;
#endif

void vertex() {
	lm_uv34 = CUSTOM1;
#ifdef BILLBOARD
	// mesh sends each point 4 times, corners (0,0) (1,0) (1,1) (0,1), corner read off the vertex index
	// CUSTOM0 = width scale, height scale, roll, W 1 marks a point, triangles have no W and fold to nothing
	// UV atlas centre, UV2 cell size. faces camera POSITION with world up so both eyes see one quad
	// size follows object scale along X. output is view space so the variant also skips godots vertex transform -xlinka
	int corner = VERTEX_ID & 3;
	vec2 q = vec2(corner == 1 || corner == 2 ? 1.0 : 0.0, corner >= 2 ? 1.0 : 0.0);
	vec3 centre = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 forward = normalize(centre - CAMERA_POSITION_WORLD);
	vec3 right = cross(forward, vec3(0.0, 1.0, 0.0));
	right = dot(right, right) > 1e-10 ? normalize(right) : vec3(1.0, 0.0, 0.0);
	vec3 up = cross(right, forward);
	if (use_per_billboard_rotation) {
		float c = cos(CUSTOM0.z);
		float s = sin(CUSTOM0.z);
		vec3 turned_right = c * right - s * up;
		up = s * right + c * up;
		right = turned_right;
	}
	vec2 size = billboard_size * length(MODEL_MATRIX[0].xyz);
	if (use_per_billboard_scale) {
		size *= CUSTOM0.xy;
	}
	vec3 world = centre + right * ((q.x * 2.0 - 1.0) * size.x) + up * ((q.y * 2.0 - 1.0) * size.y);
	VERTEX = CUSTOM0.w > 0.5 ? (VIEW_MATRIX * vec4(world, 1.0)).xyz : vec3(0.0);
	NORMAL = normalize(mat3(VIEW_MATRIX) * -forward);
	vec2 quad_uv = vec2(q.x, 1.0 - q.y);
	UV = use_per_billboard_uv ? UV + UV2 * (quad_uv - 0.5) : quad_uv;
#endif
	COLOR = vertex_color_encode(COLOR);
}

void fragment() {
	vec2 st_scale = uv_scale;
	vec2 st_offset = uv_offset;
	if (stereo_texture_transform) {
		st_scale = int(VIEW_INDEX) == 0 ? left_eye_texture_scale : right_eye_texture_scale;
		st_offset = int(VIEW_INDEX) == 0 ? left_eye_texture_offset : right_eye_texture_offset;
	}

	vec4 tex = vec4(1.0);
	vec2 texture_uvs = mesh_uv(texture_uv, UV, UV2, lm_uv34);
	if (use_albedo_texture) {
		vec2 shift = vec2(0.0);
		if (use_offset_texture) {
			shift = texture(offset_texture, UV * offset_texture_scale + offset_texture_offset).xy * offset_magnitude;
		}
		if (polar_mapping) {
			vec2 grad_x;
			vec2 grad_y;
			vec2 p = polar_transform(polar_uv(texture_uvs, polar_power), st_scale, st_offset, grad_x, grad_y);
			tex = polar_sample(albedo_texture, p + shift, grad_x, grad_y);
		} else {
			tex = texture(albedo_texture, texture_uvs * st_scale + st_offset + vec2(shift.x, -shift.y));
		}
		if (decode_as_normal_map) {
			// sampler decodes sRGB on the way in, a normal map is data so undo that first
			vec2 xy = encode_srgb(tex.rgb).rg * 2.0 - 1.0;
			vec3 n = vec3(xy, sqrt(clamp(1.0 - dot(xy, xy), 0.0, 1.0)));
			tex = vec4(n * 0.5 + 0.5, 1.0);
		}
	}
	vec4 out_color = albedo_color * tex;

	bool mask_clips = false;
	if (use_mask_texture) {
		vec4 m = texture(mask_texture, UV * mask_scale + mask_offset);
		float factor = (m.r + m.g + m.b) * 0.3333333 * m.a;
		if (mask_mode == 1) {
			mask_clips = true;
			if (factor - alpha_cutoff <= 0.0) {
				discard;
			}
		} else {
			out_color.a *= factor;
		}
	}

	if (use_vertex_color) {
		out_color *= vertex_color_decode(COLOR);
	}

#ifdef UNLIT_CUTOUT
	// a clipping mask is already the cutout, testing alpha on top would cut twice
	if (!mask_clips && out_color.a < alpha_cutoff) {
		discard;
	}
#endif

#if defined(UNLIT_ADDITIVE)
	// alpha scales the contribution, black adds nothing
	ALBEDO = out_color.rgb * out_color.a;
	ALPHA = 1.0;
#elif defined(UNLIT_MULTIPLY)
	// multiply blend scales what is behind by this colour, alpha plays no part
	ALBEDO = out_color.rgb;
	ALPHA = 1.0;
#elif defined(UNLIT_BLEND)
	ALBEDO = out_color.rgb;
	ALPHA = out_color.a;
#else
	ALBEDO = out_color.rgb;
#ifdef TRANSPARENT_PASS
	// a copy lifted into the transparent pass (OverlayShaders) still has to draw solid
	ALPHA = 1.0;
#endif
#endif

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}
