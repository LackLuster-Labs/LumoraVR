// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

// Keep discard out of ordinary variants to preserve tile-GPU early depth rejection.
// Near variants draw only for nearby eyes. VERTEX is shared view space; EYE_OFFSET locates each eye.
// The final 5 cm use ordered dithering.

// m. a shader that includes this without FLUID_NEAR_EYE starts with the cut off
#ifdef FLUID_NEAR_EYE
uniform float near_eye_radius = 0.15;
#else
uniform float near_eye_radius = 0.0;
#endif

float fluid_bayer4(vec2 frag)
{
	int i = (int(frag.x) & 3) + (int(frag.y) & 3) * 4;
	const float m[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
	return (m[i] + 0.5) / 16.0;
}

bool fluid_near_eye_cut(vec3 vertex, vec3 eye_offset, vec2 frag)
{
	float d = length(vertex - eye_offset);
	if (d >= near_eye_radius)
		return false;
	float inside = clamp((near_eye_radius - d) / 0.05, 0.0, 1.0);
	return inside > fluid_bayer4(frag);
}
