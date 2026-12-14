

#include "res://Shaders/PBS_Surface_Common.gdshaderinc"

uniform vec4 albedo_color : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_albedo_texture = false;
uniform vec2 texture_scale = vec2(1.0);
uniform vec2 texture_offset = vec2(0.0);
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale = 1.0;
uniform float smoothness = 0.1;
uniform float translucency = 0.5;
// Disabling normal flips preserves authored upward grass normals on both faces.
uniform bool flip_back_normals = false;

void fragment() {
	if (!flip_back_normals && !FRONT_FACING) {
		NORMAL = -NORMAL;
	}
	vec2 uv = UV * texture_scale + texture_offset;
	vec4 base = albedo_color;
	if (use_albedo_texture) {
		base *= texture(albedo_texture, uv);
	}
	vec3 pbs_albedo = base.rgb;
	float pbs_alpha = base.a;
	bool pbs_use_normal = use_normal_map;
	vec3 pbs_normal = use_normal_map ? pbs_unpack_normal(texture(normal_map, uv), normal_scale) : vec3(0.0, 0.0, 1.0);
	vec3 pbs_emission = vec3(0.0);
	bool pbs_use_occlusion = false;
	float pbs_occlusion = 1.0;
	float pbs_metallic = 0.0;
	float pbs_smoothness = smoothness;
	BACKLIGHT = pbs_albedo * translucency;

#include "res://Shaders/PBS_Surface_Write.gdshaderinc"

	// Suppress specular when viewing against the authored normal to avoid bright grazing lobes.
	SPECULAR = 0.5 * smoothstep(0.0, 0.2, dot(NORMAL, VIEW));
}
