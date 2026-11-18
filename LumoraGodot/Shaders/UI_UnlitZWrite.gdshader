shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_always, cull_disabled;

#define BACKING_PUSH
#include "res://Shaders/UI_Unlit_Core.gdshaderinc"
