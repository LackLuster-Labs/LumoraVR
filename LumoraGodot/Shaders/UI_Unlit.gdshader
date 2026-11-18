shader_type spatial;
// Depth-tested against the world, front faces only, with no depth writes. UI_UnlitZWrite backings write depth; render_priority orders panel content.
render_mode unshaded, blend_mix, depth_draw_never, cull_front;

#include "res://Shaders/UI_Unlit_Core.gdshaderinc"
