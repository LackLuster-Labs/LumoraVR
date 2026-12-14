// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// unshaded double-sided material keeps the away-state silhouette visible under any world lighting - xlinka
internal static class AwayLookMaterial
{
    private static ShaderMaterial? _material;

    public static Material Get()
    {
        if (_material != null && GodotObject.IsInstanceValid(_material))
            return _material;
        _material = new ShaderMaterial
        {
            ResourceName = "LumoraAwayLook",
            Shader = new Shader { Code = Source },
        };
        return _material;
    }

    private const string Source = @"shader_type spatial;
render_mode unshaded, cull_disabled, specular_disabled;

uniform vec3 body_color : source_color = vec3(0.016, 0.018, 0.024);
uniform vec3 rim_color : source_color = vec3(0.24, 0.28, 0.36);
uniform float rim_power = 2.4;
uniform float breath_rate = 1.3;

void fragment() {
	vec3 n = normalize(NORMAL);
	if (!FRONT_FACING) {
		n = -n;
	}
	float facing = clamp(dot(n, normalize(VIEW)), 0.0, 1.0);
	float rim = pow(1.0 - facing, rim_power);
	float breath = 0.78 + 0.22 * sin(TIME * breath_rate);
	ALBEDO = mix(body_color, rim_color * breath, rim);
}
";
}
