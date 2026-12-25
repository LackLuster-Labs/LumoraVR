// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Core.Scripting;

namespace Lumora.Core.Assets.Interop.Unity;

public sealed class UnityWorldStats
{
    public int Objects, Slots, Renderers, Terrains, TerrainChunks, TerrainVertices, Lights, Colliders, Probes, Pickups, Sounds, Animators, Mirrors;
    public int ModelsParsed, Materials, SharedMaterials, Textures;
    public int ProbeLit;
    // material slots past a renderer's last surface, each drawn as another pass over it
    public int ExtraPasses;
    public double ReadSeconds, ModelSeconds, MaterialSeconds, MeshSeconds, TerrainSeconds, BuildSeconds, TotalSeconds;
    public double WorstBuildSliceMs;
    public int BuildSlices;
    public readonly SortedDictionary<string, int> Inert = new(StringComparer.Ordinal);

    // the scripts carried over as node graphs, null when the import stopped before them
    internal UnityWorldScripts? Scripts;
}

public static class UnityWorldImporter
{
    private const double SliceSeconds = 0.004;
    // a world in the background gets 10 of these a second, not one a frame
    private const double BackgroundSliceSeconds = 0.008;

    public static async Task<UnityImportResult> ImportAsync(UnityPackageReport report, UnityPackageAsset file, Slot target, UnityWorldStats? stats = null, CancellationToken cancel = default, bool ownWorld = false, int maxTextureSize = -1)
    {
        bool createCloudVariables = EngineSettings.CreateCloudVariablesOnImport;
        stats ??= new UnityWorldStats();
        var result = new UnityImportResult();
        var archive = report.Archive;
        var localDB = Engine.Current?.LocalDB;
        var total = Stopwatch.StartNew();
        try
        {
            if (localDB == null)
                throw new InvalidOperationException("There is no local store to bake a world into.");
            var scene = new UnityWorldScene(archive, file, result.Notes);
            var watch = Stopwatch.StartNew();
            await scene.ReadAsync(cancel).ConfigureAwait(false);
            stats.ReadSeconds = watch.Elapsed.TotalSeconds;
            stats.Objects = scene.Objects;
            stats.ModelsParsed = scene.Models.Count;
            var lightmaps = await UnityWorldLightmaps.ReadAsync(scene, localDB, cancel).ConfigureAwait(false);

            // terrain data first, its layer textures go in with the other materials and its trees join the scene
            watch.Restart();
            var terrains = new List<UnityWorldTerrain>();
            foreach (var node in UnityWorldScene.All(scene.Roots).ToList())
                if (node.Components != null)
                    foreach (var doc in node.Components)
                        if (doc.ClassId == UnityWorldObjects.TerrainClass && doc["m_TerrainData"]?.Ref.Guid is { } guid)
                        {
                            var terrain = await Task.Run(() => UnityWorldTerrain.Read(archive, guid, node, doc, result.Notes), cancel).ConfigureAwait(false);
                            if (terrain != null)
                            {
                                terrains.Add(terrain);
                                await scene.PlaceTreesAsync(node, terrain.Data, cancel).ConfigureAwait(false);
                            }
                        }
            foreach (var terrain in terrains)
                foreach (var note in terrain.Warnings())
                    result.Notes.Add(note);
            stats.Terrains = terrains.Count;
            stats.TerrainSeconds = watch.Elapsed.TotalSeconds;

            // the behaviours that came with their script files, read while the scene's files are still open
            var scripts = await Task.Run(() => UnityWorldScripts.Harvest(archive, scene, ScriptEnvironment.Registry, createCloudVariables), cancel).ConfigureAwait(false);
            var post = await Task.Run(() => UnityWorldPost.Read(archive, scene), cancel).ConfigureAwait(false);
            await UnityWorldPostBuild.StoreAsync(post, localDB).ConfigureAwait(false);
            result.Notes.AddRange(UnityWorldPostBuild.Notes(post));
            scene.ReleaseSource(stats, scripts.Carried);

            watch.Restart();
            var extraTextures = new List<(string, bool)>();
            extraTextures.AddRange(UnityWorldPost.Pictures(post).Select(guid => (guid, false)));
            foreach (var terrain in terrains)
                extraTextures.AddRange(terrain.TexturesWanted());
            extraTextures.AddRange(scripts.WantedTextures.Select(guid => (guid, false)));
            foreach (var node in UnityWorldScene.All(scene.Roots))
                if (node.InUi && node.Components != null)
                    foreach (var doc in node.Components)
                        if (UnityWorldUi.IsImage(doc) && doc["m_Sprite"]?.Ref.Guid is { Length: > 0 } sprite && sprite != "0000000000000000f000000000000000")
                            extraTextures.Add((sprite, false));
                        else if (UnityWorldUi.IsRawImage(doc) && doc["m_Texture"]?.Ref.Guid is { Length: > 0 } raw && raw != "0000000000000000f000000000000000")
                            extraTextures.Add((raw, false));
                        else if (UnityWorldUiControls.IsDropdown(doc))
                            extraTextures.AddRange(UnityWorldDropdowns.Pictures(doc).Select(option => (option.Guid!, false)));
            var uiSprites = await Task.Run(() => UnityUiSprites.Read(archive, UnityWorldScene.All(scene.Roots)), cancel).ConfigureAwait(false);
            var wanted = new UnityImportCandidate { Name = file.Name, SourcePath = file.Path };
            wanted.SwappedMaterials.UnionWith(scene.Materials);
            wanted.SwappedMaterials.UnionWith(scripts.WantedMaterials);
            var plan = await Task.Run(() => UnityPackageImporter.PlanMaterialsAsync(archive, wanted, new List<(UnityPackageAsset, UnityModelMeta)>(), localDB, result, extraTextures, world: true), cancel).ConfigureAwait(false);
            await uiSprites.BrightenAsync(archive, localDB, plan.Textures).ConfigureAwait(false);
            var sky = await UnityWorldSky.ReadAsync(archive, file, localDB, result.Notes).ConfigureAwait(false);
            var scriptSkies = new Dictionary<string, UnityWorldSky>(StringComparer.OrdinalIgnoreCase);
            foreach (var guid in scripts.WantedSkies)
            {
                if (archive.Find(guid) is { File: not null }
                    && await UnityWorldSky.FromMaterialAsync(archive, guid, localDB, result.Notes).ConfigureAwait(false) is { } scriptSky)
                    scriptSkies[guid] = scriptSky;
            }
            stats.MaterialSeconds = watch.Elapsed.TotalSeconds;
            stats.Textures = result.TexturesImported;

            // objects stay separate. store each mesh something draws or collides with once, however many share it
            watch.Restart();
            UnityWorldObjects.MarkMoved(UnityWorldScene.All(scene.Roots));
            UnityWorldMirrors.Measure(UnityWorldScene.All(scene.Roots), scripts, result.Notes);
            var meshes = await StoreMeshesAsync(scene, localDB, result.Notes, cancel).ConfigureAwait(false);
            var scriptMeshes = await StoreScriptMeshesAsync(scene, scripts, meshes, localDB, cancel).ConfigureAwait(false);
            stats.MeshSeconds = watch.Elapsed.TotalSeconds;
            var clips = await StoreClipsAsync(archive, scene, scripts, localDB, result.Notes, cancel).ConfigureAwait(false);
            var controllers = await UnityWorldAnimators.StoreAsync(archive, scene, localDB, result.Notes, cancel).ConfigureAwait(false);

            watch.Restart();
            foreach (var terrain in terrains)
                await terrain.BakeAsync(localDB, stats, cancel).ConfigureAwait(false);
            stats.TerrainSeconds += watch.Elapsed.TotalSeconds;

            // done with the parsed models and the scene's own meshes from here
            foreach (var model in scene.Models.Values)
                if (model != null)
                    foreach (var mesh in model.Pieces.Meshes)
                        mesh.Clear();
            scene.Models.Clear();

            UnityWorldObjects.MarkKept(scene.Roots);
            bool authorBake = UnityWorldScene.All(scene.Roots).Any(n => (n.StaticFlags & 1) != 0);
            var builder = new UnityWorldBuild(target, plan, meshes, terrains, sky, stats, result.Notes, ownWorld, clips, scriptMeshes, controllers)
            {
                ScriptSkies = scriptSkies,
                UiSprites = uiSprites,
                SceneFog = UnityWorldSky.ReadFog(archive, file),
                SceneAmbient = UnityWorldSky.ReadAmbient(archive, file),
                Lightmaps = lightmaps,
                AuthorBakeFlags = authorBake,
                Post = post,
            };
            watch.Restart();
            var world = target.World;
            await OnWorld(world, builder.Begin).ConfigureAwait(false);
            foreach (var root in scene.Roots)
                builder.Enqueue(root, builder.Root);
            while (!builder.Done)
            {
                cancel.ThrowIfCancellationRequested();
                if (target.IsDestroyed)
                    throw new OperationCanceledException();
                await OnWorld(world, () =>
                {
                    var slice = Stopwatch.StartNew();
                    double budget = world.Focus == World.WorldFocus.Background ? BackgroundSliceSeconds : SliceSeconds;
                    while (!builder.Done && slice.Elapsed.TotalSeconds < budget)
                        builder.Step();
                    stats.BuildSlices++;
                    stats.WorstBuildSliceMs = System.Math.Max(stats.WorstBuildSliceMs, slice.Elapsed.TotalMilliseconds);
                }).ConfigureAwait(false);
            }
            await OnWorld(world, builder.Finish).ConfigureAwait(false);
            stats.BuildSeconds = watch.Elapsed.TotalSeconds;
            stats.Animators = builder.Animators;
            // the world stands by now, scripts that fail to place leave it as it is
            try
            {
                await scripts.PlaceAsync(world, builder.Root, result, action => OnWorld(world, action), cancel, builder.ScriptAsset).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Warn($"UnityWorld: '{file.Path}' scripts could not be placed: {ex}");
            }
            stats.Scripts = scripts;
            if (stats.Sounds + builder.Animators + builder.Canvases > 0)
                result.Notes.Add(Lumora.Core.Components.Import.UnityImportLocale.WorldLive(stats.Sounds, builder.Animators, builder.Canvases, scripts.UiWired).Resolve());
            if (scene.ScreenCanvases > 0)
                result.Notes.Add(Lumora.Core.Components.Import.UnityImportLocale.ScreenCanvases(scene.ScreenCanvases).Resolve());
            stats.Materials = builder.MaterialsBuilt;
            foreach (var (family, count) in builder.Families)
                result.MaterialsByFamily[family] = count;
            result.Root = builder.Root;
            await TextureSourceResizer.ResizeImportedAsync(builder.Root, maxTextureSize, result.Notes.Add).ConfigureAwait(false);
            UnityPackageImporter.NoteBinaryAssets(archive, result.Notes);
            result.Succeeded = true;
        }
        catch (OperationCanceledException)
        {
            result.FailureReason = "The import was cancelled.";
        }
        catch (Exception ex)
        {
            result.FailureReason = ex.Message;
            Logger.Warn($"UnityWorld: '{file.Path}' failed: {ex}");
        }
        stats.TotalSeconds = total.Elapsed.TotalSeconds;
        Logger.Log($"UnityWorld: '{file.Path}' {(result.Succeeded ? "imported" : "failed: " + result.FailureReason)} in {stats.TotalSeconds:0.0} s "
            + $"(read {stats.ReadSeconds:0.0}, materials {stats.MaterialSeconds:0.0}, meshes {stats.MeshSeconds:0.0}, terrain {stats.TerrainSeconds:0.0}, build {stats.BuildSeconds:0.0}); "
            + $"{stats.Objects} objects -> {stats.Slots} slots, {stats.Renderers} renderers, {stats.Materials} materials ({stats.SharedMaterials} files the same as another), "
            + $"{stats.Terrains} terrains in {stats.TerrainChunks} chunks ({stats.TerrainVertices} vertices), {stats.Lights} lights, {stats.Colliders} colliders, {stats.Probes} probes, {stats.Mirrors} mirrors; "
            + $"worst slice {stats.WorstBuildSliceMs:0.0} ms over {stats.BuildSlices} slices");
        return result;
    }

