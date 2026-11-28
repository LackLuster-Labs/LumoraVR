// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public enum PackageAssetKind
{
    Unknown,
    ObjectGraph,
    Mesh,
    Png,
    Jpeg,
    WebP,
    Wav,
    Ogg,
    OpenExr,
}

public sealed class PackageAssetSummary
{
    public string Signature { get; init; } = string.Empty;
    public PackageAssetKind Kind { get; init; }
    public long Bytes { get; init; }
    public int Variants { get; init; }
    public string? MetadataKind { get; init; }
    public int MeshVersion { get; init; }
}

public sealed class PackageTypeSummary
{
    public string EncodedName { get; init; } = string.Empty;
    public string SimpleName { get; init; } = string.Empty;
    public PackageTypeFate Fate { get; init; }
    public int Instances { get; set; }
    public string? MappedTo { get; init; }

    // package visual scripting node gets stripped, the scripts carry it
    public bool IsNode { get; init; }
}

public sealed class PackageInspection
{
    public string SourcePath { get; init; } = string.Empty;
    public string? Name { get; init; }
    public string? RecordType { get; init; }
    public string? EngineVersion { get; init; }
    public bool HasObjectGraph { get; init; }
    public string? FailureReason { get; init; }

    public int SlotCount { get; set; }
    public int ComponentInstances { get; set; }

    // slots left empty once stripped components go, with no surviving descendant either
    // scripted-behaviour scaffolding, pruned because hundreds of empty slots is its own kind of broken
    public int PrunableSlots { get; set; }

    public List<PackageTypeSummary> Types { get; } = new();
    public List<PackageAssetSummary> Assets { get; } = new();

    // never fetched, only listed
    public List<string> ExternalReferences { get; } = new();

    public int VariantCount { get; init; }

    public IEnumerable<PackageTypeSummary> OfFate(PackageTypeFate fate) => Types.Where(t => t.Fate == fate);

    public int InstancesOfFate(PackageTypeFate fate) => Types.Where(t => t.Fate == fate).Sum(t => t.Instances);

    public int AssetsOfKind(PackageAssetKind kind) => Assets.Count(a => a.Kind == kind);

    // stripped entries include script nodes and components handled by avatar setup - xlinka
    public int NodeInstances => Types.Where(t => t.Fate == PackageTypeFate.Stripped && t.IsNode).Sum(t => t.Instances);

    public int HandledInstances => Types.Where(t => t.Fate == PackageTypeFate.Stripped && !t.IsNode).Sum(t => t.Instances);

    public float ConvertibleFraction =>
        ComponentInstances <= 0 ? 0f : (float)InstancesOfFate(PackageTypeFate.Mapped) / ComponentInstances;
}

public static class PackageInspector
{
    public static PackageInspection Inspect(string file)
    {
        using var archive = PackageArchive.Open(file);
        return Inspect(archive);
    }

    public static PackageInspection Inspect(PackageArchive archive)
    {
        var record = archive.MainRecord;
        var assets = SummarizeAssets(archive);

        if (record == null)
        {
            return Fail(archive, assets, "Package has no main record.");
        }
        if (!record.IsObject)
        {
            return Fail(archive, assets, $"Main record is a '{record.RecordType}' package; only object packages convert.");
        }

        string? graphSignature = PackageArchive.SignatureOf(TryUri(record.AssetUri));
        if (graphSignature == null || !archive.HasAsset(graphSignature))
        {
            return Fail(archive, assets, "Main record does not point at an object graph inside this package.");
        }

        DataTreeDictionary root;
        try
        {
            root = PackageGraphReader.Read(archive.ReadAsset(graphSignature));
        }
        catch (Exception ex)
        {
            return Fail(archive, assets, "Could not decode the object graph: " + ex.Message);
        }

        var inspection = new PackageInspection
        {
            SourcePath = archive.SourcePath,
            Name = record.Name,
            RecordType = record.RecordType,
            EngineVersion = (root.TryGetNode("VersionNumber") as DataTreeValue)?.Value?.ToString(),
            HasObjectGraph = true,
            VariantCount = archive.VariantCount,
        };
        inspection.Assets.AddRange(assets);

        var typeTable = ReadTypeTable(root);
        var summaries = new List<PackageTypeSummary>(typeTable.Count);
        foreach (var encoded in typeTable)
        {
            var resolution = PackageTypeMap.Resolve(encoded);
            summaries.Add(new PackageTypeSummary
            {
                EncodedName = encoded,
                SimpleName = resolution.SimpleName,
                Fate = resolution.Fate,
                MappedTo = resolution.Target?.Name,
                IsNode = resolution.Fate == PackageTypeFate.Stripped && PackageTypeMap.IsVisualScripting(encoded),
            });
        }

        CountInstances(root, summaries, inspection);
        CollectExternalReferences(root, inspection);

        // skip types with zero instances, the package's type table often lists types the saved subtree never uses
        inspection.Types.AddRange(summaries.Where(s => s.Instances > 0)
            .OrderByDescending(s => s.Instances));
        return inspection;
    }

    private static PackageInspection Fail(PackageArchive archive, List<PackageAssetSummary> assets, string reason)
    {
        var inspection = new PackageInspection
        {
            SourcePath = archive.SourcePath,
            Name = archive.MainRecord?.Name,
            RecordType = archive.MainRecord?.RecordType,
            HasObjectGraph = false,
            FailureReason = reason,
            VariantCount = archive.VariantCount,
        };
        inspection.Assets.AddRange(assets);
        return inspection;
    }

    private static Uri? TryUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null;

    private static List<string> ReadTypeTable(DataTreeDictionary root)
    {
        var list = new List<string>();
        if (root.TryGetNode("Types") is not DataTreeList types)
            return list;
        foreach (var node in types)
            list.Add((node as DataTreeValue)?.Value?.ToString() ?? string.Empty);
        return list;
    }

