// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace Lumora.Godot.Hooks;

// a copy of any spatial shader that can lay a plug along its path. the bend goes in at the very top of vertex() so
// the rest of the shader, outlines and all, carries on with the bent vertex as if the mesh was always that shape. with
// lumora_plug_base.w at 0 it skips the lot. same maths as PlugPath on the core side, keep them in step - xlinka
internal static class PlugShaders
{
    private static readonly Dictionary<Shader, string?> Codes = new();
    private static readonly Dictionary<Shader, Shader> Made = new();
    private static readonly HashSet<Shader> Warming = new();
    private static readonly Regex Include = new(@"^[ \t]*#include[ \t]+""([^""]+)""[^\r\n]*", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex ShaderType = new(@"shader_type\s+spatial\s*;", RegexOptions.Compiled);
    private static readonly Regex RenderMode = new(@"render_mode\s+([^;]*);", RegexOptions.Compiled);
    private static readonly Regex Vertex = new(@"\bvoid\s+vertex\s*\(\s*\)\s*\{", RegexOptions.Compiled);

    // a plug at rest has its bending copies built ahead, at the back of the queue behind anything a material waits on.
    // a toon sized one takes seconds, and the first socket it meets would wait on that
    public static void Warm(Shader source)
    {
        if (Made.ContainsKey(source) || !Warming.Add(source))
            return;
        if (For(source, _ => Warming.Remove(source), late: true) != null)
            Warming.Remove(source);
    }

    // null while it compiles or for a shader that cant take it, ready fires on a later frame once built
    public static Shader? For(Shader source, Action<Shader> ready, bool late = false)
    {
        if (Made.TryGetValue(source, out var made) && GodotObject.IsInstanceValid(made))
            return made;
        if (!Codes.TryGetValue(source, out var code))
        {
            string text;
            try
            {
                text = source.Code ?? string.Empty;
            }
            catch
            {
                text = string.Empty;
            }
            code = Build(Flatten(text, 0));
            Codes[source] = code;
        }
        if (code == null)
            return null;
        var shader = CustomShaderCache.Get(code, built =>
        {
            Made[source] = built;
            ready(built);
        }, late);
        if (shader != null)
            Made[source] = shader;
        return shader;
    }

    public static bool CanBend(Shader source)
        => !Codes.TryGetValue(source, out var code) || code != null;

    private static string Flatten(string code, int depth)
    {
        if (depth > 16)
            return code;
        return Include.Replace(code, match =>
        {
            var include = ResourceLoader.Load<ShaderInclude>(match.Groups[1].Value);
            return include == null ? match.Value : Flatten(include.Code ?? string.Empty, depth + 1);
        });
    }

    // null for anything but a spatial shader in model space. world_vertex_coords hands vertex() world positions
    // and the uniforms are model space, not worth a second set for a mode nothing we ship uses
    public static string? Build(string code)
    {
        if (string.IsNullOrEmpty(code) || !ShaderType.IsMatch(code) || code.Contains("lumora_plug_base", StringComparison.Ordinal))
            return null;
        var mode = RenderMode.Match(code);
        if (mode.Success && mode.Groups[1].Value.Contains("world_vertex_coords", StringComparison.Ordinal))
            return null;
        // straight after shader_type, a render_mode can sit inside an #if branch and the helpers would vanish with it
        var type = ShaderType.Match(code);
        int head = type.Index + type.Length;
        var text = new StringBuilder(code.Length + Helpers.Length + 2048);
        text.Append(code, 0, head).Append('\n').Append(Helpers);
        int at = head;
        bool found = false;
        foreach (Match match in Vertex.Matches(code))
        {
            if (match.Index < head)
                continue;
            int open = match.Index + match.Length;
            text.Append(code, at, open - at).Append(Bend);
            at = open;
            found = true;
        }
        text.Append(code, at, code.Length - at);
        if (!found)
            text.Append("\nvoid vertex() {").Append(Bend).Append("}\n");
        return text.ToString();
    }

    private const string Helpers = @"
uniform vec4 lumora_plug_base = vec4(0.0);
uniform vec4 lumora_plug_axis = vec4(0.0, 0.0, 1.0, 0.0);
uniform vec4 lumora_plug_c1 = vec4(0.0);
uniform vec4 lumora_plug_c2 = vec4(0.0);
uniform vec4 lumora_plug_end = vec4(0.0);
uniform vec4 lumora_plug_into = vec4(0.0, 0.0, 1.0, 0.0);
uniform vec4 lumora_plug_arc0 = vec4(0.125, 0.25, 0.375, 0.5);
uniform vec4 lumora_plug_arc1 = vec4(0.625, 0.75, 0.875, 1.0);
uniform int lumora_plug_bones[32];

vec3 lumora_plug_curve(float t) {
	float u = 1.0 - t;
	return lumora_plug_base.xyz * (u * u * u) + lumora_plug_c1.xyz * (3.0 * u * u * t) + lumora_plug_c2.xyz * (3.0 * u * t * t) + lumora_plug_end.xyz * (t * t * t);
}

vec3 lumora_plug_slope(float t) {
	float u = 1.0 - t;
	return (lumora_plug_c1.xyz - lumora_plug_base.xyz) * (3.0 * u * u) + (lumora_plug_c2.xyz - lumora_plug_c1.xyz) * (6.0 * u * t) + (lumora_plug_end.xyz - lumora_plug_c2.xyz) * (3.0 * t * t);
}

float lumora_plug_arc(int i) {
	if (i < 4) {
		return i == 0 ? lumora_plug_arc0.x : (i == 1 ? lumora_plug_arc0.y : (i == 2 ? lumora_plug_arc0.z : lumora_plug_arc0.w));
	}
	return i == 4 ? lumora_plug_arc1.x : (i == 5 ? lumora_plug_arc1.y : (i == 6 ? lumora_plug_arc1.z : lumora_plug_arc1.w));
}

float lumora_plug_t(float f) {
	float x = clamp(f, 0.0, 1.0) * 8.0;
	int i = min(int(floor(x)), 7);
	float a = i == 0 ? 0.0 : lumora_plug_arc(i - 1);
	return mix(a, lumora_plug_arc(i), x - float(i));
}

vec3 lumora_plug_turn(vec3 v, vec3 from, vec3 to) {
	float c = dot(from, to);
	vec3 k = cross(from, to);
	float s = length(k);
	if (s < 1e-6) {
		if (c > 0.0) {
			return v;
		}
		vec3 across = normalize(cross(from, abs(from.x) < 0.9 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0)));
		return across * (2.0 * dot(across, v)) - v;
	}
	k /= s;
	return v * c + cross(k, v) * s + k * (dot(k, v) * (1.0 - c));
}

vec3 lumora_plug_place(float z, out vec3 heading) {
	float lb = lumora_plug_c1.w;
	if (z <= lb && lb > 1e-6) {
		float t = lumora_plug_t(z / lb);
		vec3 slope = lumora_plug_slope(t);
		float len = length(slope);
		heading = len > 1e-6 ? slope / len : lumora_plug_axis.xyz;
		return lumora_plug_curve(t);
	}
	heading = lumora_plug_into.xyz;
	return lumora_plug_end.xyz + lumora_plug_into.xyz * (z - lb);
}

bool lumora_plug_bone(uint b) {
	if (b >= 1024u) {
		return false;
	}
	int word = lumora_plug_bones[int(b >> 5u)];
	return ((word >> int(b & 31u)) & 1) != 0;
}

float lumora_plug_mask(vec3 rel, float z, uvec4 bones, vec4 weights) {
	if (z <= 0.0) {
		return 0.0;
	}
	float len = lumora_plug_axis.w;
	float m = 1.0 - smoothstep(len * 1.05, len * 1.2, z);
	float r = lumora_plug_c2.w;
	if (r > 0.0) {
		m *= 1.0 - smoothstep(r * 2.5, r * 4.0, length(rel - lumora_plug_axis.xyz * z));
	}
	if (lumora_plug_end.w > 0.5) {
		float b = 0.0;
		if (lumora_plug_bone(bones.x)) {
			b += weights.x;
		}
		if (lumora_plug_bone(bones.y)) {
			b += weights.y;
		}
		if (lumora_plug_bone(bones.z)) {
			b += weights.z;
		}
		if (lumora_plug_bone(bones.w)) {
			b += weights.w;
		}
		m *= clamp(b, 0.0, 1.0);
	}
	return m * lumora_plug_base.w;
}

vec3 lumora_plug_unit(vec3 v, vec3 fallback) {
	float l = length(v);
	return l > 1e-6 ? v / l : fallback;
}
";

