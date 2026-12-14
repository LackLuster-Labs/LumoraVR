shader_type spatial;

render_mode blend_mix, cull_back, depth_draw_opaque;

#define PBS_SPECULAR
#include "res://Shaders/PBS_ColorMask_Core.gdshaderinc"
