// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Shading;

// stops are a position and a colour each, same as a colour gradient, sorted by position when every position is typed
// in. wired positions stay in stop order since sorting on the GPU costs more than it saves - xlinka
[Node("Color/Color Ramp", Description = "Maps factor onto a gradient of colour stops. Each stop has a position from 0 to 1 and a colour, before the first stop and after the last the end colours hold. Linear blends between stops, Constant holds each stop until the next.",
    Keywords = "gradient, ramp, color band, colour ramp, stops, lookup, toon")]
[Repeats(Group = 2, Min = 2, Max = 16, Defaults = nameof(StopDefault))]
public sealed class ColorRamp : ShaderNode
{
    [return: Port("color")]
    public static colorHDR Run(out float alpha, float factor = 0.5f, float position1 = 0f, [Default(0, 0, 0, 1)] colorHDR color1 = default,
        float position2 = 1f, [Default(1, 1, 1, 1)] colorHDR color2 = default, [Setting] RampBlend blend = RampBlend.Linear) => throw GpuOnly;

    // a new stop count spreads the untouched stops evenly, black to white
    public static object? StopDefault(string name, int index, int count)
    {
        float at = count <= 1 ? 0f : (index - 1) / (float)(count - 1);
        return name switch
        {
            "position" => at,
            "color" => new colorHDR(at, at, at, 1f),
            _ => null,
        };
    }

    public override void Emit(ShaderNodeContext context)
    {
        var stops = new List<(string Position, string Color, double At, int Index)>();
        bool typed = true;
        for (int i = 1; ; i++)
        {
            var position = "position" + i.ToString(CultureInfo.InvariantCulture);
            var colour = "color" + i.ToString(CultureInfo.InvariantCulture);
            if (!Has(context, position) || !Has(context, colour))
                break;
            typed &= !context.IsWired(position);
            stops.Add((context.Input(position, ShaderType.Float).Code, context.Input(colour, ShaderType.Color).Code,
                context.Number(position, i - 1), i));
        }
        if (stops.Count == 0)
        {
            context.Error("a ramp needs at least one stop");
            return;
        }
        if (typed)
            stops.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Index.CompareTo(b.Index));

        var factor = context.Input("factor", ShaderType.Float).Code;
        bool constant = context.Option<RampBlend>("blend") == RampBlend.Constant;
        var ramp = context.Declare("color");
        context.Line($"{ramp} = {stops[0].Color};");
        for (int i = 1; i < stops.Count; i++)
        {
            var from = stops[i - 1];
            var to = stops[i];
            // equal positions make a hard edge instead of a divide by zero
            var weight = constant
                ? $"step({to.Position}, {factor})"
                : $"clamp(({factor} - {from.Position}) / max({to.Position} - {from.Position}, 1e-6), 0.0, 1.0)";
            context.Line($"{ramp} = mix({ramp}, {to.Color}, {weight});");
        }
        context.Output("alpha", $"{ramp}.a");
    }

    private static bool Has(ShaderNodeContext context, string port)
    {
        foreach (var input in context.Overload.Inputs)
        {
            if (input.Name == port)
                return true;
        }
        return false;
    }
}
