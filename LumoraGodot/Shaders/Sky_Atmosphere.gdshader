shader_type sky;
// Sun disc is eye-pass only; radiance cubemap discs produce hard reflection hotspots. Keep atmospheric brightening in radiance.

#include "res://Shaders/AtmosphereSky_Core.gdshaderinc"

void sky() {
	COLOR = atmosphere_sky(EYEDIR, !AT_CUBEMAP_PASS);
}
