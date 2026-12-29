// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

internal sealed class UnityTerrainLayer
{
    public string? Diffuse;
    public string? Normal;
    public float2 TileSize = new float2(15f, 15f);
    public float2 TileOffset;
    public float NormalScale = 1f;
    public float Metallic;
    public float Smoothness;
    public color Tint = new color(1f, 1f, 1f, 1f);
}

internal readonly record struct UnityTreeInstance(float3 Position, float WidthScale, float HeightScale, float Rotation, color Color, int Prototype);

internal readonly record struct UnityTreePrototype(string? PrefabGuid, long PrefabFileId);

// terrain data asset, binary or text, height samples in rows along Z, each row running along X
// paint is one RGBA map per four layers, bottom row first like the samples. plus layers, trees and details
// height 32766 = top of the terrains height box -xlinka
internal sealed class UnityTerrainData
{
    private const int TerrainDataClass = 156;
    private const int TextureClass = 28;
    private const int LayerClass = 1953259897;
    private const int MaxResolution = 8193;

    public string Name = "";
    public int Resolution;
    public float3 SampleScale;
    public short[] Heights = Array.Empty<short>();
    public int PaintWidth, PaintHeight;
    public readonly List<byte[]> Paint = new();
    public readonly List<UnityTerrainLayer> Layers = new();
    public readonly List<UnityTreePrototype> TreePrototypes = new();
    public readonly List<UnityTreeInstance> Trees = new();
    public int DetailPrototypes;
    public bool HasHoles;

    public float3 Size => new float3(SampleScale.x * (Resolution - 1), SampleScale.y, SampleScale.z * (Resolution - 1));

    public float HeightAt(int x, int z) => Heights[z * Resolution + x] / 32766f * SampleScale.y;

    public static UnityTerrainData? Read(UnityPackageArchive archive, string guid, List<string> notes)
    {
        var asset = archive.Find(guid);
        if (asset?.File == null)
        {
            notes.Add($"A terrain's data is not in the package ({guid}).");
            return null;
        }
        try
        {
            return UnitySerializedFile.LooksBinary(asset.File) ? ReadBinary(archive, asset, notes) : ReadText(archive, asset, notes);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityWorld: terrain data '{asset.Path}' could not be read: {ex}");
            notes.Add($"{asset.Path}: the terrain could not be read ({ex.Message}).");
            return null;
        }
    }

    private static UnityTerrainData? ReadBinary(UnityPackageArchive archive, UnityPackageAsset asset, List<string> notes)
    {
        var file = UnitySerializedFile.Read(asset.File!);
        if (file == null)
        {
            notes.Add($"{asset.Path}: this binary layout is not one we can read.");
            return null;
        }
        UnityMap? body = null;
        foreach (var entry in file.OfClass(TerrainDataClass))
        {
            body = file.ReadObject(entry);
            break;
        }
        if (body == null)
            return null;
        var terrain = FromBody(body, archive,
            pointer => pointer["m_FileID"]?.Int() is int index and > 0 ? file.ExternalGuid(index) : null,
            notes);
        if (terrain == null)
            return null;

        if (body["m_SplatDatabase"]?["m_AlphaTextures"] is UnitySeq alphas)
        {
            foreach (var pointer in alphas.Items)
            {
                long pathId = pointer["m_PathID"]?.Long() ?? 0;
                if (pointer["m_FileID"]?.Int() != 0 || file.Find(pathId) is not { } entry || entry.ClassId != TextureClass
                    || file.ReadObject(entry) is not { } texture)
                    continue;
                terrain.AddPaint(texture);
            }
        }
        return terrain;
    }

