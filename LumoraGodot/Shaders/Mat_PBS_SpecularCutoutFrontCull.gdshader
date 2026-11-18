shader_type spatial;

render_mode blend_mix, cull_front;

#define ALPHA_CUTOUT
#include "res://Shaders/PBS_Specular_Core.gdshaderinc"
