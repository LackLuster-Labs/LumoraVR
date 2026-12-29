// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Photos;

namespace Lumora.Core.Assets.Interop.Unity;

internal static class UnityCubemapSource
{
    private enum Layout { Faces, Panorama, Ball }

    private const int MaxWidth = 4096;
    // a ball image holds far less of the sphere than its pixel count suggests, and reflections read it soft anyway
    private const int MaxBallWidth = 2048;

    private static readonly ConditionalWeakTable<UnityPackageArchive, Dictionary<string, Uri?>> _done = new();

    // the importer settings a made picture carries onto every cubemap that shows it, by address
    private static readonly ConcurrentDictionary<string, bool> _noMips = new(StringComparer.Ordinal);

    // key = the texture's own key when it sits inside an asset file with others
    public static async Task<Uri?> ImportAsync(UnityPackageArchive archive, UnityPackageAsset asset, LocalDB? localDB, List<string> notes, string? key = null)
    {
        key ??= asset.Guid;
        var done = _done.GetValue(archive, _ => new Dictionary<string, Uri?>(StringComparer.OrdinalIgnoreCase));
        lock (done)
            if (done.TryGetValue(key, out var known))
                return known;
        Uri? uri = null;
        try
        {
            uri = await Convert(archive, asset, key, localDB, notes).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            notes.Add($"{Path.GetFileName(asset.Path)}: the cubemap could not be made ({ex.Message}).");
        }
        lock (done)
            done[key] = uri;
        return uri;
    }

    // a cubemap made from a picture this importer wrote, set the way the package's importer settings asked
    public static void Apply(StaticCubemap cubemap, Uri? uri)
    {
        if (uri != null && _noMips.ContainsKey(uri.OriginalString))
            cubemap.GenerateMipmaps.Value = false;
    }

    private static async Task<Uri?> Convert(UnityPackageArchive archive, UnityPackageAsset asset, string key, LocalDB? localDB, List<string> notes)
    {
        if (asset.File == null)
            return null;
        bool hdr;
        byte[]? pixels;
        int w, h;
        if (UnityPackageArchive.IsSavedAsset(asset))
        {
            string? unsupported = null;
            var saved = archive.ObjectDocument(key, UnityTexturePixels.TextureClass) is { ClassId: UnityTexturePixels.TextureClass } doc
                ? UnityTexturePixels.Decode(doc.Body, out unsupported)
                : null;
            if (saved == null)
            {
                notes.Add((unsupported != null
                    ? Lumora.Core.Components.Import.UnityImportLocale.TextureFormat(Path.GetFileName(asset.Path), unsupported)
                    : Lumora.Core.Components.Import.UnityImportLocale.TextureUnreadable(Path.GetFileName(asset.Path))).Resolve());
                return null;
            }
            return await Project(saved.Pixels, saved.Width, saved.Height, saved.Hdr, Settings(asset.Meta) with { Mipmaps = saved.Mipmaps }, key, localDB)
                .ConfigureAwait(false);
        }
        var bytes = await File.ReadAllBytesAsync(asset.File).ConfigureAwait(false);
        hdr = TextureMetadata.DetectHdr(bytes);
        if (hdr)
        {
            try
            {
                pixels = TextureVariantStore.DecodeRgbaHalf(bytes, out w, out h);
            }
            catch (InvalidDataException ex)
            {
                notes.Add($"{Path.GetFileName(asset.Path)}: the cubemap's picture could not be read ({ex.Message}).");
                return null;
            }
        }
        else if (GifDecoder.IsGif(bytes))
            pixels = GifDecoder.DecodeFirstFrame(bytes, out w, out h);
        else
            pixels = TextureVariantStore.DecodeRgba(bytes, out w, out h);
        if (pixels == null || w <= 0 || h <= 0)
        {
            notes.Add($"{Path.GetFileName(asset.Path)}: the cubemap's picture could not be read.");
            return null;
        }
        return await Project(pixels, w, h, hdr, Settings(asset.Meta), key, localDB).ConfigureAwait(false);
    }

