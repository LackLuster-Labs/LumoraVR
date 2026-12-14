shader_type spatial;
render_mode unshaded, blend_mul, depth_draw_never, cull_front;

#define TRANSPARENT_PASS
#define UNLIT_MULTIPLY
#include "res://Shaders/Unlit_Core.gdshaderinc"
