shader_type spatial;
render_mode unshaded, fog_disabled, blend_mix, cull_disabled, depth_draw_always;

#define P360_ALPHA
#include "res://Shaders/Projection360_Core.gdshaderinc"
