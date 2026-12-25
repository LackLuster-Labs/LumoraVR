// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

// the picture a look's glow is multiplied by. the renderer only takes one, so a lens dirt picture wins and a tint then
// keeps only its brightness. a tint alone is one pixel of that colour, kept per colour so the eyes and a camera in two
// different tints never share one - xlinka
internal static class PostGlowMap
{
    public struct Map
    {
        public Texture2D? Picture;
        public float Strength;
        // on the glow's intensity, dirt adds glow where it is white rather than taking it away where it is dark
        public float Gain;
    }

    private const int MaxTints = 32;
    private static readonly Dictionary<Color, ImageTexture> _tints = new();

    public static Map Of(PostLook look)
    {
        if (look.BloomDirtIntensity > 0f && look.BloomDirt?.Hook is IGodotTexture { IsValid: true } dirt
            && dirt.GodotTexture2D is { } picture && GodotObject.IsInstanceValid(picture))
        {
            // the renderer does glow * mix(1, map, s). with s = d / (1 + d) and the glow times (1 + d) that is
            // glow * (1 + d * map), the dirt's light laid on top
            float amount = look.BloomDirtIntensity;
            var tint = look.BloomTint;
            float brightness = 0.2126f * tint.x + 0.7152f * tint.y + 0.0722f * tint.z;
            return new Map { Picture = picture, Strength = amount / (1f + amount), Gain = (1f + amount) * brightness };
        }
        return new Map { Picture = Tint(look.BloomTint), Strength = 1f, Gain = 1f };
    }

    private static ImageTexture? Tint(float3 tint)
    {
        if (tint == float3.One)
            return null;
        // in 64ths, a zone fading a tint in makes a few of these and not one a frame
        var key = new Color(Step(tint.x), Step(tint.y), Step(tint.z));
        if (_tints.TryGetValue(key, out var held) && GodotObject.IsInstanceValid(held))
            return held;
        if (_tints.Count >= MaxTints)
            _tints.Clear();
        var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgbah);
        image.SetPixel(0, 0, key);
        var texture = ImageTexture.CreateFromImage(image);
        _tints[key] = texture;
        return texture;
    }

    private static float Step(float value) => System.MathF.Round(value * 64f) / 64f;
}
