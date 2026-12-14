
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

#define UNLIT_ADDITIVE
#include "res://Shaders/Unlit_Core.gdshaderinc"
