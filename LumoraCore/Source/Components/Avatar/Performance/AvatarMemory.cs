// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Avatar;

// count by in-memory resource identity so shared resources count once across avatars not once per bloody wearer
// Total counts the avatar alone while freed memory counts only resources losing their last holder - xlinka
public static class AvatarMemory
{
    private const long GpuVertexBytes = 48;
    private const long ShapeVertexBytes = 20;
    private const long CpuVertexBytes = 64;
    private const long OwnVertexBytes = 20;
    public const long ToonSourceBytes = 180L << 20;
    public const long ToonOutlineBytes = 60L << 20;
    private const long ToonMaterialBytes = 3584L << 10;
    // what an avatar still loading counts on top of what it has loaded
    public const long MissingAllowance = 64L << 20;

    public static long GpuMeshBytesOf(long vertices, int shapes) => vertices * GpuVertexBytes + vertices * shapes * ShapeVertexBytes;
    public static long OwnBytesOf(long vertices) => vertices * OwnVertexBytes;

    public sealed class Figure
    {
        public long TextureBytes;
        public long MeshBytes;
        public long ToonBytes;
        // its own toon materials, one per material it draws with, freed when it goes simplified or parked
        public long MaterialBytes;
        // same avatar simplified, meshes as they are, pictures at the light size, no toon shader
        public long LightBytes;
        public int Pictures;
        public int Meshes;
        public int ToonSources;
        // every picture, mesh and toon material on the avatar had loaded when it was counted
        public bool Complete = true;
        // held while full = pictures at their own size, toon sources, its own toon materials
        public readonly List<(object Key, long Bytes)> Parts = new();
        // held while simplified = pictures at the light size
        public readonly List<(object Key, long Bytes)> LightParts = new();
        // held either way = gpu meshes, each renderers own skinned output, decoded copies
        public readonly List<(object Key, long Bytes)> DrawnParts = new();

        public long Total => TextureBytes + MeshBytes + ToonBytes + MaterialBytes;
        public int Megabytes => (int)(Total >> 20);
    }

    public static readonly Figure Empty = new() { Complete = false };

    private static readonly List<ImageProvider> Images = new();
    private static readonly List<MeshProvider> MeshList = new();
    private static readonly List<SkinnedMeshRenderer> Skinned = new();
    private static readonly List<PoiyomiMaterial> Toons = new();
    private static readonly HashSet<MeshProvider> Drawn = new();

    private static object KeyOf(System.Uri url) => AssetID.ContentOf(url) ?? url.OriginalString;