    // each mesh still drawn or collided with, stored once however many objects share it
    private static async Task<Dictionary<PhosMesh, Uri>> StoreMeshesAsync(UnityWorldScene scene, LocalDB localDB, List<string> notes, CancellationToken cancel)
    {
        var wanted = new HashSet<PhosMesh>();
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Renderer is { } renderer && renderer.Mesh is { } mesh)
                wanted.Add(mesh);
            if (node.Components == null)
                continue;
            foreach (var doc in node.Components)
                if (doc.ClassId == UnityWorldObjects.MeshColliderClass && UnityWorldObjects.ColliderMesh(scene, doc) is { } shape)
                    wanted.Add(shape.Mesh);
        }
        var stored = new Dictionary<PhosMesh, Uri>();
        foreach (var mesh in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            var local = await localDB.SaveMeshAsync(mesh).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(local))
                stored[mesh] = new Uri(local);
            else
                notes.Add("A mesh could not be stored and is left out.");
        }
        foreach (var node in UnityWorldScene.All(scene.Roots))
            if (node.Components != null)
                foreach (var doc in node.Components)
                    if (doc.ClassId == UnityWorldObjects.MeshColliderClass && UnityWorldObjects.ColliderMesh(scene, doc) is { } shape && stored.TryGetValue(shape.Mesh, out var uri))
                        (node.ColliderMeshes ??= new Dictionary<UnityDocument, (Uri, float)>())[doc] = (uri, shape.Unit);
        return stored;
    }

    private static async Task<Dictionary<(string, long), (Uri Uri, float Unit)>> StoreScriptMeshesAsync(UnityWorldScene scene, UnityWorldScripts scripts,
        Dictionary<PhosMesh, Uri> stored, LocalDB localDB, CancellationToken cancel)
    {
        var found = new Dictionary<(string, long), (Uri Uri, float Unit)>();
        foreach (var (guid, fileId) in scripts.WantedMeshes)
        {
            cancel.ThrowIfCancellationRequested();
            PhosMesh? mesh = null;
            float unit = 1f;
            var asset = scene.Archive.Find(guid);
            if (asset?.File == null)
                continue;
            if (UnityCandidateFinder.IsModelFile(asset))
            {
                if (await scene.EnsureModelAsync(guid, cancel).ConfigureAwait(false) is { } model && model.FindMesh(fileId) is { } piece)
                {
                    mesh = piece.Mesh.Mesh;
                    unit = model.Unit;
                }
            }
            else
            {
                try
                {
                    mesh = UnityMeshAsset.ReadFile(scene.Archive, asset, fileId);
                }
                catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
                {
                    mesh = null;
                }
            }
            if (mesh == null)
                continue;
            if (!stored.TryGetValue(mesh, out var uri))
            {
                var local = await localDB.SaveMeshAsync(mesh).ConfigureAwait(false);
                if (string.IsNullOrEmpty(local))
                    continue;
                uri = new Uri(local);
                stored[mesh] = uri;
            }
            found[(guid, fileId)] = (uri, unit);
        }
        return found;
    }

    // each clip a sound source starts with or a converted script plays, stored once, a few at a time
    private static async Task<Dictionary<string, Uri>> StoreClipsAsync(UnityPackageArchive archive, UnityWorldScene scene, UnityWorldScripts scripts,
        LocalDB localDB, List<string> notes, CancellationToken cancel)
    {
        var wanted = new HashSet<string>(scripts.WantedClips, StringComparer.OrdinalIgnoreCase);
        foreach (var node in UnityWorldScene.All(scene.Roots))
            if (node.Components != null)
                foreach (var doc in node.Components)
                    if (doc.ClassId == UnityWorldObjects.AudioSourceClass && doc["m_audioClip"]?.Ref.Guid is { Length: > 0 } guid)
                        wanted.Add(guid);
        var clips = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        using var gate = new SemaphoreSlim(4);
        var stores = new List<Task>();
        foreach (var guid in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            var asset = archive.Find(guid);
            if (asset?.File == null || !Lumora.Audio.AudioDecoders.IsSupportedExtension(asset.Extension))
                continue;
            await gate.WaitAsync(cancel).ConfigureAwait(false);
            stores.Add(Task.Run(async () =>
            {
                try
                {
                    var uri = await localDB.ImportLocalAssetAsync(asset.File, LocalDB.ImportLocation.Copy).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(uri))
                        lock (clips)
                            clips[guid] = new Uri(uri);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    lock (notes)
                        notes.Add(Lumora.Core.Components.Import.UnityImportLocale.SoundUnstored(asset.Path, ex.Message).Resolve());
                }
                finally
                {
                    gate.Release();
                }
            }, cancel));
        }
        await Task.WhenAll(stores).ConfigureAwait(false);
        return clips;
    }

    private static Task OnWorld(World world, Action action)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        world.RunSynchronously(() =>
        {
            try
            {
                action();
                done.TrySetResult(true);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }
}
