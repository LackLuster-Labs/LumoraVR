// <slot>_profile from the material hook, the textures stored colour profile, 0 = slot default, 1 linear, 2 sRGB
// alpha is never encoded
#ifndef TEXTURE_PROFILE_INC
#define TEXTURE_PROFILE_INC

vec3 profile_decode(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec3 profile_encode(vec3 c) {
	c = max(c, vec3(0.0));
	return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

// data slot reads the texel as stored, an sRGB texture bound to it gets decoded first
vec4 profile_data(vec4 texel, int profile) {
	return profile == 2 ? vec4(profile_decode(texel.rgb), texel.a) : texel;
}

// colour slot sampler decodes sRGB itself, a linear texture bound to it gets re-encoded to how it was stored
vec4 profile_color(vec4 texel, int profile) {
	return profile == 1 ? vec4(profile_encode(texel.rgb), texel.a) : texel;
}

#endif
