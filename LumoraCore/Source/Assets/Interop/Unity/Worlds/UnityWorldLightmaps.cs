// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

internal sealed class UnityWorldLightmaps
{
    internal sealed record Atlas(Uri Color, Uri? Direction, Uri? Mask, bool Srgb);
    public readonly List<Atlas?> Atlases = new();
    public int SunMaskChannel = -1;
    public bool Subtractive;
    public Uri? Probes;
    // reflection probe component file id to the cubemap it shows, baked ones from the lighting data, custom ones their own
    public readonly Dictionary<long, Uri> ProbeCubemaps = new();
    public readonly Dictionary<long, (int Index, float4 Uv)> Assignments = new();
    public bool HasMaps => Atlases.Any(a => a != null);

    public static float4 ScaleOffset(UnityNode? node)
    {
        float x = node?["x"]?.Float(1f) ?? 1f, y = node?["y"]?.Float(1f) ?? 1f;
        float z = node?["z"]?.Float() ?? 0f, w = node?["w"]?.Float() ?? 0f;
        // mesh import already flipped UV2.y and the image rows are top down - xlinka
        return new float4(x, y, z, 1f - y - w);
    }

    public static async Task<UnityWorldLightmaps> ReadAsync(UnityWorldScene scene, LocalDB db, CancellationToken cancel)
    {
        var plan = new UnityWorldLightmaps();
        var docs = UnityYaml.Parse(scene.Archive.ReadText(scene.File) ?? "");
        var settings = docs.FirstOrDefault(d => d.ClassId == 157);
        plan.Subtractive = settings?["m_LightmapEditorSettings"]?["m_MixedBakeMode"]?.Int() == 1;
        var objects = new UnityLightingObjects(scene.Archive);
        var sceneObject = objects.Read(scene.File, settings?.FileId ?? 0, 157);
        var sourceObject = sceneObject;
        var lightingGuid = settings?["m_LightingDataAsset"]?.Ref.Guid;
        if (!string.IsNullOrEmpty(lightingGuid))
        {
            var asset = scene.Archive.Find(lightingGuid);
            if (asset?.File == null) scene.Notes.Add("The scene's LightingData asset is missing; available lights will remain real-time.");
            else
            {
                try
                {
                    sourceObject = objects.Read(asset, settings?["m_LightingDataAsset"]?.Ref.FileId ?? 0, 1120) ?? sourceObject;
                }
                catch (Exception e) { scene.Notes.Add($"LightingData could not be read: {e.Message}"); }
            }
        }
        var source = sourceObject?.Body;
        if (sourceObject != null && source?["m_LightProbes"] is { } probePointer)
        {
            try
            {
                cancel.ThrowIfCancellationRequested();
                var probes = objects.Resolve(probePointer, sourceObject, 258);
                if (probes != null)
                {
                    var bytes = UnityLightProbes.Read(probes.Body);
                    if (bytes != null)
                    {
                        plan.Probes = new Uri(await db.SaveAssetAsync(bytes, ".lmprobes").ConfigureAwait(false));
                        scene.Notes.Add($"Imported {(bytes.Length - 8) / 120} baked light probes without rebaking.");
                    }
                }
                else if ((probePointer["m_PathID"]?.Long() ?? probePointer.Ref.FileId) != 0)
                    scene.Notes.Add("The referenced baked light probes are missing from the package or could not be read.");
            }
            catch (Exception e) when (e is not OperationCanceledException) { scene.Notes.Add($"Baked light probes could not be imported: {e.Message}"); }
        }
        var lightmaps = source?["m_Lightmaps"] as UnitySeq ?? settings?["m_Lightmaps"] as UnitySeq ?? new UnitySeq();
        if (lightmaps.Items.Count > 256) throw new InvalidDataException("Too many Unity lightmap atlases");
        string? GuidOf(UnityNode? pointer) => sourceObject == null ? pointer?.Ref.Guid : objects.GuidOf(pointer, sourceObject);
        async Task<(Uri? Uri, bool Hdr)> Store(UnityNode? pointer)
        {
            cancel.ThrowIfCancellationRequested();
            string? guid = GuidOf(pointer);
            if (string.IsNullOrEmpty(guid)) return (null, false);
            var asset = scene.Archive.Find(guid);
            if (asset?.File == null) { scene.Notes.Add($"Missing lightmap texture {guid}"); return (null, false); }
            if (UnityPackageArchive.IsSavedAsset(asset))
                return await StoreSaved(guid, asset).ConfigureAwait(false);
            try
            {
                string uri = await db.ImportLocalAssetAsync(asset.File, LocalDB.ImportLocation.Copy).ConfigureAwait(false);
                return (new Uri(uri), asset.Extension is ".exr" or ".hdr");
            }
            catch (Exception e) { scene.Notes.Add($"{asset.Path}: lightmap import failed ({e.Message})"); return (null, false); }
        }
        // a lightmap a tool saved as a texture inside an asset file, decoded and filed as a picture of its own - xlinka
        async Task<(Uri? Uri, bool Hdr)> StoreSaved(string guid, UnityPackageAsset asset)
        {
            string file = Path.GetFileName(asset.Path);
            var (saved, unsupported) = await Task.Run(() =>
            {
                string? format = null;
                var pixels = scene.Archive.ObjectDocument(guid, UnityTexturePixels.TextureClass) is { ClassId: UnityTexturePixels.TextureClass } doc
                    ? UnityTexturePixels.Decode(doc.Body, out format)
                    : null;
                return (pixels, format);
            }, cancel).ConfigureAwait(false);
            if (saved == null)
            {
                scene.Notes.Add((unsupported != null
                    ? Lumora.Core.Components.Import.UnityImportLocale.TextureFormat(file, unsupported)
                    : Lumora.Core.Components.Import.UnityImportLocale.TextureUnreadable(file)).Resolve());
                return (null, false);
            }
            var (bytes, extension) = await Task.Run(saved.Encode, cancel).ConfigureAwait(false);
            var local = await db.SaveAssetAsync(bytes, extension).ConfigureAwait(false);
            return string.IsNullOrEmpty(local) ? (null, false) : (new Uri(local), saved.Hdr);
        }
        foreach (var map in lightmaps.Items)
        {
            var color = await Store(map["m_LightmapColor"] ?? map["lightmapColor"] ?? map["m_Lightmap"]).ConfigureAwait(false);
            var direction = await Store(map["m_LightmapDir"] ?? map["lightmapDir"] ?? map["m_DirLightmap"]).ConfigureAwait(false);
            var mask = await Store(map["m_ShadowMask"] ?? map["shadowMask"]).ConfigureAwait(false);
            plan.Atlases.Add(color.Uri == null ? null : new(color.Uri, direction.Uri, mask.Uri, !color.Hdr));
        }
        if (source?["m_LightmappedRendererDataIDs"] is UnitySeq ids && source["m_LightmappedRendererData"] is UnitySeq data)
        {
            var renderers = UnityWorldScene.All(scene.Roots).Select(n => n.Renderer).OfType<UnityWorldRenderer>()
                .GroupBy(r => r.FileId).ToDictionary(g => g.Key, g => g.ToArray());
            for (int i = 0; i < System.Math.Min(ids.Items.Count, data.Items.Count); i++)
            {
                var id = ids.Items[i];
                long fileId = id["targetObject"]?.Long() ?? id["m_TargetObject"]?.Long() ?? id.Ref.FileId;
                var d = data.Items[i];
                int mapIndex = d["lightmapIndex"]?.Int(-1) ?? d["m_LightmapIndex"]?.Int(-1) ?? -1;
                var uv = ScaleOffset(d["lightmapST"] ?? d["m_LightmapST"] ?? d["m_LightmapTilingOffset"]);
                plan.Assignments[fileId] = (mapIndex, uv);
                if (!renderers.TryGetValue(fileId, out var found)) continue;
                foreach (var renderer in found)
                {
                    renderer.LightmapIndex = mapIndex;
                    renderer.LightmapScaleOffset = uv;
                    if (sourceObject != null && d["uvMesh"] is { } uvMesh)
                        UnityBakedUv.TryApply(renderer, objects.Resolve(uvMesh, sourceObject, 43)?.Body, scene.Notes);
                }
            }
        }
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Renderer is { } draw && node.Components?.FirstOrDefault(c => c.ClassId == 23)?["m_AdditionalVertexStreams"] is { } streams
                && sceneObject != null)
                UnityBakedUv.TryApply(draw, objects.Resolve(streams, sceneObject, 43)?.Body, scene.Notes);
            if (node.Renderer is { LightmapIndex: >= 0 and < 65534 } renderer && renderer.Mesh?.HasUV1s != true)
            {
                scene.Notes.Add($"{node.Name}: baked UV2 is missing from the source mesh; keeping real-time lighting. Rebake this geometry in Lumora.");
                renderer.LightmapIndex = -1;
            }
            if (node.Components == null) continue;
            foreach (var terrain in node.Components.Where(d => d.ClassId == 218))
                plan.Assignments.TryAdd(terrain.FileId, (terrain["m_LightmapIndex"]?.Int(-1) ?? -1,
                    ScaleOffset(terrain["m_LightmapTilingOffset"] ?? terrain["m_LightmapScaleOffset"])));
            foreach (var light in node.Components.Where(d => d.ClassId == 108 && UnityWorldObjects.IsDirectional(d)))
            {
                int channel = light["m_BakingOutput"]?["occlusionMaskChannel"]?.Int(-1) ?? -1;
                if (channel is >= 0 and < 4) plan.SunMaskChannel = channel;
            }
        }
        if (plan.HasMaps) scene.Notes.Add($"Imported {plan.Atlases.Count(a => a != null)} baked lightmap atlas(es), including their available direction and shadowmask textures.");

        async Task Reflection(long probe, string? guid)
        {
            if (probe == 0 || string.IsNullOrEmpty(guid) || plan.ProbeCubemaps.ContainsKey(probe) || scene.Archive.Find(guid) is not { File: not null } picture)
                return;
            cancel.ThrowIfCancellationRequested();
            if (await UnityCubemapSource.ImportAsync(scene.Archive, picture, db, scene.Notes).ConfigureAwait(false) is { } uri)
                plan.ProbeCubemaps[probe] = uri;
        }
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Components == null) continue;
            foreach (var probe in node.Components.Where(d => d.ClassId == UnityWorldObjects.ReflectionProbeClass))
            {
                int mode = probe["m_Mode"]?.Int() ?? 0;
                await Reflection(probe.FileId, (mode == 2 ? probe["m_CustomBakedTexture"] : probe["m_BakedTexture"])?.Ref.Guid).ConfigureAwait(false);
            }
        }
        if (source?["m_BakedReflectionProbeCubemaps"] is UnitySeq cubes && source["m_BakedReflectionProbes"] is UnitySeq owners)
        {
            for (int i = 0; i < System.Math.Min(cubes.Items.Count, owners.Items.Count); i++)
            {
                var owner = owners.Items[i];
                long fileId = owner["targetObject"]?.Long() ?? owner["m_TargetObject"]?.Long() ?? owner.Ref.FileId;
                await Reflection(fileId, GuidOf(cubes.Items[i])).ConfigureAwait(false);
            }
        }
        if (plan.ProbeCubemaps.Count > 0) scene.Notes.Add($"Imported {plan.ProbeCubemaps.Count} reflection probe cubemap(s) as they were baked.");
        return plan;
    }

    public Dictionary<int, BakedLighting> Build(Slot root)
    {
        var volumes = new Dictionary<int, BakedLighting>();
        for (int i = 0; i < Atlases.Count; i++)
        {
            if (Atlases[i] is not { } atlas) continue;
            var slot = root.AddSlot($"Lightmap {i}");
            var lighting = slot.AttachComponent<BakedLighting>();
            lighting.Scope.Target = root;
            lighting.ImportedColor.Target = Texture(slot, atlas.Color);
            if (atlas.Direction != null) lighting.ImportedDirection.Target = Texture(slot, atlas.Direction);
            if (atlas.Mask != null) lighting.ImportedShadowMask.Target = Texture(slot, atlas.Mask);
            lighting.ImportedSrgb.Value = atlas.Srgb;
            lighting.ShadowMaskChannel.Value = SunMaskChannel;
            volumes[i] = lighting;
        }
        if (Probes != null)
        {
            var lighting = volumes.Values.FirstOrDefault();
            if (lighting == null)
            {
                lighting = root.AddSlot("Baked light probes").AttachComponent<BakedLighting>();
                lighting.Scope.Target = root;
                volumes[-2] = lighting;
            }
            var provider = lighting.Slot.AttachComponent<StaticLightProbes>();
            provider.URL.Value = Probes;
            lighting.ImportedProbes.Target = provider;
        }
        return volumes;
    }

    private static ImageProvider Texture(Slot slot, Uri uri)
    {
        var image = slot.AttachComponent<ImageProvider>();
        image.URL.Value = uri;
        image.AllowCompression.Value = false;
        image.GenerateMipmaps.Value = false;
        image.MaxSizeOverride.Value = -1;
        image.WrapModeU.Value = TextureWrapMode.Clamp;
        image.WrapModeV.Value = TextureWrapMode.Clamp;
        return image;
    }
}
