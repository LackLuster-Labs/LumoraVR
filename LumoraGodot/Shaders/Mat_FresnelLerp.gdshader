shader_type spatial;
// Depth prepass lets opaque color sets occlude while translucent sets still blend.
render_mode unshaded, blend_mix, depth_prepass_alpha, cull_back;

#define TRANSPARENT_PASS
#include "res://Shaders/FresnelLerp_Core.gdshaderinc"
