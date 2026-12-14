shader_type spatial;
// same UI layer conventions as UI_Unlit, depth ignored, ordering by render_priority - xlinka
render_mode unshaded, blend_mix, depth_draw_never, depth_test_disabled, cull_disabled;

#include "res://Shaders/Blur_Core.gdshaderinc"
