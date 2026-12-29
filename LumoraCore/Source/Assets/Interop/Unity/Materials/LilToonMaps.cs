// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Photos;
using StbImageSharp;

namespace Lumora.Core.Assets.Interop.Unity;

// lilToon layers our toon has no slot for, baked at import into one picture from the package's own textures. keys
// name what they draw from so two materials asking the same thing share one picture -xlinka
internal static class LilToonMaps
{
    private const string GlowPrefix = "lilglow:";
    private const string AlphaPrefix = "lilalpha:";
    private const string None = "-";
    private const int MaxSize = 2048;

    private static readonly ConditionalWeakTable<LocalDB, Dictionary<string, Uri>> _made = new();
    private static readonly Dictionary<string, Uri> _madeLoose = new(StringComparer.Ordinal);

    public static bool Known(string? key)
        => key != null && (key.StartsWith(GlowPrefix, StringComparison.Ordinal) || key.StartsWith(AlphaPrefix, StringComparison.Ordinal));

    // what the glow colour multiplies: emission map times blend mask, pulled toward the albedo by the main strength.
    // a lone map or mask goes on as it is, only a mix gets baked
    public static UnityTextureSlot? Glow(UnityMaterialData mat, UnityTextureSlot? main)
    {
        var map = mat.Texture("_EmissionMap");
        var mask = mat.Texture("_EmissionBlendMask");
        float tint = main == null ? 0f : System.Math.Clamp(mat.Float("_EmissionMainStrength"), 0f, 1f);
        if (tint < 1e-3f)
        {
            if (map == null)
                return mask;
            if (mask == null)
                return map;
        }
        else if (tint > 0.999f && map == null && mask == null)
            return main;
        // one picture holds the mix in the main UVs, a tiled or shifted part cant share them
        if (!Plain(main) || !Plain(map) || !Plain(mask))
            return mask ?? map;
        string key = string.Create(CultureInfo.InvariantCulture, $"{GlowPrefix}{Id(main)}|{Id(map)}|{Id(mask)}|{tint:0.###}");
        return new UnityTextureSlot(key, float2.One, float2.Zero);
    }

    // the main texture with its alpha run through the alpha mask, red channel scaled and offset then 1 replace,
    // 2 multiply, 3 add, 4 subtract. keeps the main texture's tiling, the mask reads in those UVs
    public static UnityTextureSlot? Alpha(UnityMaterialData mat, UnityTextureSlot? main)
    {
        int mode = (int)MathF.Round(mat.Float("_AlphaMaskMode"));
        var mask = mat.Texture("_AlphaMask");
        if (mode is < 1 or > 4 || mask == null || main?.Guid == null || !Plain(mask))
            return null;
        string key = string.Create(CultureInfo.InvariantCulture,
            $"{AlphaPrefix}{main.Value.Guid}|{mask.Value.Guid}|{mode}|{mat.Float("_AlphaMaskScale", 1f):0.####}|{mat.Float("_AlphaMaskValue"):0.####}");
        return new UnityTextureSlot(key, main.Value.Scale, main.Value.Offset);
    }

    private static bool Plain(UnityTextureSlot? slot)
        => slot is not { } s || (s.Scale == float2.One && s.Offset == float2.Zero);

    private static string Id(UnityTextureSlot? slot) => slot?.Guid ?? None;

    public static async Task<Uri?> ImportAsync(string key, UnityPackageArchive archive, LocalDB? localDB)
    {
        var made = localDB != null ? _made.GetValue(localDB, _ => new Dictionary<string, Uri>(StringComparer.Ordinal)) : _madeLoose;
        lock (made)
            if (made.TryGetValue(key, out var existing))
                return existing;
        var png = await Task.Run(() => Bake(key, archive)).ConfigureAwait(false);
        if (png == null)
            return null;
        Uri? uri;
        if (localDB != null)
        {
            var local = await localDB.SaveAssetAsync(png, ".png").ConfigureAwait(false);
            uri = string.IsNullOrEmpty(local) ? null : new Uri(local);
        }
        else
        {
            string path = Path.Combine(PathResolver.TempPath, "liltoon-" + Guid.NewGuid().ToString("N") + ".png");
            await File.WriteAllBytesAsync(path, png).ConfigureAwait(false);
            uri = new Uri(path);
        }
        if (uri != null)
            lock (made)
                made[key] = uri;
        return uri;
    }

