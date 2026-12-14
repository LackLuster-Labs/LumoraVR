shader_type spatial;
render_mode unshaded, blend_mul, depth_draw_never, cull_back;

#define TRANSPARENT_PASS
#define UNLIT_MULTIPLY
#include "res://Shaders/Unlit_Core.gdshaderinc"
