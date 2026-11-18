shader_type spatial;
// render_modes are compile-time and writing ALPHA decides the pass, one file per combination, the hook loads one
// uniform values live on the material and survive the swap -xlinka
render_mode unshaded, blend_mul, depth_draw_never, cull_back;

#define TRANSPARENT_PASS
#include "res://Shaders/Fresnel_Core.gdshaderinc"
