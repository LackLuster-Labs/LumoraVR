// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// ours are dark plates with a quiet wash of their colour, the icon carries it and the words stay near white. a painted one
// keeps the colour it was given and the words go dark or light to read on it. hovered and in use only show by
// brightness, rim and shape, never by another colour - xlinka
internal static class ContextMenuPaint
{
    // Tone is the icon and the rim, the rest are plate colours
    public readonly struct Hue
    {
        public readonly color Tone;
        public readonly color Rest;
        public readonly color Hover;
        public readonly color On;

        public Hue(float hue, float lightness, float chroma)
        {
            Tone = ActionColour.Shade(lightness, chroma, hue);
            Rest = ActionColour.Shade(0.345f, 0.054f, hue);
            Hover = ActionColour.Shade(0.43f, 0.07f, hue);
            On = ActionColour.Shade(0.475f, 0.085f, hue);
        }
    }

    public struct Look
    {
        public color Ground;
        public color Edge;
        public float EdgeWidth;
        // Ink = words, Glyph = icon, Mark = switch or dot
        public color Ink;
        public color Glyph;
        public color Mark;
    }

    private static readonly Hue[] Hues = MakeHues();
    public static readonly Hue Red = new(21f, 0.74f, 0.115f);

    private static Hue[] MakeHues()
    {
        var hues = new Hue[ActionColour.Count];
        for (int slot = 0; slot < hues.Length; slot++)
            hues[slot] = ActionColour.IsLight(slot) ? new Hue(ActionColour.HueOf(slot), 0.85f, 0.08f) : new Hue(ActionColour.HueOf(slot), 0.76f, 0.10f);
        return hues;
    }

    public static Hue Of(int slot) => Hues[((slot % Hues.Length) + Hues.Length) % Hues.Length];

    // a little see through, but not enough for a white sky to wash the words out
    public const float Cover = 0.97f;

    private static readonly color Grey = DashTheme.Surface;
    private static readonly color GreyInk = color.Lerp(DashTheme.TextDim, DashTheme.Text, 0.1f);
    private static readonly color Hairline = new(1f, 1f, 1f, 0.12f);

    public static Look Calm(in Hue hue, bool enabled, bool switchable, float on, float hover, bool pressed)
    {
        if (!enabled)
        {
            return new Look
            {
                Ground = Grey.WithAlpha(Cover),
                Edge = Hairline,
                EdgeWidth = 1f,
                Ink = GreyInk,
                Glyph = color.Lerp(GreyInk, hue.Tone, 0.25f).WithAlpha(0.7f),
                Mark = GreyInk,
            };
        }
        var rest = switchable ? color.Lerp(hue.Rest, hue.On, on) : hue.Rest;
        var ground = color.Lerp(rest, switchable ? color.Lerp(hue.Hover, hue.On, on) : hue.Hover, hover);
        if (pressed)
            ground = color.Lerp(ground, DashTheme.Backdrop, 0.35f);
        var lit = color.Lerp(hue.Tone, DashTheme.Text, 0.55f);
        return new Look
        {
            Ground = ground.WithAlpha(Cover),
            Edge = color.Lerp(hue.Tone.WithAlpha(0.32f + 0.6f * on), lit, hover),
            EdgeWidth = 1f + MathF.Max(1.25f * hover, on),
            Ink = DashTheme.Text,
            // the icon brightens along with the plate so the contrast stays the same
            Glyph = color.Lerp(hue.Tone, lit, MathF.Max(hover, on * 0.7f)),
            Mark = color.Lerp(hue.Tone, lit, on * 0.5f),
        };
    }

    public static Look Painted(in color paint, color? words, bool enabled, float on, float hover, bool pressed)
    {
        var read = InkOn(paint);
        var ink = words ?? read;
        bool dark = Luminance(read) < Luminance(paint);
        // hover moves the plate colour away from the words, so contrast only ever goes up
        var ground = color.Lerp(paint, dark ? color.White : color.Black, 0.16f * hover + (pressed ? 0.12f : 0f));
        var look = new Look
        {
            Ground = ground.WithAlpha(1f),
            Edge = read.WithAlpha(0.22f + 0.78f * MathF.Max(hover, on)),
            EdgeWidth = 1f + 1.25f * MathF.Max(hover, on),
            Ink = ink,
            Glyph = ink,
            Mark = read,
        };
        if (!enabled)
        {
            look.Ground = color.Lerp(paint, Grey, 0.65f).WithAlpha(1f);
            look.Edge = Hairline;
            look.EdgeWidth = 1f;
            look.Ink = look.Glyph = look.Mark = InkOn(look.Ground);
        }
        return look;
    }

    // near black or near white, whichever contrasts more. under 4.5 to 1 it goes to pure black or white
    public static color InkOn(in color paint)
    {
        var light = DashTheme.Text;
        var dark = DashTheme.TextOnLight;
        bool takeLight = Contrast(light, paint) >= Contrast(dark, paint);
        var ink = takeLight ? light : dark;
        if (Contrast(ink, paint) >= Readable)
            return ink;
        return Contrast(color.White, paint) >= Contrast(color.Black, paint) ? color.White : color.Black;
    }

    public const float Readable = 4.5f;

    public static float Luminance(in color linear) => 0.2126f * linear.r + 0.7152f * linear.g + 0.0722f * linear.b;

    public static float Contrast(in color a, in color b)
    {
        float la = Luminance(a), lb = Luminance(b);
        return (MathF.Max(la, lb) + 0.05f) / (MathF.Min(la, lb) + 0.05f);
    }

    // values over 1 get scaled down together so the hue stays. white = none
    public static color? Chosen(in colorHDR tint)
    {
        if (tint.r >= 0.99f && tint.g >= 0.99f && tint.b >= 0.99f)
            return null;
        float top = MathF.Max(1f, MathF.Max(tint.r, MathF.Max(tint.g, tint.b)));
        return new color(Part(tint.r / top), Part(tint.g / top), Part(tint.b / top), 1f);
    }

    private static float Part(float value) => float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : 0f;
}
