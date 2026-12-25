// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Text;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the pass an ItemPostProcessing lays over its renderers. it reads the view where the item's own nearest surface is,
// grades it and writes it back, before the world's own look lands on top. the steps, in order, are PostLutBaker's,
// on the item's light rather than the picture after the curve, so nothing is cut off at white: a light brighter than
// white keeps its brightness through every step but a colour table. only the steps the look uses go into the code
// - xlinka
public static class ItemLookShader
{
    [Flags]
    public enum Steps
    {
        None = 0,
        Exposure = 1 << 0,
        Balance = 1 << 1,
        Filter = 1 << 2,
        Mixer = 1 << 3,
        Contrast = 1 << 4,
        LiftGammaGain = 1 << 5,
        Hue = 1 << 6,
        Saturation = 1 << 7,
        Table = 1 << 8,
        Grain = 1 << 9,
        Aberration = 1 << 10,
    }

    // the grade is everything between these two lines, light in c and light out in c
    public const string GradeBegin = "// grade begin";
    public const string GradeEnd = "// grade end";

    private const Steps OnPicture = Steps.LiftGammaGain | Steps.Hue | Steps.Saturation | Steps.Table;

    public static Steps StepsOf(PostLook look)
    {
        var steps = Steps.None;
        if (look.ExposureEV != 0f)
            steps |= Steps.Exposure;
        if (look.Temperature != 0f || look.Tint != 0f)
            steps |= Steps.Balance;
        if (look.ColorFilter != float3.One)
            steps |= Steps.Filter;
        if (look.MixRed != new float3(1f, 0f, 0f) || look.MixGreen != new float3(0f, 1f, 0f) || look.MixBlue != new float3(0f, 0f, 1f))
            steps |= Steps.Mixer;
        if (look.AdjustContrast != 1f)
            steps |= Steps.Contrast;
        if (look.Lift != float3.Zero || look.LiftOffset != 0f || look.Gamma != float3.One || look.GammaOffset != 0f
            || look.Gain != float3.One || look.GainOffset != 0f)
            steps |= Steps.LiftGammaGain;
        if (look.HueShift != 0f)
            steps |= Steps.Hue;
        if (look.AdjustSaturation != 1f)
            steps |= Steps.Saturation;
        if (look.TableCount > 0 && look.Tables[look.TableCount - 1].Contribution > 0f)
            steps |= Steps.Table;
        if (look.GrainIntensity > 0f)
            steps |= Steps.Grain;
        if (look.Aberration > 0f)
            steps |= Steps.Aberration;
        return steps;
    }

    // the uniforms the code reads, the same values PostLutBaker works from
    public static void Uniforms(PostLook look, Steps steps, Action<string, float> number, Action<string, float3> vector)
    {
        if ((steps & Steps.Exposure) != 0)
            number("exposure_scale", MathF.Pow(2f, look.ExposureEV));
        if ((steps & Steps.Balance) != 0)
            vector("balance", PostLutBaker.Balance(look.Temperature, look.Tint));
        if ((steps & Steps.Filter) != 0)
            vector("color_filter", look.ColorFilter);
        if ((steps & Steps.Mixer) != 0)
        {
            vector("mix_red", look.MixRed);
            vector("mix_green", look.MixGreen);
            vector("mix_blue", look.MixBlue);
        }
        if ((steps & Steps.Contrast) != 0)
            number("contrast", look.AdjustContrast);
        if ((steps & Steps.LiftGammaGain) != 0)
        {
            var lift = look.Lift + new float3(look.LiftOffset, look.LiftOffset, look.LiftOffset);
            var gamma = look.Gamma + new float3(look.GammaOffset, look.GammaOffset, look.GammaOffset);
            var gain = look.Gain + new float3(look.GainOffset, look.GainOffset, look.GainOffset);
            vector("lift", lift);
            vector("bend", new float3(1f / MathF.Max(gamma.x, 0.01f), 1f / MathF.Max(gamma.y, 0.01f), 1f / MathF.Max(gamma.z, 0.01f)));
            vector("gain", gain);
        }
        if ((steps & Steps.Hue) != 0)
            number("hue_turn", look.HueShift / 360f);
        if ((steps & Steps.Saturation) != 0)
            number("saturation", look.AdjustSaturation);
        if ((steps & Steps.Table) != 0)
        {
            ref readonly var table = ref look.Tables[look.TableCount - 1];
            number("table_srgb", table.LookupInSRGB ? 1f : 0f);
            number("table_centred", table.CellCentred ? 1f : 0f);
            number("table_mix", table.Contribution);
            var texels = table.Texels;
            vector("table_size", texels != null ? new float3(texels.Width, texels.Height, texels.Depth) : float3.One);
        }
        if ((steps & Steps.Grain) != 0)
        {
            number("grain_amount", look.GrainIntensity);
            number("grain_speck", look.GrainSize);
            number("grain_colored", look.GrainColored ? 1f : 0f);
        }
        if ((steps & Steps.Aberration) != 0)
            number("aberration_spread", look.Aberration * 0.03f);
    }

