// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

public sealed partial class BakedLightingHook
{
    private async void LoadImported()
    {
        var color = Owner.ImportedColor.Asset;
        var direction = Owner.ImportedDirection.Asset;
        var mask = Owner.ImportedShadowMask.Asset;
        var probes = Owner.ImportedProbes.Asset;
        bool probesFailed = probes?.LoadState == AssetLoadState.Failed;
        if (Owner.ImportedColor.Target != null && color == null || (Owner.ImportedDirection.Target != null && direction == null)
            || (Owner.ImportedShadowMask.Target != null && mask == null)
            || Owner.ImportedProbes.Target != null && probes?.Positions == null && !probesFailed) return;
        var key = (color, direction, mask, Owner.ImportedEncoding.Value, Owner.DecodeMultiplier.Value,
            Owner.DecodeExponent.Value, Owner.ShadowMaskChannel.Value, Owner.ImportedSrgb.Value, probes);
        if (_imported == key) { PublishReady(); return; }
        _imported = key;
        _loading = true;
        try
        {
            var pixels = color == null ? null : await color.GetPixelsAsync() ?? throw new InvalidDataException("Lightmap image is unavailable");
            var dirs = direction == null ? null : await direction.GetPixelsAsync() ?? throw new InvalidDataException("Directional lightmap is unavailable");
            var masks = mask == null ? null : await mask.GetPixelsAsync() ?? throw new InvalidDataException("Shadowmask is unavailable");
            if (_destroyed || Owner.Data.Target != null || Owner.ImportedColor.Asset != color || Owner.ImportedProbes.Asset != probes) return;
            var data = pixels == null ? new LightmapGIData() : ConvertUnity(pixels, dirs, masks, key.Item4, key.Item5, key.Item6, key.Item7, key.Item8);
            Exception? probeError = probesFailed ? new InvalidDataException(probes!.LoadFailureReason) : null;
            if (probes?.Positions != null)
            {
                try { ApplyProbes(data, probes); }
                catch (Exception e) { probeError = e; }
            }
            if (pixels == null && probeError != null) { data.Dispose(); Install(null); }
            else Install(data);
            if (probeError != null) Fail(pixels == null ? "Could not load baked probes" : "Lightmaps loaded, but baked probes could not be used", probeError);
            PlatformNode.ShadowmaskMode = masks != null && key.Item7 >= 0
                ? LightmapGIData.ShadowmaskMode.Overlay : LightmapGIData.ShadowmaskMode.None;
        }
        catch (Exception e) { Fail("Could not load Unity lightmaps", e); Install(null); }
        finally { _loading = false; }
    }

    private static void ApplyProbes(LightmapGIData data, LightProbeAsset probes)
    {
        using var builder = new LightmapGI();
        if (!builder.HasMethod("import_probe_data")) throw new InvalidOperationException("This engine build needs the updated runtime-lightmaps patch for Unity probes");
        var positions = probes.Positions!; var coefficients = probes.Coefficients!;
        var points = new Vector3[positions.Length]; var sh = new Color[coefficients.Length];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(positions[i].x, positions[i].y, positions[i].z);
        for (int i = 0; i < sh.Length; i++) sh[i] = new Color(coefficients[i].x, coefficients[i].y, coefficients[i].z);
        builder.LightData = data;
        var error = (Error)builder.Call("import_probe_data", points, sh, false).AsInt32();
        builder.LightData = null;
        if (error != Error.Ok) throw new InvalidDataException("The baked probes do not form a usable volume (" + error + ")");
    }

