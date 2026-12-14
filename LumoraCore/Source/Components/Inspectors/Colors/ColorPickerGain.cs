// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

internal sealed class ColorPickerGain
{
    private color _seen;
    private bool _hasValue;
    private bool _hdr;

    public color Color { get; private set; } = color.White;
    public float Gain { get; private set; } = 1f;

    public void Reset() => _hasValue = false;

    public bool Read(color value, bool hdr)
    {
        if (_hasValue && _hdr == hdr && _seen.Equals(value))
            return false;
        _seen = value;
        _hasValue = true;
        _hdr = hdr;
        Split(value, hdr, out var basis, out var gain);
        Color = basis;
        Gain = gain;
        return true;
    }

    public static void Split(color value, bool hdr, out color basis, out float gain)
    {
        float peak = MathF.Max(value.r, MathF.Max(value.g, value.b));
        gain = hdr && float.IsFinite(peak) && peak > 1f ? peak : 1f;
        basis = new color(value.r / gain, value.g / gain, value.b / gain, value.a);
    }

    public bool TryCompose(color basis, float gain, out color value)
    {
        value = basis;
        if (!float.IsFinite(gain) || gain < 0f)
            return false;
        if (!_hdr)
            return gain == 1f;

        // alpha-only edits must not round the original HDR channels through divide/multiply - xlinka
        if (_hasValue && gain == Gain && basis.r == Color.r && basis.g == Color.g && basis.b == Color.b)
            value = new color(_seen.r, _seen.g, _seen.b, basis.a);
        else
            value = new color(basis.r * gain, basis.g * gain, basis.b * gain, basis.a);
        return float.IsFinite(value.r) && float.IsFinite(value.g) && float.IsFinite(value.b);
    }

    public bool TryAdopt(color value, color basis, float gain)
    {
        if (!_hdr || !float.IsFinite(gain) || gain < 0f || basis.a != value.a
            || !float.IsFinite(basis.r) || !float.IsFinite(basis.g) || !float.IsFinite(basis.b)
            || !SameProduct(basis.r * gain, value.r) || !SameProduct(basis.g * gain, value.g)
            || !SameProduct(basis.b * gain, value.b))
            return false;
        Accept(value, basis, gain);
        return true;
    }

    private static bool SameProduct(float a, float b)
        => float.IsFinite(a) && float.IsFinite(b)
            && (a == b || MathF.Abs(a - b) <= MathF.Max(float.Epsilon * 4f, MathF.Max(MathF.Abs(a), MathF.Abs(b)) * 0.000001f));

    public void Accept(color value, color basis, float gain)
    {
        _seen = value;
        _hasValue = true;
        Color = basis;
        Gain = _hdr ? gain : 1f;
    }
}
