// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

// View-only ledger cells use one MultiMesh instance each. COLOR is tint; INSTANCE_CUSTOM.x is wetness.

shader_type spatial;
render_mode cull_back, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

#include "res://Modules/Fluids/Shaders/FluidLook.gdshaderinc"

varying float blob_wetness;

void vertex()
{
	blob_wetness = INSTANCE_CUSTOM.x;
}

void fragment()
{
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	ALBEDO = tint.rgb * COLOR.rgb * mix(0.75, 1.0, facing);
	ROUGHNESS = fluid_roughness(blob_wetness);
	METALLIC = 0.0;
	SPECULAR = 0.5;
	BACKLIGHT = fluid_backlight(COLOR.rgb, 0.004);
	EMISSION = emission.rgb;
	if (liquid > 0.5)
	{
		
		ALBEDO = tint.rgb * COLOR.rgb * mix(0.18, 0.3, facing);
		ROUGHNESS = 0.05;
		BACKLIGHT = vec3(0.0);
	}
}
