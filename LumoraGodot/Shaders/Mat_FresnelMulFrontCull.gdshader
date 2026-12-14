shader_type spatial;
render_mode unshaded, blend_mul, depth_draw_never, cull_front;

#define TRANSPARENT_PASS
#include "res://Shaders/Fresnel_Core.gdshaderinc"