    private static UnityTerrainData? ReadText(UnityPackageArchive archive, UnityPackageAsset asset, List<string> notes)
    {
        var docs = UnityYaml.Parse(archive.ReadText(asset) ?? "");
        UnityDocument? main = null;
        var textures = new Dictionary<long, UnityDocument>();
        foreach (var doc in docs)
        {
            if (doc.ClassId == TerrainDataClass)
                main = doc;
            else if (doc.ClassId == TextureClass)
                textures[doc.FileId] = doc;
        }
        if (main == null)
            return null;
        var terrain = FromBody(main.Body, archive, pointer => pointer.Ref.Guid, notes);
        if (terrain == null)
            return null;
        if (main.Body["m_SplatDatabase"]?["m_AlphaTextures"] is UnitySeq alphas)
            foreach (var pointer in alphas.Items)
                if (textures.TryGetValue(pointer.Ref.FileId, out var texture))
                    terrain.AddPaint(texture.Body);
        return terrain;
    }

    private static UnityTerrainData? FromBody(UnityMap body, UnityPackageArchive archive, Func<UnityNode, string?> guidOf, List<string> notes)
    {
        var heightmap = body["m_Heightmap"];
        if (heightmap == null)
            return null;
        int resolution = heightmap["m_Resolution"]?.Int() ?? heightmap["m_Width"]?.Int() ?? 0;
        if (resolution < 2 || resolution > MaxResolution)
        {
            notes.Add($"Terrain '{body["m_Name"]?.Text}': a height map of {resolution} samples is not one we can build.");
            return null;
        }
        var scale = heightmap["m_Scale"];
        var terrain = new UnityTerrainData
        {
            Name = body["m_Name"]?.Text ?? "Terrain",
            Resolution = resolution,
            SampleScale = new float3(scale?["x"]?.Float(1f) ?? 1f, scale?["y"]?.Float(1f) ?? 1f, scale?["z"]?.Float(1f) ?? 1f),
        };
        if (!ReadHeights(heightmap["m_Heights"], resolution, out terrain.Heights))
        {
            notes.Add($"Terrain '{terrain.Name}': its height samples could not be read.");
            return null;
        }
        terrain.HasHoles = heightmap["m_Holes"] switch { UnityBlob { Count: > 0 } => true, UnitySeq { Items.Count: > 0 } => true, _ => false };

        var splat = body["m_SplatDatabase"];
        if (splat?["m_TerrainLayers"] is UnitySeq layers)
        {
            foreach (var pointer in layers.Items)
                terrain.Layers.Add(ReadLayer(archive.Find(guidOf(pointer)), archive));
        }
        else if (splat?["m_Splats"] is UnitySeq old)
        {
            foreach (var item in old.Items)
                terrain.Layers.Add(new UnityTerrainLayer
                {
                    Diffuse = TexGuid(item["texture"], guidOf),
                    Normal = TexGuid(item["normalMap"], guidOf),
                    TileSize = Vector2(item["tileSize"], new float2(15f, 15f)),
                    TileOffset = Vector2(item["tileOffset"], float2.Zero),
                    Metallic = item["metallic"]?.Float() ?? 0f,
                    Smoothness = item["smoothness"]?.Float() ?? 0f,
                });
        }

        var details = body["m_DetailDatabase"];
        if (details?["m_DetailPrototypes"] is UnitySeq detailList)
            terrain.DetailPrototypes = detailList.Items.Count;
        if (details?["m_TreePrototypes"] is UnitySeq prototypes)
            foreach (var item in prototypes.Items)
                terrain.TreePrototypes.Add(new UnityTreePrototype(guidOf(item["prefab"] ?? new UnityMap()), item["prefab"]?["m_PathID"]?.Long() ?? item["prefab"]?.Ref.FileId ?? 0));
        if (details?["m_TreeInstances"] is UnitySeq instances)
        {
            foreach (var item in instances.Items)
            {
                var p = item["position"];
                terrain.Trees.Add(new UnityTreeInstance(
                    new float3(p?["x"]?.Float() ?? 0f, p?["y"]?.Float() ?? 0f, p?["z"]?.Float() ?? 0f),
                    item["widthScale"]?.Float(1f) ?? 1f, item["heightScale"]?.Float(1f) ?? 1f, item["rotation"]?.Float() ?? 0f,
                    new color(1f, 1f, 1f, 1f), item["index"]?.Int() ?? 0));
            }
        }
        return terrain;
    }

