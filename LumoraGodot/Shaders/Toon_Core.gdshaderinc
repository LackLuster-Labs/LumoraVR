#if CURRENT_RENDERER == RENDERER_MOBILE
// mobile skips the alpha prepass here, leaving even solid faces in triangle order
render_mode depth_draw_always;
#endif

uniform vec4 albedo_color : source_color = vec4(1.0);
uniform sampler2D albedo_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_albedo_texture = false;
uniform vec2 texture_scale = vec2(1.0);
uniform vec2 texture_offset = vec2(0.0);

uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_normal_map = false;
uniform float normal_scale : hint_range(0.0, 4.0) = 1.0;

// wrapped N.L is the ramp U, the ramp replaces the two-tone fallback and its texels are the light response
uniform sampler2D shadow_ramp : source_color, filter_linear, repeat_disable;
uniform bool use_shadow_ramp = false;
uniform vec4 light_tint : source_color = vec4(1.0);
uniform vec4 shadow_tint : source_color = vec4(0.42, 0.45, 0.58, 1.0);
uniform float shadow_boundary : hint_range(0.0, 1.0) = 0.5;
uniform float shadow_softness : hint_range(0.001, 0.5) = 0.05;

uniform vec4 rim_color : source_color = vec4(0.0);
uniform float rim_power : hint_range(0.5, 16.0) = 4.0;
uniform float rim_boundary : hint_range(0.0, 1.0) = 0.0;

// indexed by view-space normal, highlight follows the camera
uniform sampler2D matcap_texture : source_color, filter_linear_mipmap, repeat_disable;
uniform bool use_matcap_texture = false;
uniform float matcap_strength : hint_range(0.0, 1.0) = 1.0;
uniform bool matcap_additive = true;

uniform vec4 emission_color : source_color = vec4(0.0);
uniform sampler2D emission_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_emission_map = false;
uniform float emission_strength : hint_range(0.0, 16.0) = 1.0;

uniform float metallic : hint_range(0.0, 1.0) = 0.0;
uniform float smoothness : hint_range(0.0, 1.0) = 0.0;
// glTF packing like imports carry, metallic in B, roughness in G
uniform sampler2D metallic_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool use_metallic_map = false;

// 0 opaque, 1 cutout, 2 blend
uniform int alpha_mode : hint_range(0, 2) = 0;
uniform float alpha_cutoff : hint_range(0.0, 1.0) = 0.5;

void vertex() {
	UV = UV * texture_scale + texture_offset;
}

void fragment() {
	vec4 base = albedo_color;
	if (use_albedo_texture) {
		base *= texture(albedo_texture, UV);
	}
	if (alpha_mode == 1 && base.a < alpha_cutoff) {
		discard;
	}
#if CURRENT_RENDERER == RENDERER_MOBILE
	if (alpha_mode == 2 && base.a <= 0.0) { discard; }
#endif

	vec3 n = NORMAL;
	if (use_normal_map) {
		vec3 tn = texture(normal_map, UV).xyz * 2.0 - 1.0;
		tn.z = sqrt(max(1.0 - dot(tn.xy, tn.xy), 0.0));
		tn.xy *= normal_scale;
		n = normalize(TANGENT * tn.x + BINORMAL * tn.y + NORMAL * tn.z);
		NORMAL = n;
	}

	vec3 emission = emission_color.rgb * emission_strength;
	if (use_emission_map) {
		emission *= texture(emission_map, UV).rgb;
	}

	if (use_matcap_texture) {
		vec3 cap = texture(matcap_texture, n.xy * 0.5 + 0.5).rgb;
		if (matcap_additive) {
			emission += cap * matcap_strength;
		} else {
			base.rgb *= mix(vec3(1.0), cap, matcap_strength);
		}
	}

	
	float fresnel = 1.0 - clamp(dot(n, normalize(VIEW)), 0.0, 1.0);
	float rim = smoothstep(rim_boundary, 1.0, pow(fresnel, rim_power)) * rim_color.a;
	emission += rim_color.rgb * rim;

	float m = metallic;
	float s = smoothness;
	if (use_metallic_map) {
		vec4 packed = texture(metallic_map, UV);
		m = packed.b;
		s = 1.0 - packed.g;
	}

	ALBEDO = base.rgb;
	ALPHA = alpha_mode == 2 ? base.a : 1.0;
	EMISSION = emission;
	METALLIC = m;
	ROUGHNESS = clamp(1.0 - s, 0.0, 1.0);
}

void light() {
	vec3 n = normalize(NORMAL);
	float wrapped = dot(n, normalize(LIGHT)) * 0.5 + 0.5;
	float band = smoothstep(shadow_boundary - shadow_softness, shadow_boundary + shadow_softness, wrapped);

	vec3 shade;
	if (use_shadow_ramp) {
		shade = texture(shadow_ramp, vec2(wrapped, 0.5)).rgb * light_tint.rgb;
	} else {
		shade = mix(shadow_tint.rgb, light_tint.rgb, band);
	}

	// ATTENUATION scales the WHOLE term, shadow tint included, else an out-of-range light still adds shadow colour
	// no ALBEDO, divide by PI. godot multiplies DIFFUSE_LIGHT by ALBEDO afterwards, LIGHT_COLOR comes scaled by PI, of course -xlinka
	DIFFUSE_LIGHT += LIGHT_COLOR * shade * ATTENUATION * (1.0 - METALLIC) / PI;

	// one flat highlight, no falloff, gated by the same band so it can't float on the shadow side of the terminator
	// same PI convention as the diffuse write
	float gloss = clamp(1.0 - ROUGHNESS, 0.0, 1.0);
	vec3 half_dir = normalize(normalize(LIGHT) + normalize(VIEW));
	float lobe = pow(clamp(dot(n, half_dir), 0.0, 1.0), exp2(gloss * 9.0 + 1.0));
	float highlight = smoothstep(0.25, 0.35, lobe) * gloss;
	SPECULAR_LIGHT += LIGHT_COLOR * highlight * mix(vec3(1.0), ALBEDO, METALLIC) * ATTENUATION * band / PI;
}
