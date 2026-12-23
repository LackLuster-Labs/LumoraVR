// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets;

// one use of a picture in saved content, a provider's normal map tick and its size override (0 = the quality setting)
public readonly record struct GpuRungAsk(bool NormalMap, int Cap);

// READY GPU COPIES OF A SAVED PICTURE
// registered beside the rgba rungs, one per format family, target rung and use, made by the machine that saved the
// picture. a reader fetches the one its own upload would make and skips decode, mips and encode. block data is the same
// bits on every card of a family, it's the format choice that differs per device, and the id carries that choice plus
// the encoder version so a bump never serves an old copy
// OFF unless asked for: a copy's checksum says it arrived whole, not that it's the picture. LUMORA_READY_COPIES=1 reads
// and makes them, =read only reads, =make only makes -xlinka
public static class GpuRungs
{
    public const string Extension = ".lvblk";

    private static readonly string Switch = (Environment.GetEnvironmentVariable("LUMORA_READY_COPIES") ?? "").Trim().ToLowerInvariant();

    public static readonly bool Reading = Switch is "1" or "read";

    public static readonly bool Making = Switch is "1" or "make";

    // what the quality settings land on: desktop at full size, headsets, the deck and the middle preset at 2048
    private const int HeadsetCap = 2048;

    private static readonly BlockFamily[] Families = { BlockFamily.Bc, BlockFamily.Etc2 };

    // a copy well past the original's size costs more to download than the encode it saves. a headset's encode is
    // several times dearer, so it puts up with more. a maker sends none a reader would pass on
    public static bool WorthFetching(BlockFamily family, long copyBytes, long sourceBytes) =>
        sourceBytes <= 0 || copyBytes <= sourceBytes * (family == BlockFamily.Etc2 ? 4 : 2);

    public static string IdFor(BlockFamily family, TextureVariantId target, bool hasAlpha, bool normalMap) =>
        $"g{BlockChainEncoder.Version}-{(family == BlockFamily.Etc2 ? "etc2" : "bc")}-{target.Identifier}-a{(hasAlpha ? 1 : 0)}n{(normalMap ? 1 : 0)}";

    // null when that target can't have one: no family, no mips, not whole blocks or past the size cap
    public static GpuRungExpect? Expect(string baseHash, BlockFamily family, TextureVariantId target, int sourceWidth, int sourceHeight,
        bool hasAlpha, bool normalMap)
    {
        if (family == BlockFamily.None || !target.Mipmaps || target.Compression != TextureCompressionKind.Block || sourceWidth <= 0 || sourceHeight <= 0)
            return null;
        var (width, height) = target.ResolveSize(sourceWidth, sourceHeight);
        if (width < 4 || height < 4 || (width & 3) != 0 || (height & 3) != 0 || width > GpuRungFile.MaxEdge || height > GpuRungFile.MaxEdge)
            return null;
        var format = BlockChainEncoder.FormatFor(family, hasAlpha, width, height);
        var layout = BlockChainEncoder.Layout(width, height, true, format);
        if (layout[^1] > GpuRungFile.MaxPlainBytes)
            return null;
        return new GpuRungExpect(IdFor(family, target, hasAlpha, normalMap), baseHash, family, target, format, width, height,
            layout.Length - 1, layout[^1], hasAlpha, normalMap);
    }

