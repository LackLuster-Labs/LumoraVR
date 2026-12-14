// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// each read pulls the frame off the graphics card which stalls it, for a press not every bloody frame
// over ten reads a second warns
[Node("Rendering/Sample View Color", Capability.Input, Description = "Samples the colour rendered near a world position in this machine's view, including anything in front of it.",
    Keywords = "pick colour, eyedropper, screen colour, colour picker")]
public sealed class ViewColorAt : ActionNode
{
    public const int WarnReadsPerSecond = 10;

    [return: Port("color")]
    public static colorHDR Run(ScriptContext ctx, float3 point, out bool seen)
    {
        seen = false;
        var sampler = ScriptInput.Of(ctx)?.ViewColorSampler;
        if (sampler == null)
        {
            ctx.Fail("this machine has no view to sample");
            return default;
        }
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z))
        {
            ctx.Fail("the point is not a finite number");
            return default;
        }
        ScriptRates.Count(ctx, ScriptWarning.ViewReads, WarnReadsPerSecond, 1.0, "view colour reads");
        if (!sampler.TrySample(point, out var color))
            return default;
        seen = true;
        return color;
    }
}
