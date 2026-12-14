shader_type spatial;
// opaque and alpha clip, never write ALPHA here or it leaves the opaque pass
render_mode blend_mix, cull_front;

#define PBS_SPECULAR
#include "res://Shaders/PBS_Displace.gdshaderinc"
