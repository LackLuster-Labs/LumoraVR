shader_type spatial;
render_mode unshaded, fog_disabled, blend_mul, cull_front, depth_draw_never, depth_test_disabled;

#define FOG_ALPHA_ONE
#include "res://Shaders/FogBoxVolume_Core.gdshaderinc"
