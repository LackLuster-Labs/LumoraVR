#ifdef ZTEST_NEVER
	
	discard;
#endif

#ifdef ALPHA_CLIP
	if (pbs_alpha < alpha_clip) {
		discard;
	}
#endif

#ifdef PBS_SPECULAR
	// whatever the specular lobe reflects is taken from the diffuse, strongest channel sets that budget
	// godot ambient and probes read dielectric F0 as 0.16 * SPECULAR^2, so SPECULAR is solved to match
	float pbs_reflectivity = max(max(pbs_specular.r, pbs_specular.g), pbs_specular.b);
	spec_f0 = pbs_specular.rgb;
	vec3 pbs_diffuse = pbs_albedo * (1.0 - pbs_reflectivity);
	METALLIC = 0.0;
	SPECULAR = clamp(sqrt(pbs_reflectivity / 0.16), 0.0, 1.0);
	ROUGHNESS = clamp(1.0 - pbs_specular.a, 0.0, 1.0);
#else
	float pbs_metal = clamp(pbs_metallic, 0.0, 1.0);
	// share a metallic surface reflects at normal incidence, 4% for a dielectric up to all of it for a metal. only the
	// premultiplied alpha below needs it
	float pbs_reflectivity = mix(0.04, 1.0, pbs_metal);
	vec3 pbs_diffuse = pbs_albedo;
	METALLIC = pbs_metal;
	ROUGHNESS = clamp(1.0 - pbs_smoothness, 0.0, 1.0);
#endif

#if defined(TRANSPARENT_PASS) && defined(PREMULTIPLIED)
	// premultiplied, diffuse scaled by alpha here and blended with ONE so the reflections keep full strength
	ALBEDO = pbs_diffuse * pbs_alpha;
	ALPHA = pbs_reflectivity + pbs_alpha * (1.0 - pbs_reflectivity);
#elif defined(TRANSPARENT_PASS)
	ALBEDO = pbs_diffuse;
	ALPHA = pbs_alpha;
#else
	ALBEDO = pbs_diffuse;
#endif

	EMISSION = pbs_emission;

	if (pbs_use_occlusion) {
		AO = pbs_occlusion;
		AO_LIGHT_AFFECT = 0.0;
	}

#ifdef PBS_VIEW_NORMAL
	// a body that works out its normal in view space itself (the triplanar projection) passes it through whole
	NORMAL = pbs_view_normal;
#else
	// NORMAL comes flipped toward the viewer on a back face but the tangent frame doesnt, cheers godot, so a back face
	// reads its map height-flipped, lit as the side it is
	if (pbs_use_normal) {
		NORMAL = normalize(TANGENT * pbs_normal.x + BINORMAL * pbs_normal.y + NORMAL * pbs_normal.z);
	}
#endif

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
