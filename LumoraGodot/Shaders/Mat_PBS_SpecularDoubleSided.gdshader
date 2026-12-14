shader_type spatial;
// cull_disabled flips back-face NORMAL before lighting.
render_mode blend_mix, cull_disabled;

#include "res://Shaders/PBS_Specular_Core.gdshaderinc"
