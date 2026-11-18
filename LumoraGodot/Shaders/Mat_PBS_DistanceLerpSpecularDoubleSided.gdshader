shader_type spatial;
// opaque, never write ALPHA here or it leaves the opaque pass
render_mode blend_mix, cull_disabled;

#define PBS_SPECULAR
#include "res://Shaders/PBS_DistanceLerp.gdshaderinc"
