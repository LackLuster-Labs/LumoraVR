// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// phase in radians, pairs up to the shorter list
[Node("Audio/Signal Processing/From Polar", Description = "Converts frequency magnitudes and phases into real and imaginary parts for an inverse FFT.")]
public sealed class FromPolar : ReadNode
{
    [return: Port("real")]
    public static ScriptList<float> Run(ScriptContextBase ctx, ScriptList<float>? magnitudes, ScriptList<float>? phases,
        out ScriptList<float> imaginary)
    {
        var real = new ScriptList<float>(ctx.Collections);
        imaginary = new ScriptList<float>(ctx.Collections);
        if (magnitudes == null || phases == null)
            return real;
        int count = System.Math.Min(magnitudes.Count, phases.Count);
        var m = magnitudes.Items;
        var p = phases.Items;
        for (int i = 0; i < count; i++)
        {
            real.Add(m[i] * MathF.Cos(p[i]));
            imaginary.Add(m[i] * MathF.Sin(p[i]));
        }
        return real;
    }
}
