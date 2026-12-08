// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// read and store terrain data off-thread and create chunk objects on the world thread - xlinka
internal sealed class UnityWorldTerrain
{
    private const int MaxLayers = 8;

    public UnityTerrainData Data = null!;
    public UnityWorldNode Node = null!;
    public UnityDocument Doc = null!;
    public readonly List<UnityTerrainChunk> Chunks = new();
    public readonly List<Uri> PaintMaps = new();
    public bool Solid;
    // the middle of its height box in holder space, kept for the probe point since the heights get let go - xlinka
    public float3 Middle;
    public bool CastsShadows => (Doc["m_ShadowCastingMode"]?.Int() ?? Doc["m_CastShadows"]?.Int() ?? 1) != 0;

    public static UnityWorldTerrain? Read(UnityPackageArchive archive, string guid, UnityWorldNode node, UnityDocument doc, List<string> notes)
    {
        var data = UnityTerrainData.Read(archive, guid, notes);
        if (data == null)
            return null;
        bool solid = false;
        if (node.Components != null)
            foreach (var d in node.Components)
                if (d.ClassId == UnityWorldObjects.TerrainColliderClass && (d["m_Enabled"]?.Int(1) ?? 1) != 0)
                    solid = true;
        return new UnityWorldTerrain { Data = data, Node = node, Doc = doc, Solid = solid };
    }

    public IEnumerable<string> Warnings()
    {
        if (Data.Layers.Count > MaxLayers)
            yield return $"Terrain '{Data.Name}': only the first {MaxLayers} of its {Data.Layers.Count} layers are painted.";
        if (Data.DetailPrototypes > 0)
            yield return $"Terrain '{Data.Name}': its {Data.DetailPrototypes} painted grass and detail kinds are left out.";
        if (Data.HasHoles)
            yield return $"Terrain '{Data.Name}': its holes are filled in.";
    }

    public IEnumerable<(string Guid, bool Normal)> TexturesWanted()
    {
        for (int i = 0; i < Data.Layers.Count && i < MaxLayers; i++)
        {
            if (Data.Layers[i].Diffuse is { } diffuse)
                yield return (diffuse, false);
            if (Data.Layers[i].Normal is { } normal)
                yield return (normal, true);
        }
    }

