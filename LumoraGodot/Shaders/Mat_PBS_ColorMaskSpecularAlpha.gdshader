shader_type spatial;

render_mode blend_premul_alpha, depth_prepass_alpha, cull_back;

#define PBS_SPECULAR
#define TRANSPARENT_PASS
#include "res://Shaders/PBS_ColorMask_Core.gdshaderinc"
