// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Globalization;

namespace Lumora.Core.Assets;

internal static class RenderModeText
{
    public static bool IsBlended(BlendMode blend)
        => blend is BlendMode.Alpha or BlendMode.Transparent or BlendMode.Additive or BlendMode.Multiply;

    public static string Cull(Culling culling) => culling switch
    {
        Culling.Front => "cull_front",
        Culling.None => "cull_disabled",
        _ => "cull_back"
    };

    // for a pass that writes ALPHA. godots blend_add bloody weights colour by alpha, Transparent is premultiplied
    public static string Blend(BlendMode blend) => blend switch
    {
        BlendMode.Additive => "blend_add",
        BlendMode.Multiply => "blend_mul",
        BlendMode.Transparent => "blend_premul_alpha",
        _ => "blend_mix"
    };

    // godot depth test is normal, inverted or off, nothing else. Less/LessOrEqual normal, Greater/GreaterOrEqual
    // inverted, Always/Disabled off
    // Equal and NotEqual have no equivalent and keep the normal test. Never is the callers job, draw nothing
    public static string DepthTest(ZTest test) => test switch
    {
        ZTest.Always or ZTest.Disabled => "depth_test_disabled",
        ZTest.Greater or ZTest.GreaterOrEqual => "depth_test_inverted",
        _ => string.Empty
    };

    // HACKHACK godots stencil writes its one compare value wherever the test passes, fucking useless. Replace stores
    // the ID, other ops store what a cleared buffer would hold
    // test compares ID & read mask, write stores value & write mask
    public static string Stencil(StencilComparison comparison, StencilOperation operation, byte id, byte writeMask, byte readMask)
    {
        if (comparison is StencilComparison.Disabled or StencilComparison.Never)
            return string.Empty;
        bool read = comparison != StencilComparison.Always;
        bool write = operation != StencilOperation.Keep;
        if (!read && !write)
            return string.Empty;
        int value = read ? id & readMask : Stored(operation, id) & writeMask;
        return "stencil_mode " + (read ? "read, " : string.Empty) + (write ? "write, " : string.Empty)
            + Compare(comparison) + ", " + value.ToString(CultureInfo.InvariantCulture) + ";\n";
    }

    // a test that can fail, Never too, so a surface carrying one has to draw in the alpha pass - xlinka
    public static bool StencilReads(StencilComparison comparison)
        => comparison is not (StencilComparison.Disabled or StencilComparison.Always);

    // with the depth fail op, kept when it stores what pass does. Never tests 0 greater, godot has no compare_never - xlinka
    public static string Stencil(StencilComparison comparison, StencilOperation pass, StencilOperation depthFail, byte id,
        byte writeMask, byte readMask)
    {
        if (comparison == StencilComparison.Disabled)
            return string.Empty;
        if (comparison == StencilComparison.Never)
            return "stencil_mode read, compare_greater, 0;\n";
        bool read = comparison != StencilComparison.Always;
        bool write = pass != StencilOperation.Keep;
        bool writeFail = depthFail != StencilOperation.Keep && (!write || Stored(depthFail, id) == Stored(pass, id));
        if (!read && !write && !writeFail)
            return string.Empty;
        int value = read ? id & readMask : Stored(write ? pass : depthFail, id) & writeMask;
        return "stencil_mode " + (read ? "read, " : string.Empty) + (write ? "write, " : string.Empty)
            + (writeFail ? "write_depth_fail, " : string.Empty) + Compare(comparison) + ", "
            + value.ToString(CultureInfo.InvariantCulture) + ";\n";
    }

    private static int Stored(StencilOperation operation, byte id) => operation switch
    {
        StencilOperation.Zero or StencilOperation.DecrementSaturate => 0,
        StencilOperation.IncrementSaturate or StencilOperation.IncrementWrap => 1,
        StencilOperation.DecrementWrap or StencilOperation.Invert => 255,
        _ => id
    };

    private static string Compare(StencilComparison comparison) => comparison switch
    {
        StencilComparison.Less => "compare_less",
        StencilComparison.Equal => "compare_equal",
        StencilComparison.LessOrEqual => "compare_less_or_equal",
        StencilComparison.Greater => "compare_greater",
        StencilComparison.NotEqual => "compare_not_equal",
        StencilComparison.GreaterOrEqual => "compare_greater_or_equal",
        _ => "compare_always"
    };
}