    public static string Code(Steps steps)
    {
        var code = new StringBuilder(4096);
        code.Append("shader_type spatial;\n");
        code.Append("render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;\n\n");
        code.Append("uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;\n");
        code.Append("uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;\n");
        Uniform(code, steps, Steps.Exposure, "float exposure_scale = 1.0");
        Uniform(code, steps, Steps.Balance, "vec3 balance = vec3(1.0)");
        Uniform(code, steps, Steps.Filter, "vec3 color_filter = vec3(1.0)");
        Uniform(code, steps, Steps.Mixer, "vec3 mix_red = vec3(1.0, 0.0, 0.0)");
        Uniform(code, steps, Steps.Mixer, "vec3 mix_green = vec3(0.0, 1.0, 0.0)");
        Uniform(code, steps, Steps.Mixer, "vec3 mix_blue = vec3(0.0, 0.0, 1.0)");
        Uniform(code, steps, Steps.Contrast, "float contrast = 1.0");
        Uniform(code, steps, Steps.LiftGammaGain, "vec3 lift = vec3(0.0)");
        Uniform(code, steps, Steps.LiftGammaGain, "vec3 bend = vec3(1.0)");
        Uniform(code, steps, Steps.LiftGammaGain, "vec3 gain = vec3(1.0)");
        Uniform(code, steps, Steps.Hue, "float hue_turn = 0.0");
        Uniform(code, steps, Steps.Saturation, "float saturation = 1.0");
        Uniform(code, steps, Steps.Table, "sampler3D table_0 : filter_linear, repeat_disable");
        Uniform(code, steps, Steps.Table, "float table_srgb = 1.0");
        Uniform(code, steps, Steps.Table, "float table_centred = 0.0");
        Uniform(code, steps, Steps.Table, "float table_mix = 1.0");
        Uniform(code, steps, Steps.Table, "vec3 table_size = vec3(32.0)");
        Uniform(code, steps, Steps.Grain, "float grain_amount = 0.0");
        Uniform(code, steps, Steps.Grain, "float grain_speck = 1.0");
        Uniform(code, steps, Steps.Grain, "float grain_colored = 0.0");
        Uniform(code, steps, Steps.Aberration, "float aberration_spread = 0.0");
        if ((steps & Steps.Grain) != 0)
            code.Append(GrainFunctions);
        if ((steps & Steps.Aberration) != 0)
            code.Append(CentreFunction);

        code.Append("\nvoid fragment() {\n");
        // the depth this pixel was left at is this surface's own: see-through parts of the item never wrote it, and
        // a back face or anything in front leaves a different one. the fixed part covers a 24 bit depth buffer
        code.Append("\tfloat depth_here = texture(depth_tex, SCREEN_UV).r;\n");
        code.Append("\tif (abs(depth_here - FRAGCOORD.z) > max(abs(depth_here), 1.0e-6) * 1.0e-5 + 1.2e-7) {\n\t\tdiscard;\n\t}\n");
        if ((steps & Steps.Aberration) != 0)
        {
            code.Append("\tvec2 shift = (SCREEN_UV - view_centre(PROJECTION_MATRIX)) * aberration_spread;\n");
            code.Append("\tvec3 c = vec3(texture(screen_tex, SCREEN_UV - shift).r, texture(screen_tex, SCREEN_UV).g, texture(screen_tex, SCREEN_UV + shift).b);\n");
        }
        else
        {
            code.Append("\tvec3 c = texture(screen_tex, SCREEN_UV).rgb;\n");
        }
        code.Append('\t').Append(GradeBegin).Append('\n');
        Grade(code, steps);
        code.Append('\t').Append(GradeEnd).Append('\n');
        if ((steps & Steps.Grain) != 0)
        {
            code.Append("\tuvec2 cell = uvec2(FRAGCOORD.xy / max(grain_speck, 1.0));\n");
            code.Append("\tuint frame = uint(TIME * 24.0);\n");
            code.Append("\tfloat grey = speckle(cell, frame, 0u);\n");
            code.Append("\tvec3 noise = grain_colored > 0.5 ? vec3(grey, speckle(cell, frame, 1u), speckle(cell, frame, 2u)) : vec3(grey);\n");
            code.Append("\tc = c * (vec3(1.0) + noise * grain_amount * 0.5);\n");
        }
        code.Append("\tALBEDO = c;\n\tALPHA = 1.0;\n}\n");
        return code.ToString();
    }

