// control_map0 RGBA weights layers 0-3, control_map1 weights 4-7. Zero-share layers skip sampling; all use shared gradients. Smoothness multiplies albedo alpha.

#include "res://Shaders/PBS_Surface_Common.gdshaderinc"

uniform sampler2D control_map0 : filter_linear_mipmap, repeat_disable;
uniform sampler2D control_map1 : filter_linear_mipmap, repeat_disable;
uniform bool use_control_map0 = false;
uniform bool use_control_map1 = false;
uniform vec4 control_tiling = vec4(1.0, 1.0, 0.0, 0.0);

uniform sampler2D layer_texture0 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal0 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture0 = false;
uniform bool use_layer_normal0 = false;
uniform vec4 layer_tint0 : source_color = vec4(1.0);
uniform vec4 layer_tiling0 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale0 = 1.0;
uniform float layer_metallic0 = 0.0;
uniform float layer_smoothness0 = 0.0;

uniform sampler2D layer_texture1 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal1 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture1 = false;
uniform bool use_layer_normal1 = false;
uniform vec4 layer_tint1 : source_color = vec4(1.0);
uniform vec4 layer_tiling1 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale1 = 1.0;
uniform float layer_metallic1 = 0.0;
uniform float layer_smoothness1 = 0.0;

uniform sampler2D layer_texture2 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal2 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture2 = false;
uniform bool use_layer_normal2 = false;
uniform vec4 layer_tint2 : source_color = vec4(1.0);
uniform vec4 layer_tiling2 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale2 = 1.0;
uniform float layer_metallic2 = 0.0;
uniform float layer_smoothness2 = 0.0;

uniform sampler2D layer_texture3 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal3 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture3 = false;
uniform bool use_layer_normal3 = false;
uniform vec4 layer_tint3 : source_color = vec4(1.0);
uniform vec4 layer_tiling3 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale3 = 1.0;
uniform float layer_metallic3 = 0.0;
uniform float layer_smoothness3 = 0.0;

uniform sampler2D layer_texture4 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal4 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture4 = false;
uniform bool use_layer_normal4 = false;
uniform vec4 layer_tint4 : source_color = vec4(1.0);
uniform vec4 layer_tiling4 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale4 = 1.0;
uniform float layer_metallic4 = 0.0;
uniform float layer_smoothness4 = 0.0;

uniform sampler2D layer_texture5 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal5 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture5 = false;
uniform bool use_layer_normal5 = false;
uniform vec4 layer_tint5 : source_color = vec4(1.0);
uniform vec4 layer_tiling5 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale5 = 1.0;
uniform float layer_metallic5 = 0.0;
uniform float layer_smoothness5 = 0.0;

uniform sampler2D layer_texture6 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal6 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture6 = false;
uniform bool use_layer_normal6 = false;
uniform vec4 layer_tint6 : source_color = vec4(1.0);
uniform vec4 layer_tiling6 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale6 = 1.0;
uniform float layer_metallic6 = 0.0;
uniform float layer_smoothness6 = 0.0;

uniform sampler2D layer_texture7 : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D layer_normal7 : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_layer_texture7 = false;
uniform bool use_layer_normal7 = false;
uniform vec4 layer_tint7 : source_color = vec4(1.0);
uniform vec4 layer_tiling7 = vec4(1.0, 1.0, 0.0, 0.0);
uniform float layer_normal_scale7 = 1.0;
uniform float layer_metallic7 = 0.0;
uniform float layer_smoothness7 = 0.0;

