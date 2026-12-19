// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop.Unity;

// the stencil a toon package material asks of its surface and hull, null where it asks for none - xlinka
public static class UnityToonStencil
{
    public readonly record struct State(StencilComparison Compare, StencilOperation Pass, StencilOperation DepthFail,
        byte Reference, byte ReadMask, byte WriteMask)
    {
        public bool Reads => RenderModeText.StencilReads(Compare);
    }

    public static State? Surface(UnityMaterialData mat, UnityShaderFamily family, string? shaderName) => family switch
    {
        UnityShaderFamily.LilToon => Read(mat, "_StencilRef", "_StencilReadMask", "_StencilWriteMask", "_StencilComp", "_StencilPass", "_StencilZFail", 8f),
        UnityShaderFamily.Xiexe => Read(mat, "_Stencil", null, null, "_StencilComp", "_StencilOp", null, 0f),
        UnityShaderFamily.UnityChanToon => Uts(mat, shaderName),
        // the newest UTS is named Toon/Toon and lands in the plain toon family, its mode and number give it away
        UnityShaderFamily.Toon when mat.HasProperty("_StencilMode") && mat.HasProperty("_StencilNo") => Uts(mat, shaderName),
        _ => null,
    };

    // lilToon keeps a set for the hull, the others put one stencil on every pass, hull too
    public static State? Outline(UnityMaterialData mat, UnityShaderFamily family, string? shaderName) => family switch
    {
        UnityShaderFamily.LilToon => Read(mat, "_OutlineStencilRef", "_OutlineStencilReadMask", "_OutlineStencilWriteMask",
            "_OutlineStencilComp", "_OutlineStencilPass", "_OutlineStencilZFail", 8f),
        _ => Surface(mat, family, shaderName),
    };

    public static void Apply(ToonExtendedMaterial toon, State surface)
    {
        toon.StencilReference.Value = surface.Reference;
        toon.StencilReadMask.Value = surface.ReadMask;
        toon.StencilWriteMask.Value = surface.WriteMask;
        toon.StencilCompare.Value = surface.Compare;
        toon.StencilPass.Value = surface.Pass;
        toon.StencilDepthFail.Value = surface.DepthFail;
    }

    public static void ApplyOutline(ToonExtendedMaterial toon, State hull)
    {
        toon.OutlineStencilReference.Value = hull.Reference;
        toon.OutlineStencilReadMask.Value = hull.ReadMask;
        toon.OutlineStencilWriteMask.Value = hull.WriteMask;
        toon.OutlineStencilCompare.Value = hull.Compare;
        toon.OutlineStencilPass.Value = hull.Pass;
        toon.OutlineStencilDepthFail.Value = hull.DepthFail;
    }

    // older UTS says it in the shader name, newer saves a mode with compare and ops to match, other stencil values unused
    private static State? Uts(UnityMaterialData mat, string? shaderName)
    {
        byte reference = Byte(mat.Float("_StencilNo", 1f));
        var name = shaderName ?? string.Empty;
        if (name.EndsWith("_StencilMask", StringComparison.OrdinalIgnoreCase))
            return new State(StencilComparison.Always, StencilOperation.Replace, StencilOperation.Keep, reference, 255, 255);
        if (name.EndsWith("_StencilOut", StringComparison.OrdinalIgnoreCase))
            return new State(StencilComparison.NotEqual, StencilOperation.Keep, StencilOperation.Keep, reference, 255, 255);
        int mode = Whole(mat.Float("_StencilMode", 0f), 0, 2);
        if (mode == 0)
            return null;
        float fallback = mode == 1 ? 6f : 8f;
        var state = new State((StencilComparison)Whole(mat.Float("_StencilComp", fallback), 0, 8),
            (StencilOperation)Whole(mat.Float("_StencilOpPass", mode == 2 ? 2f : 0f), 0, 7), StencilOperation.Keep, reference, 255, 255);
        return Asks(state) ? state : null;
    }

    private static State? Read(UnityMaterialData mat, string reference, string? readMask, string? writeMask, string compare,
        string pass, string? depthFail, float compareDefault)
    {
        if (!mat.HasProperty(compare))
            return null;
        var state = new State(
            (StencilComparison)Whole(mat.Float(compare, compareDefault), 0, 8),
            (StencilOperation)Whole(mat.Float(pass, 0f), 0, 7),
            depthFail != null ? (StencilOperation)Whole(mat.Float(depthFail, 0f), 0, 7) : StencilOperation.Keep,
            Byte(mat.Float(reference, 0f)),
            readMask != null ? Byte(mat.Float(readMask, 255f)) : (byte)255,
            writeMask != null ? Byte(mat.Float(writeMask, 255f)) : (byte)255);
        return Asks(state) ? state : null;
    }

    // Disabled, or Always that stores nothing, is no stencil
    private static bool Asks(State state) => state.Compare != StencilComparison.Disabled
        && (state.Compare != StencilComparison.Always || state.Pass != StencilOperation.Keep || state.DepthFail != StencilOperation.Keep);

    private static int Whole(float value, int min, int max) => System.Math.Clamp((int)MathF.Round(value), min, max);

    private static byte Byte(float value) => (byte)Whole(value, 0, 255);
}