    private static void Grade(StringBuilder code, Steps steps)
    {
        if ((steps & Steps.Exposure) != 0)
            Line(code, "c = c * exposure_scale;");
        if ((steps & Steps.Balance) != 0)
        {
            Line(code, "vec3 cones = vec3(dot(vec3(0.39047250, 0.54990437, 0.00890159), c), dot(vec3(0.07092586, 0.96310739, 0.00135809), c), "
                + "dot(vec3(0.02314268, 0.12801221, 0.93605194), c)) * balance;");
            Line(code, "c = vec3(dot(vec3(2.85831110, -1.62870796, -0.02481870), cones), dot(vec3(-0.21043478, 1.15841493, 0.00032046), cones), "
                + "dot(vec3(-0.04188950, -0.11815433, 1.06888657), cones));");
        }
        if ((steps & Steps.Filter) != 0)
            Line(code, "c = c * color_filter;");
        if ((steps & Steps.Mixer) != 0)
            Line(code, "c = vec3(dot(mix_red, c), dot(mix_green, c), dot(mix_blue, c));");
        if ((steps & Steps.Contrast) != 0)
            Line(code, $"c = vec3({Contrast("c.x")}, {Contrast("c.y")}, {Contrast("c.z")});");
        if ((steps & OnPicture) == 0)
            return;

        Line(code, $"vec3 s = vec3({Encode("c.x")}, {Encode("c.y")}, {Encode("c.z")});");
        if ((steps & Steps.LiftGammaGain) != 0)
        {
            Line(code, "s = gain * (s + lift * (vec3(1.0) - s));");
            Line(code, "s = vec3(s.x > 0.0 ? pow(s.x, bend.x) : 0.0, s.y > 0.0 ? pow(s.y, bend.y) : 0.0, s.z > 0.0 ? pow(s.z, bend.z) : 0.0);");
        }
        if ((steps & Steps.Hue) != 0)
        {
            Line(code, "float hi = max(s.x, max(s.y, s.z));");
            Line(code, "float lo = min(s.x, min(s.y, s.z));");
            Line(code, "float span = hi - lo;");
            Line(code, "float safe = max(span, 1.0e-30);");
            Line(code, "float h = hi == s.x ? ((s.y - s.z) / safe) / 6.0 : (hi == s.y ? ((s.z - s.x) / safe + 2.0) / 6.0 : ((s.x - s.y) / safe + 4.0) / 6.0);");
            Line(code, "h = h + hue_turn;");
            Line(code, "h = h - floor(h);");
            Line(code, "float sat = span / max(hi, 1.0e-30);");
            Line(code, "float sector = h * 6.0;");
            Line(code, "float part = floor(sector);");
            Line(code, "float f = sector - part;");
            Line(code, "part = part >= 6.0 ? 0.0 : part;");
            Line(code, "float p = hi * (1.0 - sat);");
            Line(code, "float q = hi * (1.0 - sat * f);");
            Line(code, "float t = hi * (1.0 - sat * (1.0 - f));");
            Line(code, "vec3 turned = part == 0.0 ? vec3(hi, t, p) : (part == 1.0 ? vec3(q, hi, p) : (part == 2.0 ? vec3(p, hi, t) : "
                + "(part == 3.0 ? vec3(p, q, hi) : (part == 4.0 ? vec3(t, p, hi) : vec3(hi, p, q)))));");
            Line(code, "s = span > 0.0 ? turned : s;");
        }
        if ((steps & Steps.Saturation) != 0)
        {
            Line(code, $"vec3 lin = vec3({Decode("s.x")}, {Decode("s.y")}, {Decode("s.z")});");
            Line(code, "float luma = dot(lin, vec3(0.2126729, 0.7151522, 0.072175));");
            Line(code, "lin = vec3(luma) + (lin - vec3(luma)) * saturation;");
            Line(code, $"s = vec3({Encode("lin.x")}, {Encode("lin.y")}, {Encode("lin.z")});");
        }
        if ((steps & Steps.Table) != 0)
        {
            // a table only covers black to white, light above white goes back on afterwards
            Line(code, "vec3 kept = clamp(s, vec3(0.0), vec3(1.0));");
            Line(code, $"vec3 at = table_srgb > 0.5 ? kept : vec3({Decode("kept.x")}, {Decode("kept.y")}, {Decode("kept.z")});");
            Line(code, "vec3 uvw = table_centred > 0.5 ? at : (at * (table_size - vec3(1.0)) + vec3(0.5)) / table_size;");
            Line(code, "vec3 found = texture(table_0, uvw).rgb;");
            Line(code, $"vec3 looked = table_srgb > 0.5 ? found : vec3({Encode("found.x")}, {Encode("found.y")}, {Encode("found.z")});");
            Line(code, "s = mix(s, clamp(looked, vec3(0.0), vec3(1.0)) + (s - kept), table_mix);");
        }
        Line(code, $"c = vec3({Decode("s.x")}, {Decode("s.y")}, {Decode("s.z")});");
    }