    // world thread
    public static Figure Of(Slot avatar)
    {
        var figure = new Figure();
        var seen = new HashSet<object>();
        Images.Clear();
        MeshList.Clear();
        Skinned.Clear();
        Toons.Clear();
        Drawn.Clear();
        OwnParts.Components(avatar, Images);
        OwnParts.Components(avatar, MeshList);
        OwnParts.Components(avatar, Skinned);
        OwnParts.Components(avatar, Toons);
        foreach (var image in Images)
        {
            var url = image.URL.Value;
            if (url == null)
                continue;
            var asset = image.Asset;
            if (asset == null)
            {
                if (Coming(image))
                    figure.Complete = false;
                continue;
            }
            var key = KeyOf(url);
            if (!seen.Add(("picture", key)))
                continue;
            var meta = asset.Metadata;
            int width = asset.SourceWidth > 0 ? asset.SourceWidth : meta?.Width > 0 ? meta.Width : asset.Width;
            int height = asset.SourceHeight > 0 ? asset.SourceHeight : meta?.Height > 0 ? meta.Height : asset.Height;
            var format = meta?.IsHdr == true ? TextureFormatKind.RGBA16F : TextureFormatKind.BC7_RGBA;
            long bytes = TextureMetadata.ComputeGpuBytes(format, width, height, TextureMetadata.FullMipCount(width, height));
            figure.Pictures++;
            figure.TextureBytes += bytes;
            figure.Parts.Add((("picture", key), bytes));
            // light rung, longest side at most LightTextureSize, the other in proportion
            double scale = System.Math.Min(1.0, AvatarBudget.LightTextureSize / (double)System.Math.Max(1, System.Math.Max(width, height)));
            int lw = System.Math.Max(1, (int)(width * scale));
            int lh = System.Math.Max(1, (int)(height * scale));
            long lightBytes = TextureMetadata.ComputeGpuBytes(format, lw, lh, TextureMetadata.FullMipCount(lw, lh));
            figure.LightBytes += lightBytes;
            figure.LightParts.Add((("light picture", key), lightBytes));
        }
        // skinned parts, the build each one draws as its hook reported it, the bakes shapes and the triangles left out
        foreach (var renderer in Skinned)
        {
            if (renderer.MeshAsset.Target is MeshProvider provider)
                Drawn.Add(provider);
            if (renderer.LocalParked)
                continue;
            var build = renderer.GpuMesh;
            if (build == null)
            {
                // a build on its way, file still loading or loaded and not built yet
                if (renderer.Slot.IsActive && renderer.MeshAsset.Target is MeshProvider from
                    && (Coming(from) || (from.AssetReferenceCount > 0 && from.Asset != null)))
                    figure.Complete = false;
                continue;
            }
            if (seen.Add(build))
                Mesh(figure, build, renderer.GpuMeshBytes);
            if (renderer.GpuOwnBytes > 0 && seen.Add(renderer))
                Mesh(figure, renderer, renderer.GpuOwnBytes);
        }
        foreach (var provider in MeshList)
        {
            var url = provider.URL.Value;
            if (url == null)
                continue;
            var data = provider.Asset?.MeshData;
            if (data == null)
            {
                if (Coming(provider))
                    figure.Complete = false;
                continue;
            }
            var key = KeyOf(url);
            if (!seen.Add(("mesh", key)))
                continue;
            long vertices = data.VertexCount;
            figure.Meshes++;
            Mesh(figure, ("decoded mesh", key), vertices * CpuVertexBytes);
            // drawn by a plain renderer, the assets own gpu mesh, no shapes moving on it
            if (!Drawn.Contains(provider))
                Mesh(figure, ("gpu mesh", key), GpuMeshBytesOf(vertices, 0));
        }
        foreach (var toon in Toons)
        {
            if (toon.ToonPasses == 0)
            {
                if (toon.AssetReferenceCount > 0)
                    figure.Complete = false;
                continue;
            }
            if (toon.AssetReferenceCount > 0 && seen.Add(toon))
            {
                // every fur shell is a material of its own holding all the values
                long materialBytes = ToonMaterialBytes * (1 + toon.ToonShells);
                figure.MaterialBytes += materialBytes;
                figure.Parts.Add((toon, materialBytes));
            }
            if (!seen.Add(("toon", toon.ToonSourceKey)))
                continue;
            // a 2nd pass and each fur coat compile the whole surface again, a coats shells all share its one compile
            long bytes = ToonSourceBytes * toon.ToonSurfaceCompiles + (toon.ToonOutline ? ToonOutlineBytes : 0);
            figure.ToonSources++;
            figure.ToonBytes += bytes;
            figure.Parts.Add((("toon", toon.ToonSourceKey), bytes));
        }
        Images.Clear();
        MeshList.Clear();
        Skinned.Clear();
        Toons.Clear();
        Drawn.Clear();
        return figure;
    }

    // still to load = something uses it and its load can still land. a file nobody uses, a failed one and a parked
    // one hold nothing and never will, and avatars do ship pictures nothing uses ffs, counting those reads incomplete forever
    private static bool Coming<A>(StaticAssetProvider<A> provider) where A : LoadableAsset, new()
        => provider.AssetReferenceCount > 0 && provider.IsLoadPending;

    private static void Mesh(Figure figure, object key, long bytes)
    {
        figure.MeshBytes += bytes;
        figure.LightBytes += bytes;
        figure.DrawnParts.Add((key, bytes));
    }
}