    private static void CountInstances(DataTreeDictionary root, List<PackageTypeSummary> types, PackageInspection into)
    {
        // true if this slot or anything under it survives stripping
        bool WalkSlot(DataTreeDictionary slot)
        {
            into.SlotCount++;

            int kept = 0;
            int strippedHere = 0;
            foreach (var pair in slot.Children)
            {
                if (pair.Key == "Children")
                    continue;
                kept += CountComponents(pair.Value, types, ref strippedHere);
            }

            int survivingChildren = 0;
            if (slot.TryGetNode("Children") is DataTreeList children)
            {
                foreach (var child in children.Children)
                {
                    if (child is DataTreeDictionary childSlot && WalkSlot(childSlot))
                        survivingChildren++;
                }
            }

            // same rule as the importer, only slots that stripping emptied are prunable
            // a slot that never held a component is structure, mostly bones; counting it would sell deleting the fucking rig as cleanup - xlinka
            bool survives = kept > 0 || survivingChildren > 0;
            if (!survives && strippedHere > 0)
                into.PrunableSlots++;
            return survives || strippedHere == 0;
        }

        if (root.TryGetNode("Object") is DataTreeDictionary obj)
            WalkSlot(obj);

        // dependency assets sit outside the slot tree, counted, never pruned
        if (root.TryGetNode("Assets") is { } extra)
        {
            int ignored = 0;
            CountComponents(extra, types, ref ignored);
        }

        into.ComponentInstances = types.Sum(t => t.Instances);
    }

    private static int CountComponents(DataTreeNode node, List<PackageTypeSummary> types, ref int stripped)
    {
        int kept = 0;
        switch (node)
        {
            case DataTreeDictionary dict:
                if (dict.TryGetNode("Type") is DataTreeValue typeValue
                    && dict.ContainsKey("Data")
                    && typeValue.Value is not null)
                {
                    int index = SafeInt(typeValue);
                    if (index >= 0 && index < types.Count)
                    {
                        types[index].Instances++;
                        if (types[index].Fate != PackageTypeFate.Stripped)
                            kept++;
                        else
                            stripped++;
                    }
                    return kept;
                }
                foreach (var pair in dict.Children)
                {
                    if (pair.Key == "Children")
                        continue;
                    kept += CountComponents(pair.Value, types, ref stripped);
                }
                break;

            case DataTreeList list:
                foreach (var child in list.Children)
                    kept += CountComponents(child, types, ref stripped);
                break;
        }
        return kept;
    }

    private static int SafeInt(DataTreeValue value)
    {
        try { return Convert.ToInt32(value.Value); }
        catch { return -1; }
    }

    private static void CollectExternalReferences(DataTreeDictionary root, PackageInspection into)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in root.EnumerateTree())
        {
            if (node is not DataTreeValue { IsUrl: true } value)
                continue;
            var uri = value.ExtractUrl();
            if (uri == null)
                continue;
            if (string.Equals(uri.Scheme, PackageArchive.AssetScheme, StringComparison.OrdinalIgnoreCase))
                continue;
            if (seen.Add(uri.OriginalString) && into.ExternalReferences.Count < 64)
                into.ExternalReferences.Add(uri.OriginalString);
        }
    }

    private static List<PackageAssetSummary> SummarizeAssets(PackageArchive archive)
    {
        var list = new List<PackageAssetSummary>(archive.AssetCount);
        foreach (var signature in archive.AssetSignatures)
        {
            var head = archive.PeekAsset(signature, 16);
            var kind = Sniff(head, out int meshVersion);
            list.Add(new PackageAssetSummary
            {
                Signature = signature,
                Kind = kind,
                Bytes = archive.AssetLength(signature),
                Variants = archive.VariantsOf(signature).Count(),
                MetadataKind = archive.MetadataKind(signature),
                MeshVersion = meshVersion,
            });
        }
        return list;
    }

    // sniff the container from the leading bytes. package textures and audio are almost always the original files, so
    // most of it needs no decoder
    private static PackageAssetKind Sniff(ReadOnlySpan<byte> head, out int meshVersion)
    {
        meshVersion = 0;
        if (head.Length >= 4)
        {
            if (head[0] == 'F' && head[1] == 'r' && head[2] == 'D' && head[3] == 'T')
                return PackageAssetKind.ObjectGraph;
            if (head[0] == 0x89 && head[1] == 'P' && head[2] == 'N' && head[3] == 'G')
                return PackageAssetKind.Png;
            if (head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
                return PackageAssetKind.Jpeg;
            // RIFF is shared by audio and WebP, told apart at offset 8
            if (head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F')
            {
                if (head.Length >= 12 && head[8] == 'W' && head[9] == 'E' && head[10] == 'B' && head[11] == 'P')
                    return PackageAssetKind.WebP;
                return PackageAssetKind.Wav;
            }
            if (head[0] == 'O' && head[1] == 'g' && head[2] == 'g' && head[3] == 'S')
                return PackageAssetKind.Ogg;
            if (head[0] == 0x76 && head[1] == 0x2F && head[2] == 0x31 && head[3] == 0x01)
                return PackageAssetKind.OpenExr;
        }

        // mesh payloads start with a length-prefixed "MeshX" tag then int32 version
        if (head.Length >= 10 && head[0] == 5
            && head[1] == 'M' && head[2] == 'e' && head[3] == 's' && head[4] == 'h' && head[5] == 'X')
        {
            meshVersion = head[6] | (head[7] << 8) | (head[8] << 16) | (head[9] << 24);
            return PackageAssetKind.Mesh;
        }

        return PackageAssetKind.Unknown;
    }
}