    // what a save sends up for one picture, each family at the targets its readers land on, for every use found, smaller
    // targets first. asks null = nobody said how it's used, the plain use then. empty = every use opts out, nothing
    public static List<GpuRungExpect> Plan(string baseHash, TextureMetadata metadata, IReadOnlyCollection<GpuRungAsk>? asks)
    {
        var plan = new List<GpuRungExpect>();
        if (metadata == null || metadata.IsHdr || metadata.IsAnimated || metadata.Width <= 0 || metadata.Height <= 0 || asks is { Count: 0 })
            return plan;

        var uses = new HashSet<GpuRungAsk>();
        if (asks != null)
        {
            foreach (var ask in asks)
                uses.Add(new GpuRungAsk(ask.NormalMap || metadata.IsNormalMap, ask.Cap > 0 ? EngineSettings.SnapTextureSize(ask.Cap) : 0));
        }
        if (uses.Count == 0)
            uses.Add(new GpuRungAsk(metadata.IsNormalMap, 0));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var use in uses)
        {
            foreach (var family in Families)
            {
                foreach (int cap in CapsFor(family, use.Cap))
                {
                    var target = TextureVariantId.Select(metadata.Width, metadata.Height, cap, true, TextureCompressionKind.Block);
                    var rung = Expect(baseHash, family, target, metadata.Width, metadata.Height, metadata.HasAlpha, use.NormalMap);
                    if (rung != null && seen.Add(rung.Id))
                        plan.Add(rung);
                }
            }
        }
        plan.Sort((a, b) => a.PlainBytes != b.PlainBytes ? a.PlainBytes.CompareTo(b.PlainBytes) : a.Family.CompareTo(b.Family));
        return plan;
    }

    // a desktop with no cap reads the picture at full size, the deck and the middle preset at 2048, a headset never past
    // 2048. a provider's own size wins under either
    private static IEnumerable<int> CapsFor(BlockFamily family, int asked)
    {
        if (family == BlockFamily.Etc2)
        {
            yield return asked > 0 ? System.Math.Min(asked, HeadsetCap) : HeadsetCap;
            yield break;
        }
        if (asked > 0)
        {
            yield return asked;
            yield break;
        }
        yield return 0;
        yield return HeadsetCap;
    }

    // one copy from the levels a reader of that target holds: the picture decoded whole for the original target
    // (generateMipmaps on, as its upload asks), the decoded rgba rung for a smaller one. null when they can't take the
    // direct encode
    // the blob is from PixelBuffers, see GpuRungFile.Write. serial keeps the encode on the calling thread
    public static byte[]? Build(GpuRungExpect rung, byte[][] levels, bool generateMipmaps, bool serial = false)
    {
        if (!BlockChainEncoder.CanEncode(levels, rung.Width, rung.Height, generateMipmaps, out bool mipmaps) || !mipmaps)
            return null;
        var layout = BlockChainEncoder.Layout(rung.Width, rung.Height, true, rung.Format);
        if (layout.Length - 1 != rung.Levels || layout[^1] != rung.PlainBytes)
            return null;
        var blocks = PixelBuffers.Rent(checked((int)rung.PlainBytes));
        try
        {
            BlockChainEncoder.EncodeChain(levels, rung.Width, rung.Height, true, rung.Format, !rung.NormalMap, layout, blocks, serial);
            return GpuRungFile.Write(rung, blocks);
        }
        finally
        {
            PixelBuffers.Return(blocks);
        }
    }

    // every picture the saved tree's providers name, by content hash, with how each one uses it. a provider that won't
    // compress or mip never takes a ready copy, so a picture only such providers name is listed with no uses
    public static Dictionary<string, List<GpuRungAsk>> AsksIn(DataTreeNode tree)
    {
        var asks = new Dictionary<string, List<GpuRungAsk>>(StringComparer.OrdinalIgnoreCase);
        Walk(tree, asks);
        return asks;
    }

    private static void Walk(DataTreeNode node, Dictionary<string, List<GpuRungAsk>> asks)
    {
        switch (node)
        {
            case DataTreeDictionary d:
                if (d.TryGetNode("URL") is DataTreeValue { IsUrl: true } url && d.TryGetNode("TreatAsNormalMap") is DataTreeValue normal
                    && CloudAssetPacker.HashOf(((string)url.Value!).Substring(1)) is { Length: 64 } named)
                {
                    var hash = named.ToLowerInvariant();
                    if (!asks.TryGetValue(hash, out var uses))
                        asks[hash] = uses = new List<GpuRungAsk>(1);
                    var ask = new GpuRungAsk(Flag(normal, false), Number(d.TryGetNode("MaxSizeOverride")));
                    if (Flag(d.TryGetNode("GenerateMipmaps"), true) && Flag(d.TryGetNode("AllowCompression"), true) && !uses.Contains(ask))
                        uses.Add(ask);
                }
                foreach (var child in d.Children.Values)
                    Walk(child, asks);
                break;
            case DataTreeList l:
                foreach (var child in l.Children)
                    Walk(child, asks);
                break;
        }
    }

    private static bool Flag(DataTreeNode? node, bool fallback)
    {
        try
        {
            return node is DataTreeValue { IsUrl: false, Value: not null } value ? value.Extract<bool>() : fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static int Number(DataTreeNode? node)
    {
        try
        {
            return node is DataTreeValue { IsUrl: false, Value: not null } value ? value.Extract<int>() : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
