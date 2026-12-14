shader_type spatial;
render_mode blend_mix, depth_prepass_alpha, cull_back;

#define TRANSPARENT_PASS
#include "res://Shaders/PBS_Metallic_Core.gdshaderinc"
