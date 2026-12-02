// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// THE TEXTURE SIZE CAP, AS A MEMORY CEILING. -xlinka
public static class CappedImageDecoder
{
    private static readonly SemaphoreSlim _wholeDecodes = new(1, 1);
    private static int _wholeWarned;
    private static int _wholeCount;

    // images over the cap that had to be decoded whole first, since startup
    public static int WholeDecodes => Volatile.Read(ref _wholeCount);

    public static byte[]? DecodeRgba(byte[] encoded, int cap, out int width, out int height, out int sourceWidth, out int sourceHeight)
    {
        width = height = sourceWidth = sourceHeight = 0;
        if (cap <= 0 || !ImageHeader.TryProbe(encoded, out var container, out sourceWidth, out sourceHeight)
            || System.Math.Max(sourceWidth, sourceHeight) <= cap)
        {
            var plain = TextureVariantStore.DecodeRgba(encoded, out width, out height);
            if (sourceWidth <= 0)
            {
                sourceWidth = width;
                sourceHeight = height;
            }
            return plain != null && cap > 0 && System.Math.Max(width, height) > cap ? Shrink(plain, ref width, ref height, cap) : plain;
        }

        var (targetWidth, targetHeight) = BoxReducer.Fit(sourceWidth, sourceHeight, cap);
        byte[]? reduced = container switch
        {
            ImageContainer.Png => PngRowDecoder.DecodeReduced(encoded, targetWidth, targetHeight, out _, out _),
            ImageContainer.Jpeg => JpegScaledDecoder.DecodeReduced(encoded, targetWidth, targetHeight, out _, out _),
            ImageContainer.Tga => TgaRowDecoder.DecodeReduced(encoded, targetWidth, targetHeight),
            ImageContainer.Bmp => BmpRowDecoder.DecodeReduced(encoded, targetWidth, targetHeight),
            ImageContainer.Psd => PsdRowDecoder.DecodeReduced(encoded, targetWidth, targetHeight),
            _ => null,
        };
        if (reduced != null)
        {
            width = targetWidth;
            height = targetHeight;
            return reduced;
        }

        if (MipSlicer.TrySlice(encoded, cap, out var sliced))
        {
            var level = TextureVariantStore.DecodeRgba(sliced, out width, out height);
            if (level != null)
                return System.Math.Max(width, height) > cap ? Shrink(level, ref width, ref height, cap) : level;
        }

        Whole(container);
        _wholeDecodes.Wait();
        try
        {
            var whole = TextureVariantStore.DecodeRgba(encoded, out width, out height);
            return whole == null ? null : Shrink(whole, ref width, ref height, cap);
        }
        finally
        {
            _wholeDecodes.Release();
        }
    }

    private sealed record HalfPicture(byte[] Pixels, int Width, int Height, int SourceWidth, int SourceHeight);

    private static readonly object _halfLock = new();
    private static readonly Dictionary<string, Lazy<HalfPicture>> _halfRunning = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, WeakReference<HalfPicture>> _halfKept = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> _halfBroken = new(StringComparer.Ordinal);

    // RGBA half floats, for float sources. the result is shared read-only between everything asking for the same picture
    // at the same cap, so a texture load and the import's ladder worker decode once between them
    // a picture that will not read throws InvalidDataException with its reason, the same reason every later time, never
    // decoded again -xlinka
    public static byte[]? DecodeRgbaHalf(byte[] encoded, int cap, out int width, out int height, out int sourceWidth, out int sourceHeight)
    {
        width = height = sourceWidth = sourceHeight = 0;
        if (encoded == null || encoded.Length == 0)
            return null;

        string key = TextureGpuCache.SourceToken(encoded) + ":" + encoded.Length + ":" + System.Math.Max(0, cap);
        Lazy<HalfPicture> job;
        lock (_halfLock)
        {
            if (_halfBroken.TryGetValue(key, out var reason))
                throw new InvalidDataException(reason);
            if (_halfKept.TryGetValue(key, out var kept) && kept.TryGetTarget(out var known))
                return Hand(known, out width, out height, out sourceWidth, out sourceHeight);
            if (!_halfRunning.TryGetValue(key, out job!))
                _halfRunning[key] = job = new Lazy<HalfPicture>(() => DecodeHalfOnce(encoded, cap), LazyThreadSafetyMode.ExecutionAndPublication);
        }

        HalfPicture picture;
        try
        {
            picture = job.Value;
        }
        catch (Exception ex)
        {
            string reason = ex is InvalidDataException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            lock (_halfLock)
            {
                _halfRunning.Remove(key);
                if (_halfBroken.Count > 256)
                    _halfBroken.Clear();
                _halfBroken[key] = reason;
            }
            throw new InvalidDataException(reason, ex);
        }

        lock (_halfLock)
        {
            _halfRunning.Remove(key);
            if (_halfKept.Count > 64)
            {
                var dead = new List<string>();
                foreach (var (k, weak) in _halfKept)
                    if (!weak.TryGetTarget(out _))
                        dead.Add(k);
                foreach (var k in dead)
                    _halfKept.Remove(k);
            }
            _halfKept[key] = new WeakReference<HalfPicture>(picture);
        }
        return Hand(picture, out width, out height, out sourceWidth, out sourceHeight);
    }