    public async Task BakeAsync(LocalDB localDB, UnityWorldStats stats, CancellationToken cancel)
    {
        Middle = MiddleOf(Data);
        var chunks = await Task.Run(() => UnityTerrainBuilder.Build(Data), cancel).ConfigureAwait(false);
        foreach (var chunk in chunks)
        {
            cancel.ThrowIfCancellationRequested();
            var local = await localDB.SaveMeshAsync(chunk.Mesh).ConfigureAwait(false);
            if (string.IsNullOrEmpty(local))
                continue;
            chunk.Uri = new Uri(local);
            stats.TerrainChunks++;
            stats.TerrainVertices += chunk.Mesh.VertexCount;
            chunk.Mesh = null!;
            Chunks.Add(chunk);
        }
        foreach (var map in Data.Paint)
        {
            cancel.ThrowIfCancellationRequested();
            var bytes = await Task.Run(() => Lumora.Core.Photos.PhotoEncoder.Png(map, Data.PaintWidth, Data.PaintHeight), cancel).ConfigureAwait(false);
            var local = await localDB.SaveAssetAsync(bytes, ".png").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(local))
                PaintMaps.Add(new Uri(local));
        }
        Data.Paint.Clear();
        Data.Heights = Array.Empty<short>();
    }

    private static float3 MiddleOf(UnityTerrainData data)
    {
        int low = 0, high = 0;
        if (data.Heights.Length > 0)
        {
            low = high = data.Heights[0];
            foreach (short h in data.Heights)
            {
                if (h < low) low = h;
                if (h > high) high = h;
            }
        }
        var size = data.Size;
        return new float3(-size.x * 0.5f, (low + high) * 0.5f / 32766f * size.y, size.z * 0.5f);
    }

    // world thread, material then one chunk at a time on build request
    public LitTerrainMaterial BuildMaterial(Slot holder, IReadOnlyDictionary<string, UnityTextureRef> textures)
    {
        var slot = holder.AddSlot(string.IsNullOrEmpty(Data.Name) ? "Terrain" : Data.Name);
        var material = slot.AttachComponent<LitTerrainMaterial>();
        var layers = Data.Layers;
        ImageProvider? Image(string? guid)
        {
            if (guid == null || !textures.TryGetValue(guid, out var texture))
                return null;
            var provider = slot.AttachComponent<ImageProvider>();
            provider.URL.Value = texture.Uri;
            provider.WrapModeU.Value = TextureWrapMode.Repeat;
            provider.WrapModeV.Value = TextureWrapMode.Repeat;
            if (texture.NormalMap)
                provider.TreatAsNormalMap.Value = true;
            UnityMaterialBuilder.Label(provider, texture);
            return provider;
        }
        ImageProvider Paint(Uri uri)
        {
            var provider = slot.AttachComponent<ImageProvider>();
            provider.URL.Value = uri;
            provider.WrapModeU.Value = TextureWrapMode.Clamp;
            provider.WrapModeV.Value = TextureWrapMode.Clamp;
            return provider;
        }
        if (PaintMaps.Count > 0)
            material.ControlMap0.Target = Paint(PaintMaps[0]);
        if (PaintMaps.Count > 1)
            material.ControlMap1.Target = Paint(PaintMaps[1]);
        if (Data.PaintWidth > 1 && Data.PaintHeight > 1)
            material.ControlTiling.Value = new float4((Data.PaintWidth - 1f) / Data.PaintWidth, (Data.PaintHeight - 1f) / Data.PaintHeight, 0.5f / Data.PaintWidth, 0.5f / Data.PaintHeight);

        var size = Data.Size;
        var cache = new Dictionary<string, ImageProvider?>(StringComparer.OrdinalIgnoreCase);
        ImageProvider? Shared(string? guid)
        {
            if (guid == null)
                return null;
            if (!cache.TryGetValue(guid, out var image))
                cache[guid] = image = Image(guid);
            return image;
        }
        void Layer(int i, AssetRef<TextureAsset> texture, AssetRef<TextureAsset> normal, Sync<colorHDR> tint, Sync<float4> tiling, Sync<float> normalScale, Sync<float> metallic, Sync<float> smoothness)
        {
            if (i >= layers.Count)
                return;
            var layer = layers[i];
            texture.Target = Shared(layer.Diffuse)!;
            normal.Target = Shared(layer.Normal)!;
            tint.Value = new colorHDR(layer.Tint.r, layer.Tint.g, layer.Tint.b, 1f);
            // the project's V counts up from the bottom row, ours down from the top
            float2 tile = new float2(MathF.Max(layer.TileSize.x, 1e-3f), MathF.Max(layer.TileSize.y, 1e-3f));
            tiling.Value = new float4(size.x / tile.x, -size.z / tile.y, layer.TileOffset.x / tile.x, 1f - layer.TileOffset.y / tile.y);
            normalScale.Value = layer.NormalScale;
            metallic.Value = layer.Metallic;
            smoothness.Value = layer.Smoothness;
        }
        Layer(0, material.LayerTexture0, material.LayerNormal0, material.LayerTint0, material.LayerTiling0, material.LayerNormalScale0, material.LayerMetallic0, material.LayerSmoothness0);
        Layer(1, material.LayerTexture1, material.LayerNormal1, material.LayerTint1, material.LayerTiling1, material.LayerNormalScale1, material.LayerMetallic1, material.LayerSmoothness1);
        Layer(2, material.LayerTexture2, material.LayerNormal2, material.LayerTint2, material.LayerTiling2, material.LayerNormalScale2, material.LayerMetallic2, material.LayerSmoothness2);
        Layer(3, material.LayerTexture3, material.LayerNormal3, material.LayerTint3, material.LayerTiling3, material.LayerNormalScale3, material.LayerMetallic3, material.LayerSmoothness3);
        Layer(4, material.LayerTexture4, material.LayerNormal4, material.LayerTint4, material.LayerTiling4, material.LayerNormalScale4, material.LayerMetallic4, material.LayerSmoothness4);
        Layer(5, material.LayerTexture5, material.LayerNormal5, material.LayerTint5, material.LayerTiling5, material.LayerNormalScale5, material.LayerMetallic5, material.LayerSmoothness5);
        Layer(6, material.LayerTexture6, material.LayerNormal6, material.LayerTint6, material.LayerTiling6, material.LayerNormalScale6, material.LayerMetallic6, material.LayerSmoothness6);
        Layer(7, material.LayerTexture7, material.LayerNormal7, material.LayerTint7, material.LayerTiling7, material.LayerNormalScale7, material.LayerMetallic7, material.LayerSmoothness7);
        return material;
    }
}
