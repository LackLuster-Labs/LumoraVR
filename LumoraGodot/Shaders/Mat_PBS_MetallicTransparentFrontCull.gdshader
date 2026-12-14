shader_type spatial;
render_mode blend_premul_alpha, depth_prepass_alpha, cull_front;

#define TRANSPARENT_PASS
#define PREMULTIPLIED
#include "res://Shaders/PBS_Metallic_Core.gdshaderinc"