    private static byte[]? Bake(string key, UnityPackageArchive archive)
    {
        try
        {
            return key.StartsWith(GlowPrefix, StringComparison.Ordinal) ? BakeGlow(key[GlowPrefix.Length..].Split('|'), archive)
                : BakeAlpha(key[AlphaPrefix.Length..].Split('|'), archive);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"LilToonMaps: '{key}' not baked ({ex.Message})");
            return null;
        }
    }

    private static byte[]? BakeGlow(string[] parts, UnityPackageArchive archive)
    {
        if (parts.Length != 4 || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float tint))
            return null;
        // the small parts first, a missing one stops it before the big main texture gets decoded
        var map = Load(archive, parts[1]);
        var mask = Load(archive, parts[2]);
        // a part named but unreadable would light the whole surface, no picture is safer
        if ((parts[1] != None && map == null) || (parts[2] != None && mask == null))
            return null;
        var main = tint > 0f ? Load(archive, parts[0]) : null;
        if (tint > 0f && main == null)
            return null;
        var (width, height) = Size(main, map, mask);
        var rgba = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            Span<float> m = stackalloc float[4], k = stackalloc float[4], a = stackalloc float[4];
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width, v = (y + 0.5f) / height;
                Sample(map, u, v, m);
                Sample(mask, u, v, k);
                Sample(main, u, v, a);
                float weight = m[3] * k[3];
                int at = (y * width + x) * 4;
                for (int c = 0; c < 3; c++)
                    rgba[at + c] = Encode(m[c] * k[c] * weight * (1f + (a[c] - 1f) * tint));
                rgba[at + 3] = 255;
            }
        });
        return PhotoEncoder.Png(rgba, width, height);
    }

    private static byte[]? BakeAlpha(string[] parts, UnityPackageArchive archive)
    {
        if (parts.Length != 5 || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)
            || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float scale)
            || !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float offset))
            return null;
        var mask = Load(archive, parts[1]);
        var main = mask != null ? Load(archive, parts[0]) : null;
        if (main == null || mask == null)
            return null;
        var (width, height) = Size(main, null, mask);
        var rgba = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            Span<float> k = stackalloc float[4];
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width, v = (y + 0.5f) / height;
                Sample(mask, u, v, k);
                float cut = System.Math.Clamp(k[0] * scale + offset, 0f, 1f);
                int at = (y * width + x) * 4;
                // colour as the main texture stores it, no trip through linear and back
                main.Raw(u, v, rgba, at);
                float alpha = rgba[at + 3] / 255f;
                alpha = mode switch
                {
                    1 => cut,
                    2 => alpha * cut,
                    3 => System.Math.Clamp(alpha + cut, 0f, 1f),
                    _ => System.Math.Clamp(alpha - cut, 0f, 1f),
                };
                rgba[at + 3] = (byte)MathF.Round(alpha * 255f);
            }
        });
        return PhotoEncoder.Png(rgba, width, height);
    }

    // the biggest part sets the size, never past MaxSize
    private static (int, int) Size(Picture? a, Picture? b, Picture? c)
    {
        int w = 1, h = 1;
        foreach (var p in new[] { a, b, c })
            if (p != null)
            {
                w = System.Math.Max(w, p.Width);
                h = System.Math.Max(h, p.Height);
            }
        return (System.Math.Min(w, MaxSize), System.Math.Min(h, MaxSize));
    }

    // linear light, alpha as stored. no picture reads as white the way the shader's own default does
    private static void Sample(Picture? picture, float u, float v, Span<float> into)
    {
        if (picture == null)
        {
            into[0] = into[1] = into[2] = into[3] = 1f;
            return;
        }
        picture.Bilinear(u, v, into);
    }

    private static readonly float[] ToLinear = BuildToLinear();

    private static float[] BuildToLinear()
    {
        var table = new float[256];
        for (int i = 0; i < 256; i++)
        {
            float s = i / 255f;
            table[i] = s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
        }
        return table;
    }

    private static byte Encode(float linear)
    {
        linear = System.Math.Clamp(linear, 0f, 1f);
        float s = linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1f / 2.4f) - 0.055f;
        return (byte)MathF.Round(s * 255f);
    }

    private static Picture? Load(UnityPackageArchive archive, string guid)
    {
        if (guid == None || archive.Find(guid) is not { File: { } file } asset)
            return null;
        if (UnityPackageArchive.IsSavedAsset(asset))
        {
            if (archive.ObjectDocument(guid, UnityTexturePixels.TextureClass) is not { ClassId: UnityTexturePixels.TextureClass } doc
                || UnityTexturePixels.Decode(doc.Body, out _) is not { Hdr: false } pixels)
                return null;
            return new Picture(pixels.Width, pixels.Height, pixels.Pixels, !pixels.Linear);
        }
        if (!UnityPackageImporter.ReadableImages.Contains(asset.Extension))
            return null;
        using var stream = File.OpenRead(file);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        if (image?.Data == null || image.Width <= 0 || image.Height <= 0)
            return null;
        return new Picture(image.Width, image.Height, image.Data, !UnityPackageImporter.TextureSettings(asset.Meta).Linear);
    }

    // rows top down, wraps like a repeating texture
    private sealed class Picture
    {
        public readonly int Width, Height;
        private readonly byte[] _rgba;
        private readonly bool _srgb;

        public Picture(int width, int height, byte[] rgba, bool srgb)
        {
            Width = width;
            Height = height;
            _rgba = rgba;
            _srgb = srgb;
        }

        private int Index(int x, int y)
        {
            x %= Width;
            y %= Height;
            if (x < 0) x += Width;
            if (y < 0) y += Height;
            return (y * Width + x) * 4;
        }

        public void Bilinear(float u, float v, Span<float> into)
        {
            float fx = u * Width - 0.5f, fy = v * Height - 0.5f;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            into[0] = into[1] = into[2] = into[3] = 0f;
            Add(Index(x0, y0), (1f - tx) * (1f - ty), into);
            Add(Index(x0 + 1, y0), tx * (1f - ty), into);
            Add(Index(x0, y0 + 1), (1f - tx) * ty, into);
            Add(Index(x0 + 1, y0 + 1), tx * ty, into);
        }

        private void Add(int at, float weight, Span<float> into)
        {
            for (int c = 0; c < 3; c++)
                into[c] += (_srgb ? ToLinear[_rgba[at + c]] : _rgba[at + c] / 255f) * weight;
            into[3] += _rgba[at + 3] / 255f * weight;
        }

        public void Raw(float u, float v, byte[] into, int at)
        {
            float fx = u * Width - 0.5f, fy = v * Height - 0.5f;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            int a = Index(x0, y0), b = Index(x0 + 1, y0), c = Index(x0, y0 + 1), d = Index(x0 + 1, y0 + 1);
            for (int i = 0; i < 4; i++)
            {
                float top = _rgba[a + i] + (_rgba[b + i] - _rgba[a + i]) * tx;
                float bottom = _rgba[c + i] + (_rgba[d + i] - _rgba[c + i]) * tx;
                into[at + i] = (byte)MathF.Round(top + (bottom - top) * ty);
            }
        }
    }
}