    private const string Bend = @"
	if (lumora_plug_base.w > 0.0) {
		vec3 lumora_rel = VERTEX - lumora_plug_base.xyz;
		float lumora_z = dot(lumora_rel, lumora_plug_axis.xyz);
		float lumora_w = lumora_plug_mask(lumora_rel, lumora_z, BONE_INDICES, BONE_WEIGHTS);
		if (lumora_w > 0.0) {
			vec3 lumora_f = lumora_plug_axis.xyz;
			vec3 lumora_h;
			vec3 lumora_at = lumora_plug_place(lumora_z, lumora_h);
			VERTEX = mix(VERTEX, lumora_at + lumora_plug_turn(lumora_rel - lumora_f * lumora_z, lumora_f, lumora_h), lumora_w);
			NORMAL = lumora_plug_unit(mix(NORMAL, lumora_plug_turn(NORMAL, lumora_f, lumora_h), lumora_w), NORMAL);
			TANGENT = lumora_plug_unit(mix(TANGENT, lumora_plug_turn(TANGENT, lumora_f, lumora_h), lumora_w), TANGENT);
			BINORMAL = lumora_plug_unit(mix(BINORMAL, lumora_plug_turn(BINORMAL, lumora_f, lumora_h), lumora_w), BINORMAL);
		}
	}
";
}
