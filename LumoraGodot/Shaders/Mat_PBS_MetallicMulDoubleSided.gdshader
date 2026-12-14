shader_type spatial;
render_mode blend_mul, depth_draw_never, cull_disabled;

#define TRANSPARENT_PASS
#include "res://Shaders/PBS_Metallic_Core.gdshaderinc"