void terrain_layer(sampler2D albedo_map, sampler2D normal_map, bool has_albedo, bool has_normal, float share, vec4 tint, vec4 tiling, float normal_scale,
		float metal, float smooth_scale, vec2 uv, vec2 ddx_uv, vec2 ddy_uv, inout vec3 albedo, inout vec3 normal, inout float metallic, inout float smoothness) {
	vec2 layer_uv = uv * tiling.xy + tiling.zw;
	vec2 ddx_layer = ddx_uv * tiling.xy;
	vec2 ddy_layer = ddy_uv * tiling.xy;
	vec4 c = tint;
	if (has_albedo) {
		c *= textureGrad(albedo_map, layer_uv, ddx_layer, ddy_layer);
	}
	albedo += c.rgb * share;
	metallic += metal * share;
	smoothness += smooth_scale * c.a * share;
	vec3 n = vec3(0.0, 0.0, 1.0);
	if (has_normal) {
		n = pbs_unpack_normal(textureGrad(normal_map, layer_uv, ddx_layer, ddy_layer), normal_scale);
	}
	normal += n * share;
}

void fragment() {
	vec2 control_uv = UV * control_tiling.xy + control_tiling.zw;
	vec4 w0 = use_control_map0 ? texture(control_map0, control_uv) : vec4(1.0, 0.0, 0.0, 0.0);
	vec4 w1 = use_control_map1 ? texture(control_map1, control_uv) : vec4(0.0);
	float total = max(w0.x + w0.y + w0.z + w0.w + w1.x + w1.y + w1.z + w1.w, 1e-5);
	w0 /= total;
	w1 /= total;

	vec2 ddx_uv = dFdx(UV);
	vec2 ddy_uv = dFdy(UV);
	vec3 pbs_albedo = vec3(0.0);
	vec3 pbs_normal = vec3(0.0);
	float pbs_metallic = 0.0;
	float pbs_smoothness = 0.0;
	if (w0.x > 0.004) { terrain_layer(layer_texture0, layer_normal0, use_layer_texture0, use_layer_normal0, w0.x, layer_tint0, layer_tiling0, layer_normal_scale0, layer_metallic0, layer_smoothness0, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w0.y > 0.004) { terrain_layer(layer_texture1, layer_normal1, use_layer_texture1, use_layer_normal1, w0.y, layer_tint1, layer_tiling1, layer_normal_scale1, layer_metallic1, layer_smoothness1, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w0.z > 0.004) { terrain_layer(layer_texture2, layer_normal2, use_layer_texture2, use_layer_normal2, w0.z, layer_tint2, layer_tiling2, layer_normal_scale2, layer_metallic2, layer_smoothness2, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w0.w > 0.004) { terrain_layer(layer_texture3, layer_normal3, use_layer_texture3, use_layer_normal3, w0.w, layer_tint3, layer_tiling3, layer_normal_scale3, layer_metallic3, layer_smoothness3, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w1.x > 0.004) { terrain_layer(layer_texture4, layer_normal4, use_layer_texture4, use_layer_normal4, w1.x, layer_tint4, layer_tiling4, layer_normal_scale4, layer_metallic4, layer_smoothness4, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w1.y > 0.004) { terrain_layer(layer_texture5, layer_normal5, use_layer_texture5, use_layer_normal5, w1.y, layer_tint5, layer_tiling5, layer_normal_scale5, layer_metallic5, layer_smoothness5, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w1.z > 0.004) { terrain_layer(layer_texture6, layer_normal6, use_layer_texture6, use_layer_normal6, w1.z, layer_tint6, layer_tiling6, layer_normal_scale6, layer_metallic6, layer_smoothness6, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	if (w1.w > 0.004) { terrain_layer(layer_texture7, layer_normal7, use_layer_texture7, use_layer_normal7, w1.w, layer_tint7, layer_tiling7, layer_normal_scale7, layer_metallic7, layer_smoothness7, UV, ddx_uv, ddy_uv, pbs_albedo, pbs_normal, pbs_metallic, pbs_smoothness); }
	pbs_normal = normalize(pbs_normal);

	float pbs_alpha = 1.0;
	vec3 pbs_emission = vec3(0.0);
	bool pbs_use_normal = true;
	bool pbs_use_occlusion = false;
	float pbs_occlusion = 1.0;

#include "res://Shaders/PBS_Surface_Write.gdshaderinc"
}
