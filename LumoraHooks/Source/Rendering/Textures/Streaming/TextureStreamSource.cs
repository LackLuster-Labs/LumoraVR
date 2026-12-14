// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// Recreate on full upload to reset to mip zero. Sweep fields belong to the main thread. - xlinka
internal sealed class TextureStreamSource
{
    public readonly string Directory;
    public readonly string Key;
    public readonly int Width;
    public readonly int Height;
    public readonly Image.Format Format;
    public readonly long[] Offsets;
    // upload this chain came from, one that came to nothing passes it on to the next one asked for
    public int Version;
    public readonly int MaxDrop;
    // how far it may go while nothing samples it, never short of MaxDrop
    public readonly int DeepDrop;

    public int Level;
    public long LowerSince = -1;
    public int LowerTo;
    public bool Asked;
    public bool Dead;

    public TextureStreamSource(string directory, string key, int width, int height, Image.Format format, long[] offsets, int version, int maxDrop,
        int deepDrop)
    {
        Directory = directory;
        Key = key;
        Width = width;
        Height = height;
        Format = format;
        Offsets = offsets;
        Version = version;
        MaxDrop = maxDrop;
        DeepDrop = deepDrop < maxDrop ? maxDrop : deepDrop;
    }

    public long FullBytes => Offsets[Offsets.Length - 1];

    // a level under the floor any sampled use would put it at, only a picture nothing samples sits there
    public bool BelowFloor => Level > MaxDrop;

    // what the card holds with this level on top
    public long BytesFrom(int level) => FullBytes - Offsets[level];
}
