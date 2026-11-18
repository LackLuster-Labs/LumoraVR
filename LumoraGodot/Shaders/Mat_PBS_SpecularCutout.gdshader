shader_type spatial;

render_mode blend_mix, cull_back;

#define ALPHA_CUTOUT
#include "res://Shaders/PBS_Specular_Core.gdshaderinc"