    // PostLutBaker's, on one channel
    private static string Encode(string e)
        => $"({e} > 0.0 ? ({e} <= 0.0031308 ? {e} * 12.92 : 1.055 * pow({e}, {Number(1f / 2.4f)}) - 0.055) : 0.0)";

    private static string Decode(string e) => $"({e} <= 0.04045 ? {e} / 12.92 : pow(({e} + 0.055) / 1.055, 2.4))";

    private static string Contrast(string e) => $"({e} > 1.0e-6 ? 0.18 * pow({e} / 0.18, contrast) : 0.0)";

    private static string Number(float value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private static void Line(StringBuilder code, string line) => code.Append('\t').Append(line).Append('\n');

    private static void Uniform(StringBuilder code, Steps steps, Steps step, string declaration)
    {
        if ((steps & step) != 0)
            code.Append("uniform ").Append(declaration).Append(";\n");
    }

    // the same speckle the view's film grain uses, see ScreenEffectQuads
    private const string GrainFunctions = @"
uint mix_bits(uint x) {
	x ^= x >> 16u;
	x *= 2146121005u;
	x ^= x >> 15u;
	x *= 2221713035u;
	x ^= x >> 16u;
	return x;
}

float speckle(uvec2 cell, uint frame, uint channel) {
	uint h = mix_bits(cell.x + mix_bits(cell.y + mix_bits(frame * 3u + channel)));
	return float(h) / 4294967295.0 * 2.0 - 1.0;
}
";

    // the eye's own centre of view, off the middle of the picture in most headsets
    private const string CentreFunction = @"
vec2 view_centre(mat4 projection) {
	vec4 axis = projection * vec4(0.0, 0.0, -1.0, 1.0);
	return axis.xy / axis.w * 0.5 + 0.5;
}
";
}
