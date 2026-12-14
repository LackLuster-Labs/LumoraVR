shader_type spatial;
render_mode unshaded, fog_disabled, blend_add, depth_draw_never, cull_disabled;

#define TRANSPARENT_PASS
#include "res://Shaders/Reflection_Core.gdshaderinc"
