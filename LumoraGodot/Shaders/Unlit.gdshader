shader_type spatial;
render_mode unshaded, blend_mix, depth_prepass_alpha, cull_disabled;

// kept for materials that name this file, the unlit material wears the Mat_Unlit variants
#define TRANSPARENT_PASS
#define UNLIT_BLEND
#include "res://Shaders/Unlit_Core.gdshaderinc"
