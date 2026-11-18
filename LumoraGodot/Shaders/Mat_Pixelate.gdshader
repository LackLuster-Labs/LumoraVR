shader_type spatial;
// Opaque pixelation writes depth so later transparent surfaces behind it stay hidden.
render_mode unshaded, fog_disabled, blend_mix, cull_disabled, depth_draw_always;

#include "res://Shaders/ScreenFilter_Pixelate.gdshaderinc"
