shader_type spatial;

render_mode unshaded, blend_mix, depth_draw_never, cull_back;

#define TRANSPARENT_PASS
#include "res://Shaders/UICircleSegment_Core.gdshaderinc"