    private static string? TexGuid(UnityNode? pointer, Func<UnityNode, string?> guidOf) => pointer == null ? null : guidOf(pointer);

    private static float2 Vector2(UnityNode? node, float2 fallback)
        => node == null ? fallback : new float2(node["x"]?.Float(fallback.x) ?? fallback.x, node["y"]?.Float(fallback.y) ?? fallback.y);

    private static UnityTerrainLayer ReadLayer(UnityPackageAsset? asset, UnityPackageArchive archive)
    {
        var layer = new UnityTerrainLayer();
        if (asset?.File == null)
            return layer;
        var docs = UnityYaml.Parse(archive.ObjectText(asset, 0) ?? "");
        foreach (var doc in docs)
        {
            if (doc.ClassId != LayerClass)
                continue;
            layer.Diffuse = doc["m_DiffuseTexture"]?.Ref.Guid;
            layer.Normal = doc["m_NormalMapTexture"]?.Ref.Guid;
            layer.TileSize = Vector2(doc["m_TileSize"], layer.TileSize);
            layer.TileOffset = Vector2(doc["m_TileOffset"], layer.TileOffset);
            layer.NormalScale = doc["m_NormalScale"]?.Float(1f) ?? 1f;
            layer.Metallic = doc["m_Metallic"]?.Float() ?? 0f;
            layer.Smoothness = doc["m_Smoothness"]?.Float() ?? 0f;
            var max = doc["m_DiffuseRemapMax"];
            if (max != null)
                layer.Tint = new color(max["x"]?.Float(1f) ?? 1f, max["y"]?.Float(1f) ?? 1f, max["z"]?.Float(1f) ?? 1f, 1f);
            break;
        }
        return layer;
    }

    private static bool ReadHeights(UnityNode? node, int resolution, out short[] heights)
    {
        int count = resolution * resolution;
        heights = Array.Empty<short>();
        switch (node)
        {
            case UnityBlob { ElementSize: 2 } blob when blob.Count >= count:
                {
                    heights = new short[count];
                    var bytes = blob.Bytes;
                    for (int i = 0; i < count; i++)
                        heights[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(i * 2)..]);
                    return true;
                }
            case UnitySeq seq when seq.Items.Count >= count:
                {
                    heights = new short[count];
                    for (int i = 0; i < count; i++)
                        heights[i] = short.TryParse(seq.Items[i].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : (short)0;
                    return true;
                }
            case UnityScalar text when text.Value.Length >= count * 4:
                {
                    var bytes = Convert.FromHexString(text.Value);
                    heights = new short[count];
                    for (int i = 0; i < count; i++)
                        heights[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2));
                    return true;
                }
            default:
                return false;
        }
    }

    // one paint map, top level only, as RGBA rows
    private void AddPaint(UnityMap texture)
    {
        int width = texture["m_Width"]?.Int() ?? 0;
        int height = texture["m_Height"]?.Int() ?? 0;
        int format = texture["m_TextureFormat"]?.Int() ?? 0;
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || (format != 4 && format != 5))
            return;
        ReadOnlySpan<byte> data = texture["image data"] switch
        {
            UnityBlob blob => blob.Bytes,
            _ => texture["_typelessdata"]?.Text is { Length: > 0 } hex ? Convert.FromHexString(hex) : ReadOnlySpan<byte>.Empty,
        };
        int size = width * height * 4;
        if (data.Length < size)
            return;
        var rgba = new byte[size];
        if (format == 5)
        {
            for (int i = 0; i < size; i += 4)
            {
                rgba[i] = data[i + 1];
                rgba[i + 1] = data[i + 2];
                rgba[i + 2] = data[i + 3];
                rgba[i + 3] = data[i];
            }
        }
        else
        {
            data[..size].CopyTo(rgba);
        }
        if (Paint.Count > 0 && (width != PaintWidth || height != PaintHeight))
            return;
        PaintWidth = width;
        PaintHeight = height;
        Paint.Add(rgba);
    }
}
