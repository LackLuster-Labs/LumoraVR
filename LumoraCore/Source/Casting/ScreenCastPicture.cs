// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Lumora.Core.Assets;
using Lumora.Core.Desktop;

namespace Lumora.Core.Casting;

// main-thread readers borrow the published RGBA8 array; copy it before the producer cycles back to that buffer in the three-buffer ring
// the producer builds the trailing mip chain, avoiding GPU minification aliasing - xlinka
public sealed unsafe class ScreenCastPicture : IDesktopFrameSource
{
    private const int Ring = 3;

    private readonly object _gate = new();
    private readonly byte[][] _ring = { Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>() };
    private int _newest = -1;
    private int _width;
    private int _height;
    private int _version;
    private static int _versions;

    // pictures published so far, 0 = nothing to show yet
    public int Published { get; private set; }

    public bool HasPicture => Published > 0;

    public bool HasMipmaps(int layer) => layer == 0;

    // the picture and every level under it to 1x1, each half the last, the layout the renderer takes in one buffer
    public static int Bytes(int width, int height)
    {
        int total = 0;
        int w = width, h = height;
        for (int level = TextureMetadata.FullMipCount(width, height); level > 0; level--)
        {
            total += w * h * 4;
            w = System.Math.Max(1, w >> 1);
            h = System.Math.Max(1, h >> 1);
        }
        return total;
    }

    // PRODUCER. the array to fill next, the picture itself in the first width * height * 4 bytes
    public byte[] Borrow(int width, int height)
    {
        lock (_gate)
        {
            int slot = (_newest + 1) % Ring;
            int length = Bytes(width, height);
            if (_ring[slot].Length != length)
                _ring[slot] = new byte[length];
            return _ring[slot];
        }
    }

    // PRODUCER. the array from the last Borrow is now the newest picture
    public void Publish(byte[] filled, int width, int height)
    {
        if (filled.Length != Bytes(width, height))
            return;
        BuildMips(filled, width, height);
        lock (_gate)
        {
            int slot = (_newest + 1) % Ring;
            if (!ReferenceEquals(_ring[slot], filled))
                return;
            _newest = slot;
            Volatile.Write(ref _width, width);
            Volatile.Write(ref _height, height);
            _version = Interlocked.Increment(ref _versions);
            Published++;
        }
    }

    // each level a 2x2 box of the one above, four channels at once in a word. rounding down then up keeps the levels
    // from drifting darker
    private static void BuildMips(byte[] pixels, int width, int height)
    {
        fixed (byte* bytes = pixels)
        {
            uint* from = (uint*)bytes;
            uint* into = from + width * height;
            int w = width, h = height;
            while (w > 1 || h > 1)
            {
                int nw = System.Math.Max(1, w >> 1), nh = System.Math.Max(1, h >> 1);
                for (int y = 0; y < nh; y++)
                {
                    uint* top = from + System.Math.Min(h - 1, y * 2) * w;
                    uint* bottom = from + System.Math.Min(h - 1, y * 2 + 1) * w;
                    uint* row = into + y * nw;
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = System.Math.Min(w - 1, x * 2), x1 = System.Math.Min(w - 1, x * 2 + 1);
                        row[x] = Up(Down(top[x0], top[x1]), Down(bottom[x0], bottom[x1]));
                    }
                }
                from = into;
                into += nw * nh;
                w = nw;
                h = nh;
            }
        }
    }

    private static uint Down(uint a, uint b) => (a & b) + (((a ^ b) & 0xFEFEFEFEu) >> 1);

    private static uint Up(uint a, uint b) => (a | b) - (((a ^ b) & 0xFEFEFEFEu) >> 1);

    public bool TryCopy(int layer, ref int version, ref byte[] pixels, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (layer != 0)
            return false;
        lock (_gate)
        {
            if (_newest < 0 || _version == version)
                return false;
            pixels = _ring[_newest];
            width = _width;
            height = _height;
            version = _version;
            return true;
        }
    }
}
