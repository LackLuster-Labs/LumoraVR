#include "res://Shaders/PBS_Surface_Common.gdshaderinc"

uniform vec4 albedo_color : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_albedo_texture = false;
uniform vec2 texture_scale = vec2(1.0);
uniform vec2 texture_offset = vec2(0.0);
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale = 1.0;
uniform float metallic = 0.0;
uniform float smoothness = 0.25;

uniform vec4 cover_color : source_color = vec4(1.0);
uniform sampler2D cover_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_cover_texture = false;
uniform sampler2D cover_normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_cover_normal_map = false;

uniform float cover_tiling = 8.0;
uniform float cover_amount = 1.0;
// where a surface tilted from straight up starts and finishes being covered, as the height of its normal
uniform float cover_from = 0.5;
uniform float cover_to = 0.9;

// read as plain numbers, not colour, 0.5 leaves the surface as is
uniform sampler2D grain_texture : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_grain_texture = false;
// repeats per metre
uniform float grain_tiling = 0.2;

varying vec3 world_position;
varying vec3 world_face;

void vertex() {
	world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_face = MODEL_NORMAL_MATRIX * NORMAL;
}

void fragment() {
	vec2 uv = UV * texture_scale + texture_offset;
	vec4 base = albedo_color;
	if (use_albedo_texture) {
		base *= texture(albedo_texture, uv);
	}
	vec3 surface_normal = use_normal_map ? pbs_unpack_normal(texture(normal_map, uv), normal_scale) : vec3(0.0, 0.0, 1.0);

	vec3 relief = TANGENT * surface_normal.x + BINORMAL * surface_normal.y + NORMAL * surface_normal.z;
	vec3 world_normal = normalize(mat3(INV_VIEW_MATRIX) * relief);
	float cover = smoothstep(cover_from, cover_to, world_normal.y) * cover_amount;
	vec2 cover_uv = UV * cover_tiling;
	vec3 over = cover_color.rgb;
	if (use_cover_texture) {
		over *= texture(cover_texture, cover_uv).rgb;
	}
	vec3 bare = base.rgb;
	if (use_grain_texture) {
		vec3 share = abs(normalize(world_face));
		share /= share.x + share.y + share.z;
		vec3 p = world_position * grain_tiling;
		vec3 grain = texture(grain_texture, p.zy).rgb * share.x + texture(grain_texture, p.xz).rgb * share.y + texture(grain_texture, p.xy).rgb * share.z;
		bare = mix(2.0 * bare * grain, 1.0 - 2.0 * (1.0 - bare) * (1.0 - grain), step(vec3(0.5), bare));
	}
	vec3 pbs_albedo = mix(bare, over, cover);
	vec3 pbs_normal = surface_normal;
	if (use_cover_normal_map) {
		pbs_normal = normalize(mix(surface_normal, pbs_unpack_normal(texture(cover_normal_map, cover_uv), 1.0), cover));
	}
	bool pbs_use_normal = use_normal_map || use_cover_normal_map;
	float pbs_alpha = 1.0;
	vec3 pbs_emission = vec3(0.0);
	bool pbs_use_occlusion = false;
	float pbs_occlusion = 1.0;
	float pbs_metallic = metallic;
	float pbs_smoothness = smoothness * (1.0 - cover);

#include "res://Shaders/PBS_Surface_Write.gdshaderinc"
}