    // a package's baked direction maps: half-Lambert divided by the direction texture's rebalance coefficient.
    // Godot stores the same linear-in-normal expression as L0, Y, Z, X packed SH layers.
    internal static LightmapGIData ConvertUnity(TexturePixels color, TexturePixels? direction, TexturePixels? mask,
        LightmapEncoding encoding, float multiplier, float exponent, int maskChannel, bool srgb)
    {
        int w = color.Width, h = color.Height;
        if (w <= 0 || h <= 0 || w > 8192 || h > 8192 || (long)w * h * (direction == null ? 8 : 32) > LightmapAsset.MaxBytes
            || direction != null && (direction.Width != w || direction.Height != h)
            || mask != null && (mask.Width != w || mask.Height != h)) throw new InvalidDataException("Incompatible Unity lightmap dimensions");
        multiplier = System.Math.Clamp(multiplier, 0f, 65504f);
        exponent = System.Math.Clamp(exponent, 0.01f, 8f);
        int count = checked(w * h);
        byte[][] layers = new byte[direction == null ? 1 : 4][];
        for (int i = 0; i < layers.Length; i++) layers[i] = new byte[count * 8];
        byte[]? shadow = mask != null && maskChannel is >= 0 and < 4 ? new byte[count * 8] : null;
        for (int i = 0; i < count; i++)
        {
            var c = Pixel(color, i);
            if (srgb) c = c.SrgbToLinear();
            float gain = encoding switch {
                LightmapEncoding.RGBM => multiplier * MathF.Pow(System.Math.Max(0f, c.A), exponent),
                LightmapEncoding.DoubleLdr => multiplier,
                _ => 1f,
            };
            c.R *= gain; c.G *= gain; c.B *= gain; c.A = 1f;
            if (direction != null)
            {
                var d = Pixel(direction, i);
                float balance = 0.5f / System.Math.Max(d.A, 0.0001f);
                c.R *= balance; c.G *= balance; c.B *= balance;
                // package world space is mirrored on X by the world importer.
                Write(layers[1], i, new Color(0.5f + (d.G - 0.5f) * 0.25f, 0, 0));
                Write(layers[2], i, new Color(0.5f + (d.B - 0.5f) * 0.25f, 0, 0));
                Write(layers[3], i, new Color(0.5f - (d.R - 0.5f) * 0.25f, 0, 0));
                // Direction is achromatic; each coefficient applies to all three light channels.
                for (int layer = 1; layer < 4; layer++)
                {
                    var half = MemoryMarshal.Cast<byte, Half>(layers[layer].AsSpan());
                    half[i * 4 + 1] = half[i * 4 + 2] = half[i * 4];
                }
            }
            Write(layers[0], i, c);
            if (shadow != null)
            {
                var m = Pixel(mask!, i);
                float value = maskChannel switch { 0 => m.R, 1 => m.G, 2 => m.B, _ => m.A };
                Write(shadow, i, new Color(value, value, value));
            }
        }
        var data = new LightmapGIData();
        data.SetUsesSphericalHarmonics(direction != null);
        data.Call("_set_uses_packed_directional", true);
        data.SetLightmapTextures(Upload(layers, w, h));
        if (shadow != null) data.SetShadowmaskTextures(Upload(new[] { shadow }, w, h));
        return data;
    }

    private static Color Pixel(TexturePixels pixels, int index)
    {
        if (pixels.IsHalf)
        {
            var p = MemoryMarshal.Cast<byte, Half>(pixels.Levels[0]);
            return new Color((float)p[index * 4], (float)p[index * 4 + 1], (float)p[index * 4 + 2], (float)p[index * 4 + 3]);
        }
        var b = pixels.Levels[0];
        return new Color(b[index * 4] / 255f, b[index * 4 + 1] / 255f, b[index * 4 + 2] / 255f, b[index * 4 + 3] / 255f);
    }

    private static void Write(byte[] pixels, int index, Color c)
    {
        var p = MemoryMarshal.Cast<byte, Half>(pixels.AsSpan());
        p[index * 4] = (Half)System.Math.Clamp(float.IsFinite(c.R) ? c.R : 0f, 0f, 65504f);
        p[index * 4 + 1] = (Half)System.Math.Clamp(float.IsFinite(c.G) ? c.G : 0f, 0f, 65504f);
        p[index * 4 + 2] = (Half)System.Math.Clamp(float.IsFinite(c.B) ? c.B : 0f, 0f, 65504f);
        p[index * 4 + 3] = (Half)c.A;
    }

    private static global::Godot.Collections.Array<TextureLayered> Upload(byte[][] layers, int width, int height)
    {
        var images = new global::Godot.Collections.Array<Image>();
        try
        {
            foreach (var pixels in layers) images.Add(Image.CreateFromData(width, height, false, Image.Format.Rgbah, pixels));
            var texture = new Texture2DArray();
            if (texture.CreateFromImages(images) != Error.Ok) throw new InvalidDataException("Could not upload Unity lightmap");
            return new() { texture };
        }
        finally { foreach (var image in images) image.Dispose(); }
    }
}