    // RGBA8 or RGBA half pixels, top row first, onto one panorama
    private static async Task<Uri?> Project(byte[] pixels, int w, int h, bool hdr, ImportSettings settings, string key, LocalDB? localDB)
    {
        var layout = LayoutOf(settings.Mode, w, h);
        int width = layout switch
        {
            Layout.Faces => System.Math.Min(MaxWidth, 4 * FaceEdge(w, h)),
            Layout.Panorama => System.Math.Min(MaxWidth, w),
            _ => System.Math.Min(MaxBallWidth, System.Math.Max(w, h)),
        };
        // the importer's max size is the face edge, a panorama four faces wide carries it
        if (settings.MaxSize > 0)
            width = System.Math.Min(width, 4 * settings.MaxSize);
        width = System.Math.Max(16, width & ~1);
        int height = width / 2;
        var source = new Source(pixels, w, h, layout, hdr);
        var panorama = new byte[(long)width * height * (hdr ? 8 : 4)];
        Parallel.For(0, height, y =>
        {
            Span<float> c = stackalloc float[4];
            float v = (y + 0.5f) / height;
            for (int x = 0; x < width; x++)
            {
                var ours = CubemapProjector.PanoramaUvToDirection((x + 0.5f) / width, v);
                source.Sample(new float3(-ours.x, ours.y, ours.z), c);
                long at = (long)y * width + x;
                if (hdr)
                {
                    var target = panorama.AsSpan((int)(at * 8), 8);
                    BinaryPrimitives.WriteUInt16LittleEndian(target, ExrDecoder.HalfBits(c[0]));
                    BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(2), ExrDecoder.HalfBits(c[1]));
                    BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(4), ExrDecoder.HalfBits(c[2]));
                    BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(6), 0x3C00);
                }
                else
                {
                    for (int i = 0; i < 4; i++)
                        panorama[at * 4 + i] = (byte)System.Math.Clamp((int)MathF.Round(c[i]), 0, 255);
                }
            }
        });

        // HDR stays half float, a lossless EXR of what was read
        var file = hdr ? ExrWriter.WriteHalfRgb(panorama, width, height) : PhotoEncoder.Png(panorama, width, height);
        string extension = hdr ? ".exr" : ".png";
        Uri? uri;
        if (localDB != null)
        {
            var local = await localDB.SaveAssetAsync(file, extension).ConfigureAwait(false);
            uri = string.IsNullOrEmpty(local) ? null : new Uri(local);
        }
        else
        {
            string path = Path.Combine(PathResolver.TempPath, "cubemap-" + key.Replace(':', '_') + extension);
            await File.WriteAllBytesAsync(path, file).ConfigureAwait(false);
            uri = new Uri(path);
        }
        if (uri != null && !settings.Mipmaps)
            _noMips[uri.OriginalString] = true;
        return uri;
    }

    private static int FaceEdge(int w, int h)
    {
        if (w == 6 * h) return h;
        if (h == 6 * w) return w;
        if (w * 3 == h * 4) return w / 4;
        return h / 4;
    }

    private readonly record struct ImportSettings(int Mode, bool Mipmaps, int MaxSize);

    // the build target's own max size when it overrides, else the default one, else the old single field
    private static ImportSettings Settings(string? metaText)
    {
        if (string.IsNullOrEmpty(metaText) || UnityYaml.ParseMapping(metaText)["TextureImporter"] is not { } importer)
            return new ImportSettings(6, true, 0);
        int mode = importer["generateCubemap"]?.Int(6) ?? 6;
        bool mipmaps = importer["mipmaps"]?["enableMipMap"]?.Int(1) != 0;
        int maxSize = importer["maxTextureSize"]?.Int(0) ?? 0;
        int fallback = 0, standalone = 0;
        if (importer["platformSettings"] is UnitySeq platforms)
        {
            foreach (var platform in platforms.Items)
            {
                string? target = platform["buildTarget"]?.Text;
                int size = platform["maxTextureSize"]?.Int(0) ?? 0;
                if (target == "DefaultTexturePlatform")
                    fallback = size;
                else if (target == "Standalone" && (platform["overridden"]?.Int(0) ?? 0) != 0)
                    standalone = size;
            }
        }
        int chosen = standalone > 0 ? standalone : fallback > 0 ? fallback : maxSize;
        return new ImportSettings(mode, mipmaps, chosen);
    }

    private static Layout LayoutOf(int mode, int w, int h)
    {
        bool faces = w == 6 * h || h == 6 * w || w * 3 == h * 4 || h * 3 == w * 4;
        return mode switch
        {
            1 => Layout.Ball,
            2 => Layout.Panorama,
            5 when faces => Layout.Faces,
            _ => faces ? Layout.Faces : w == 2 * h ? Layout.Panorama : Layout.Ball,
        };
    }

    private sealed class Source
    {
        private readonly byte[] _pixels;
        private readonly int _w, _h;
        private readonly Layout _layout;
        private readonly bool _half;
        private readonly int _face;
        // each faces top-left corner in the image, in face units, and whether its upside down like the bottom face of
        // a vertical cross
        private readonly (int X, int Y, bool Turned)[] _cells = new (int, int, bool)[6];

        public Source(byte[] pixels, int w, int h, Layout layout, bool half)
        {
            _pixels = pixels;
            _w = w;
            _h = h;
            _layout = layout;
            _half = half;
            if (layout != Layout.Faces)
                return;
            _face = FaceEdge(w, h);
            if (w == 6 * h)
                for (int i = 0; i < 6; i++) _cells[i] = (i, 0, false);
            else if (h == 6 * w)
                for (int i = 0; i < 6; i++) _cells[i] = (0, i, false);
            else if (w * 3 == h * 4)
            {
                // +Y over the second column, -X +Z +X -Z across the middle, -Y under the second column
                _cells[0] = (2, 1, false); _cells[1] = (0, 1, false); _cells[2] = (1, 0, false);
                _cells[3] = (1, 2, false); _cells[4] = (1, 1, false); _cells[5] = (3, 1, false);
            }
            else
            {
                // vertical cross, -Z hangs under -Y rotated 180
                _cells[0] = (2, 1, false); _cells[1] = (0, 1, false); _cells[2] = (1, 0, false);
                _cells[3] = (1, 2, false); _cells[4] = (1, 1, false); _cells[5] = (1, 3, true);
            }
        }

        // RGBA as stored, 0-255 for 8 bit pictures and linear light for half float ones
        public void Sample(float3 dir, Span<float> rgba)
        {
            float len = MathF.Sqrt(dir.x * dir.x + dir.y * dir.y + dir.z * dir.z);
            if (len < 1e-8f)
            {
                Read(_w * 0.5f, _h * 0.5f, rgba);
                return;
            }
            var d = dir / len;
            switch (_layout)
            {
                case Layout.Faces:
                    {
                        var face = CubemapProjector.DirectionToFace(d, out float s, out float t);
                        var cell = _cells[(int)face];
                        if (cell.Turned)
                        {
                            s = 1f - s;
                            t = 1f - t;
                        }
                        float fx = (cell.X + System.Math.Clamp(s, 0f, 1f)) * _face;
                        float fy = (cell.Y + System.Math.Clamp(t, 0f, 1f)) * _face;
                        Read(System.Math.Clamp(fx, cell.X * _face + 0.5f, (cell.X + 1) * _face - 0.5f),
                            System.Math.Clamp(fy, cell.Y * _face + 0.5f, (cell.Y + 1) * _face - 0.5f), rgba);
                        return;
                    }
                case Layout.Panorama:
                    {
                        float u = 0.5f - MathF.Atan2(d.z, d.x) / (2f * MathF.PI);
                        u -= MathF.Floor(u);
                        float top = MathF.Acos(System.Math.Clamp(d.y, -1f, 1f)) / MathF.PI;
                        Read(u * _w, top * _h, rgba);
                        return;
                    }
                default:
                    {
                        float m = 2f * MathF.Sqrt(d.x * d.x + d.y * d.y + (d.z + 1f) * (d.z + 1f));
                        if (m < 1e-6f)
                            m = 1e-6f;
                        float s = d.x / m + 0.5f;
                        float up = d.y / m + 0.5f;
                        Read(s * _w, (1f - up) * _h, rgba);
                        return;
                    }
            }
        }

        // bilinear, clamped to the edges
        private void Read(float fx, float fy, Span<float> rgba)
        {
            fx -= 0.5f;
            fy -= 0.5f;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            int x1 = System.Math.Clamp(x0 + 1, 0, _w - 1), y1 = System.Math.Clamp(y0 + 1, 0, _h - 1);
            x0 = System.Math.Clamp(x0, 0, _w - 1);
            y0 = System.Math.Clamp(y0, 0, _h - 1);
            long i00 = (long)y0 * _w + x0, i10 = (long)y0 * _w + x1, i01 = (long)y1 * _w + x0, i11 = (long)y1 * _w + x1;
            for (int c = 0; c < 4; c++)
            {
                float top = At(i00, c) + (At(i10, c) - At(i00, c)) * tx;
                float bottom = At(i01, c) + (At(i11, c) - At(i01, c)) * tx;
                rgba[c] = top + (bottom - top) * ty;
            }
        }

        private float At(long texel, int channel) => _half
            ? (float)BinaryPrimitives.ReadHalfLittleEndian(_pixels.AsSpan((int)(texel * 8 + channel * 2), 2))
            : _pixels[texel * 4 + channel];
    }
}
