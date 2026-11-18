shader_type spatial;
render_mode unshaded, fog_disabled, blend_mul, cull_disabled, depth_draw_always;

#define P360_ALPHA_ONE
#include "res://Shaders/Projection360_Core.gdshaderinc"
