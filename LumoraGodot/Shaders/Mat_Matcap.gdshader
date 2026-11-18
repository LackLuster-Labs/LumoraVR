shader_type spatial;
// matcap lighting is baked into the texture, the surface must not take scene light on top
render_mode unshaded, blend_mix, depth_prepass_alpha, cull_back;

#define TRANSPARENT_PASS
#include "res://Shaders/Matcap_Core.gdshaderinc"
