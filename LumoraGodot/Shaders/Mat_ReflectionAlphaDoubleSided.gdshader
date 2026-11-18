shader_type spatial;
render_mode unshaded, fog_disabled, blend_mix, depth_prepass_alpha, cull_disabled;

#define TRANSPARENT_PASS
#include "res://Shaders/Reflection_Core.gdshaderinc"