    private static byte[] Hand(HalfPicture picture, out int width, out int height, out int sourceWidth, out int sourceHeight)
    {
        width = picture.Width;
        height = picture.Height;
        sourceWidth = picture.SourceWidth;
        sourceHeight = picture.SourceHeight;
        return picture.Pixels;
    }

    private static HalfPicture DecodeHalfOnce(byte[] encoded, int cap)
    {
        int width, height;
        if (cap <= 0 || !ImageHeader.TryProbe(encoded, out var container, out int sourceWidth, out int sourceHeight)
            || System.Math.Max(sourceWidth, sourceHeight) <= cap)
        {
            var plain = TextureVariantStore.DecodeRgbaHalf(encoded, out width, out height)
                ?? throw new InvalidDataException("not a high dynamic range picture");
            int sw = width, sh = height;
            if (cap > 0 && System.Math.Max(width, height) > cap)
                plain = ShrinkHalf(plain, ref width, ref height, cap);
            return new HalfPicture(plain, width, height, sw, sh);
        }

        var (targetWidth, targetHeight) = BoxReducer.Fit(sourceWidth, sourceHeight, cap);
        var streamed = container switch
        {
            ImageContainer.Radiance => RadianceRowDecoder.DecodeReducedHalf(encoded, targetWidth, targetHeight),
            ImageContainer.Exr => ExrDecoder.DecodeReducedHalf(encoded, targetWidth, targetHeight),
            _ => null,
        };
        if (streamed != null)
            return new HalfPicture(streamed, targetWidth, targetHeight, sourceWidth, sourceHeight);

        Whole(container);
        _wholeDecodes.Wait();
        try
        {
            var whole = TextureVariantStore.DecodeRgbaHalf(encoded, out width, out height)
                ?? throw new InvalidDataException("not a high dynamic range picture");
            whole = ShrinkHalf(whole, ref width, ref height, cap);
            return new HalfPicture(whole, width, height, sourceWidth, sourceHeight);
        }
        finally
        {
            _wholeDecodes.Release();
        }
    }

    private static void Whole(ImageContainer container)
    {
        Interlocked.Increment(ref _wholeCount);
        int bit = 1 << (int)container;
        if ((Interlocked.Or(ref _wholeWarned, bit) & bit) == 0)
            Logger.Warn($"CappedImageDecoder: a {container} picture above the texture size cap is decoded whole before it is reduced; nothing here reads that format a piece at a time");
    }

    private static byte[] Shrink(byte[] rgba, ref int width, ref int height, int cap)
    {
        var (targetWidth, targetHeight) = BoxReducer.Fit(width, height, cap);
        var reduced = BoxReducer.Reduce(rgba, width, height, targetWidth, targetHeight);
        width = targetWidth;
        height = targetHeight;
        return reduced;
    }

    private static byte[] ShrinkHalf(byte[] half, ref int width, ref int height, int cap)
    {
        var (targetWidth, targetHeight) = BoxReducer.Fit(width, height, cap);
        var result = new byte[(long)targetWidth * targetHeight * 8];
        var sums = new double[(long)targetWidth * targetHeight * 4];
        var counts = new int[(long)targetWidth * targetHeight];
        for (int y = 0; y < height; y++)
        {
            int ty = (int)((long)y * targetHeight / height);
            for (int x = 0; x < width; x++)
            {
                int tx = (int)((long)x * targetWidth / width);
                long i = ((long)y * width + x) * 8;
                long t = (long)ty * targetWidth + tx;
                for (int c = 0; c < 4; c++)
                    sums[t * 4 + c] += (float)BitConverter.UInt16BitsToHalf((ushort)(half[i + c * 2] | half[i + c * 2 + 1] << 8));
                counts[t]++;
            }
        }
        for (long t = 0; t < counts.LongLength; t++)
        {
            int n = System.Math.Max(1, counts[t]);
            for (int c = 0; c < 4; c++)
            {
                ushort bits = BitConverter.HalfToUInt16Bits((Half)(float)(sums[t * 4 + c] / n));
                result[t * 8 + c * 2] = (byte)bits;
                result[t * 8 + c * 2 + 1] = (byte)(bits >> 8);
            }
        }
        width = targetWidth;
        height = targetHeight;
        return result;
    }
}
