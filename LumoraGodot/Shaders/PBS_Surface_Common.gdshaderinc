// TRANSPARENT_PASS writes ALPHA, which on its own files a godot material in the blended pass
// PREMULTIPLIED with blend_premul_alpha, only the diffuse fades with alpha, reflections and emission stay
// ALPHA_CLIP stays out of every other variant, any discard costs a shader godots bloody shared depth and shadow
// material
// occlusion darkens ambient and reflections only, direct lights stay -xlinka

#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif

#ifdef PBS_SPECULAR
#include "res://Shaders/PBS_Specular_Light.gdshaderinc"
#endif
#include "res://Shaders/TextureProfile.gdshaderinc"

uniform float alpha_clip : hint_range(0.0, 1.0) = 0.5;

// Rebuild normal Z from XY slopes; blue may contain no height data.
vec3 pbs_unpack_normal(vec4 packed_normal, float scale) {
	vec2 slope = packed_normal.xy * 2.0 - 1.0;
	return vec3(slope * scale, sqrt(max(1.0 - dot(slope, slope), 0.0)));
}

// two tangent-space normals layered, slopes add, heights multiply
vec3 pbs_blend_normals(vec3 n1, vec3 n2) {
	return normalize(vec3(n1.xy + n2.xy, n1.z * n2.z));
}

// ratio along a transition that may have zero width. zero width = hard step at its start, same as a divide by zero
// saturating to 0 or 1, written out so it never makes a NaN
float pbs_ramp(float value, float from, float to) {
	float span = to - from;
	if (abs(span) < 1e-7) {
		return value - from > 0.0 ? 1.0 : 0.0;
	}
	return clamp((value - from) / span, 0.0, 1.0);
}
