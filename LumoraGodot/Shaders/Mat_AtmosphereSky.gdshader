shader_type spatial;
// Keep this opaque; stereo direction must be computed from the eye through the mesh.
render_mode unshaded, fog_disabled, blend_mix, cull_back, depth_draw_opaque;

#include "res://Shaders/AtmosphereSky_Core.gdshaderinc"

void fragment() {
	// VERTEX is in the shared view space and EYE_OFFSET is the eye drawing it, so each eye looks through the surface
	// along its own line and the sky stays at infinity in stereo
	vec3 view_dir = normalize(mat3(INV_VIEW_MATRIX) * (VERTEX - EYE_OFFSET));
	ALBEDO = atmosphere_sky(view_dir, true);
}
