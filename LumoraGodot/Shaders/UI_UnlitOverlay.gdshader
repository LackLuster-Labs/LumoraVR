shader_type spatial;
// Dash overlays must remain visible over session geometry.
render_mode unshaded, blend_mix, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled;

#include "res://Shaders/UI_Unlit_Core.gdshaderinc"
