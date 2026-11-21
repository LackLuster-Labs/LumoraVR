// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Assets;

public enum TextureCompressionKind
{
    // always available
    None = 0,

    // intent only, block format and compression belong to the renderer, the only side that sees device support
    Block = 1,
}

// id string is filename and URI safe, unreserved chars only, and stable cos a peer builds URIs of variants its never seen -xlinka
public readonly struct TextureVariantId : IEquatable<TextureVariantId>
{
    // bump on generator output change like downscale filter or container layout. old blobs keep the old id and never get requested
    public const int CurrentVersion = 2;

    public static readonly int[] SizeBuckets = { 2048, 1024, 512, 256, 128 };

    // always exists for any source big enough to have variants
    public const int PreviewSize = 128;

    // 0 = no cap, source resolution
    public int MaxSize { get; }

    public bool Mipmaps { get; }

    public TextureCompressionKind Compression { get; }

    public int Version { get; }

    public TextureVariantId(int maxSize, bool mipmaps, TextureCompressionKind compression, int version = CurrentVersion)
    {
        MaxSize = System.Math.Max(0, maxSize);
        Mipmaps = mipmaps;
        Compression = compression;
        Version = version;
    }

    public bool IsOriginal => MaxSize <= 0;

    // compression is upload intent, the blob is RGBA8 either way so block-compression opt-outs read the same rung
    // no "compnone" blob exists or load falls through to the full-size image and the resolution cap goes out the window -xlinka
    public TextureVariantId Storage =>
        Compression == TextureCompressionKind.Block ? this : new TextureVariantId(MaxSize, Mipmaps, TextureCompressionKind.Block, Version);

    // e.g. v1-max1024-mips1-compblock, safe as a URI path segment and a filename fragment
    public string Identifier =>
        string.Create(CultureInfo.InvariantCulture,
            $"v{Version}-max{MaxSize}-mips{(Mipmaps ? 1 : 0)}-comp{(Compression == TextureCompressionKind.Block ? "block" : "none")}");

    public static bool TryParse(string? identifier, out TextureVariantId id)
    {
        id = default;
        if (string.IsNullOrEmpty(identifier))
            return false;

        int version = 0, maxSize = -1;
        bool mips = false;
        var compression = TextureCompressionKind.None;

        foreach (var part in identifier!.Split('-', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("v", StringComparison.Ordinal)
                && int.TryParse(part.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                version = v;
            else if (part.StartsWith("max", StringComparison.Ordinal)
                && int.TryParse(part.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
                maxSize = m;
            else if (part.StartsWith("mips", StringComparison.Ordinal))
                mips = part.EndsWith("1", StringComparison.Ordinal);
            else if (part.StartsWith("comp", StringComparison.Ordinal))
                compression = part.EndsWith("block", StringComparison.Ordinal)
                    ? TextureCompressionKind.Block : TextureCompressionKind.None;
            else
                return false;
        }

        if (version <= 0 || maxSize < 0)
            return false;

        id = new TextureVariantId(maxSize, mips, compression, version);
        return true;
    }

    public static List<TextureVariantId> PlanFor(int width, int height, bool mipmaps, TextureCompressionKind compression)
    {
        var plan = new List<TextureVariantId>();
        int longest = System.Math.Max(width, height);
        for (int i = SizeBuckets.Length - 1; i >= 0; i--)
        {
            int bucket = SizeBuckets[i];
            if (bucket < longest)
                plan.Add(new TextureVariantId(bucket, mipmaps, compression));
        }
        return plan;
    }

    // smallest bucket at or above cap, only if it actually shrinks the source
    // otherwise the original, a 512px texture capped at 1024 has nothing to load but the source
    public static TextureVariantId Select(int sourceWidth, int sourceHeight, int cap, bool mipmaps, TextureCompressionKind compression)
    {
        int longest = System.Math.Max(sourceWidth, sourceHeight);
        if (cap <= 0 || longest <= 0 || longest <= cap)
            return new TextureVariantId(0, mipmaps, compression);

        // snap the cap down to a generated bucket, other sizes have no blob
        int chosen = 0;
        foreach (int bucket in SizeBuckets)
        {
            if (bucket <= cap && bucket < longest)
            {
                chosen = bucket;
                break;
            }
        }
        return new TextureVariantId(chosen, mipmaps, compression);
    }

    // never upscales
    public (int width, int height) ResolveSize(int sourceWidth, int sourceHeight)
    {
        if (IsOriginal || sourceWidth <= 0 || sourceHeight <= 0)
            return (sourceWidth, sourceHeight);

        int longest = System.Math.Max(sourceWidth, sourceHeight);
        if (longest <= MaxSize)
            return (sourceWidth, sourceHeight);

        double scale = (double)MaxSize / longest;
        int w = System.Math.Max(1, (int)System.Math.Round(sourceWidth * scale));
        int h = System.Math.Max(1, (int)System.Math.Round(sourceHeight * scale));
        return (w, h);
    }

    public bool Equals(TextureVariantId other) =>
        MaxSize == other.MaxSize && Mipmaps == other.Mipmaps
        && Compression == other.Compression && Version == other.Version;

    public override bool Equals(object? obj) => obj is TextureVariantId other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(MaxSize, Mipmaps, Compression, Version);

    public override string ToString() => IsOriginal ? "original" : Identifier;

    public static bool operator ==(TextureVariantId a, TextureVariantId b) => a.Equals(b);
    public static bool operator !=(TextureVariantId a, TextureVariantId b) => !a.Equals(b);
}
