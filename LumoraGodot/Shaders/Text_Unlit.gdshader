shader_type spatial;
// write world text depth in the colour pass mobile alpha prepass alone still lets later UI draw over it bloody annoying - xlinka
render_mode unshaded, blend_mix, depth_draw_always, cull_disabled;

#include "res://Shaders/Text_Unlit_Core.gdshaderinc"
