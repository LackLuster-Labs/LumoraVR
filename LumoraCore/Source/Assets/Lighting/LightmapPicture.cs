// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets;

// the renderer supplies the reader since core doesnt know the stored file layout - xlinka
public sealed class LightmapPicture
{
    public int Width { get; }
    public int Height { get; }
    public int LayerWidth { get; }
    public int LayerHeight { get; }
    public int Layers { get; }
    public bool Directional { get; }
    public bool BlockCompressed { get; }
    // how far the light was pushed to show it, in stops
    public float Stops { get; }
    public long FileBytes { get; }
    // rgba8 rows top down, colour encoded like any picture
    public byte[] Pixels { get; }

    public LightmapPicture(int width, int height, int layerWidth, int layerHeight, int layers, bool directional, bool blockCompressed,
        float stops, long fileBytes, byte[] pixels)
    {
        Width = width;
        Height = height;
        LayerWidth = layerWidth;
        LayerHeight = layerHeight;
        Layers = layers;
        Directional = directional;
        BlockCompressed = blockCompressed;
        Stops = stops;
        FileBytes = fileBytes;
        Pixels = pixels;
    }

    // file bytes and the longest side wanted, null when the file holds no light layer it can read, any thread
    public static Func<byte[], int, LightmapPicture?>? Reader { get; set; }

    private static readonly Dictionary<(Uri Url, int Side), WeakReference<LightmapPicture>> Seen = new();

    public static LightmapPicture? Cached(Uri url, int side)
    {
        lock (Seen)
            return Seen.TryGetValue((url, side), out var held) && held.TryGetTarget(out var picture) ? picture : null;
    }

    public static void Keep(Uri url, int side, LightmapPicture picture)
    {
        lock (Seen)
        {
            if (Seen.Count >= 32)
            {
                var gone = new List<(Uri, int)>();
                foreach (var (key, held) in Seen)
                {
                    if (!held.TryGetTarget(out _))
                        gone.Add(key);
                }
                foreach (var key in gone)
                    Seen.Remove(key);
                if (Seen.Count >= 32)
                    Seen.Clear();
            }
            Seen[(url, side)] = new WeakReference<LightmapPicture>(picture);
        }
    }
}
