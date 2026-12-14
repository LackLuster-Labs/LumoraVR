shader_type spatial;
render_mode unshaded, blend_mix, depth_prepass_alpha, cull_disabled;

#define TRANSPARENT_PASS
#define UNLIT_BLEND
#include "res://Shaders/Unlit_Core.gdshaderinc"
