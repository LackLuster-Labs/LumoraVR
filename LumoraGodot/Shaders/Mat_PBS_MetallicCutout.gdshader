shader_type spatial;
// separate from the opaque file, any discard in a shader loses godots shared depth and shadow material, cheers -xlinka
render_mode blend_mix, cull_back;

#define ALPHA_CUTOUT
#include "res://Shaders/PBS_Metallic_Core.gdshaderinc"
