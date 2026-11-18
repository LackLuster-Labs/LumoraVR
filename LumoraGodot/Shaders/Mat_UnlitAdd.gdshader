shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back;

#define TRANSPARENT_PASS
#define UNLIT_ADDITIVE
#include "res://Shaders/Unlit_Core.gdshaderinc"
