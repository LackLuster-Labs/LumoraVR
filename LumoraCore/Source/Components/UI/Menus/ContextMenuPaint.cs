// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a slice of ours is bare dark ring with its colour on the rim and on the icon. under the pointer or in use the whole slice
// fills. one painted by its maker is always filled with exactly that colour and the words go dark or light to read on it.
// what state its in also shows by shape and brightness, never by colour alone - xlinka
internal static class ContextMenuPaint
{
    // Tone is the icon and the rim, the rest fill a slice
    public readonly struct Hue
    {
        public readonly color Tone;
        public readonly color Rest;
        public readonly color Hover;
        public readonly color On;

        public Hue(float hue, float lightness, float chroma, float strength = 1f)
        {
            Tone = ActionColour.Shade(lightness, chroma, hue);
            Rest = ActionColour.Shade(0.345f, 0.054f * strength, hue);
            On = ActionColour.Shade(0.36f, 0.07f * strength, hue);
            Hover = ActionColour.Shade(0.50f, 0.10f * strength, hue);
        }
    }

    public struct Look
    {
        // 0 = a thin arc on the rim, 1 = the whole slice
        public float Fill;
        // past the rim, 0 to 1
        public float Out;
        public color Ground;
        public color Edge;
        public float EdgeWidth;
        // what the words stand on once it has settled
        public color Under;
        // Ink = words, Glyph = icon, Mark = switch or dot
        public color Ink;
        public color Glyph;
        public color Mark;
    }

    private static readonly Hue[] Hues = MakeHues();
    // the one that has to look like red and not like brown
    public static readonly Hue Red = new(21f, 0.70f, 0.18f, 1.6f);

    private static Hue[] MakeHues()
    {
        var hues = new Hue[ActionColour.Count];
        for (int slot = 0; slot < hues.Length; slot++)
            hues[slot] = ActionColour.IsLight(slot) ? new Hue(ActionColour.HueOf(slot), 0.83f, 0.13f) : new Hue(ActionColour.HueOf(slot), 0.72f, 0.16f);
        return hues;
    }

    public static Hue Of(int slot) => Hues[((slot % Hues.Length) + Hues.Length) % Hues.Length];

    // a little see through, but not enough for a white sky to wash the words out
    public const float Cover = 0.985f;

    public static readonly color Plate = DashTheme.Panel.WithAlpha(Cover);
    private static readonly color GreyInk = color.Lerp(DashTheme.TextDim, DashTheme.Text, 0.1f);
    private static readonly color GreyRim = GreyInk.WithAlpha(0.16f);

    public static Look Calm(in Hue hue, bool enabled, float on, float hover, bool pressed)
    {
        if (!enabled)
        {
            return new Look
            {
                Ground = GreyRim,
                Edge = color.Transparent,
                Under = Plate,
                Ink = GreyInk,
                Glyph = color.Lerp(GreyInk, hue.Tone, 0.25f).WithAlpha(0.6f),
                Mark = GreyInk,
            };
        }
        var filled = color.Lerp(hue.On, hue.Hover, hover);
        if (pressed)
            filled = color.Lerp(filled, DashTheme.Backdrop.WithAlpha(1f), 0.45f);
        float fill = MathF.Max(on, hover);
        var lit = color.Lerp(hue.Tone, color.White, 0.35f);
        return new Look
        {
            Fill = fill,
            Out = hover * (pressed ? 0.3f : 1f),
            Ground = color.Lerp(hue.Tone.WithAlpha(0.88f), filled, fill),
            Edge = color.Lerp(hue.Tone, lit, pressed ? 1f : 0f).WithAlpha(fill),
            EdgeWidth = 1.3f + 0.5f * hover,
            Under = fill > 0f ? color.Lerp(Plate, filled, fill) : Plate,
            Ink = color.Lerp(DashTheme.Text, color.White, hover),
            Glyph = color.Lerp(hue.Tone, color.White, hover),
            Mark = color.Lerp(hue.Tone, color.White, hover),
        };
    }

    // the pieces outside the ring are always filled, quietly
    public static Look Piece(in Hue hue, bool enabled, float hover, bool pressed)
    {
        if (!enabled)
        {
            return new Look
            {
                Fill = 1f,
                Ground = Plate,
                Edge = color.White.WithAlpha(0.03f),
                EdgeWidth = 1f,
                Under = Plate,
                Ink = GreyInk,
                Glyph = color.Lerp(GreyInk, hue.Tone, 0.25f).WithAlpha(0.6f),
                Mark = GreyInk,
            };
        }
        var ground = color.Lerp(hue.Rest, hue.Hover, hover);
        if (pressed)
            ground = color.Lerp(ground, DashTheme.Backdrop.WithAlpha(1f), 0.45f);
        return new Look
        {
            Fill = 1f,
            Ground = ground.WithAlpha(Cover),
            Edge = hue.Tone.WithAlpha(0.55f + 0.45f * hover),
            EdgeWidth = 1.1f + 0.5f * hover,
            Under = ground.WithAlpha(Cover),
            Ink = color.Lerp(DashTheme.Text, color.White, hover),
            Glyph = color.Lerp(hue.Tone, color.White, hover),
            Mark = hue.Tone,
        };
    }

    public static Look Painted(in color paint, color? words, bool enabled, float on, float hover, bool pressed)
    {
        var read = InkOn(paint);
        var ink = words ?? read;
        bool dark = Luminance(read) < Luminance(paint);
        // hover moves the slice away from the words, so contrast only ever goes up
        var ground = color.Lerp(paint, dark ? color.White : color.Black, 0.16f * hover + (pressed ? 0.12f : 0f));
        var look = new Look
        {
            Fill = 1f,
            Out = hover * (pressed ? 0.3f : 1f),
            Ground = ground.WithAlpha(1f),
            Edge = read.WithAlpha(0.22f + 0.78f * MathF.Max(hover, on)),
            EdgeWidth = 1f + 1.25f * MathF.Max(hover, on),
            Ink = ink,
            Glyph = ink,
            Mark = read,
        };
        if (!enabled)
        {
            look.Ground = color.Lerp(paint, DashTheme.Surface, 0.65f).WithAlpha(1f);
            look.Edge = GreyRim;
            look.EdgeWidth = 1f;
            look.Ink = look.Glyph = look.Mark = InkOn(look.Ground);
        }
        look.Under = look.Ground;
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
