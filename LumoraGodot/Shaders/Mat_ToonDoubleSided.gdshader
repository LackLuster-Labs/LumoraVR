shader_type spatial;
// cull_disabled flips back-face NORMAL before lighting.
render_mode blend_mix, depth_prepass_alpha, cull_disabled;

#include "res://Shaders/Toon_Core.gdshaderinc"
