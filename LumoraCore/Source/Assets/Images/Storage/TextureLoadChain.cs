// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets;

// every rung is a real blob at a derived address, no manifest, negotiation or round trip to check it exists
// a rung is never larger than the request or above the quality cap, a temporary 2048 still eats 2048 VRAM -xlinka
public static class TextureLoadChain
{
    // progressive stops ascending in load order. each costs a gather plus a full GPU upload so two rungs not four
    // 128 gets pixels up, 512 is enough to read text
    public static readonly int[] LadderSizes = { 128, 512 };

    // pixel size a variant resolves to for this source longest edge. original = the source, buckets never upscale so
    // they clamp to it
    public static int Rank(TextureVariantId id, int sourceEdge)
    {
        if (sourceEdge <= 0)
            return id.IsOriginal ? 0 : id.MaxSize;
        return id.IsOriginal ? sourceEdge : System.Math.Min(id.MaxSize, sourceEdge);
    }

    public static List<TextureVariantId> Build(int sourceWidth, int sourceHeight, TextureVariantDescriptor descriptor)
    {
        var target = descriptor.ResolveVariant(sourceWidth, sourceHeight);
        var chain = new List<TextureVariantId>(LadderSizes.Length + 1);

        int sourceEdge = System.Math.Max(sourceWidth, sourceHeight);
        int targetEdge = Rank(target, sourceEdge);
        int ceiling = Ceiling(descriptor);

        foreach (int size in LadderSizes)
        {
            // >= sourceEdge because the generator skips non-shrinking buckets, a guaranteed miss
            if (size >= targetEdge || size > ceiling || size >= sourceEdge)
                continue;
            chain.Add(new TextureVariantId(size, target.Mipmaps, target.Compression));
        }

        chain.Add(target);
        return chain;
    }

    // 0 is uncapped in the descriptor, infinity in comparisons. mix them up and a capped world loads uncapped ffs
    public static int Ceiling(TextureVariantDescriptor descriptor) =>
        descriptor.MaxSize > 0 ? descriptor.MaxSize : int.MaxValue;

    public static bool TryPickBest(
        IEnumerable<TextureVariantId> available,
        TextureVariantId target,
        int sourceEdge,
        int ceiling,
        out TextureVariantId best)
    {
        best = default;
        if (available == null)
            return false;

        int targetEdge = Rank(target, sourceEdge);
        int bestEdge = 0;
        bool found = false;

        foreach (var candidate in available)
        {
            if (candidate.Mipmaps != target.Mipmaps || candidate.Compression != target.Compression)
                continue;

            int edge = Rank(candidate, sourceEdge);
            if (edge <= 0 || edge > targetEdge)
                continue;
            if (ceiling > 0 && edge > ceiling)
                continue;

            if (!found || edge > bestEdge)
            {
                best = candidate;
                bestEdge = edge;
                found = true;
            }
        }

        return found;
    }
}
