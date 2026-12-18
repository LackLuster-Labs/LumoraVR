// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Import;
using Lumora.Core.Input;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public class ModelImportSettings
{
    public float Scale { get; set; } = 1.0f;

    public bool ImportBones { get; set; } = true;

    public bool ImportAnimations { get; set; } = true;

    public bool ImportMaterials { get; set; } = true;

    public bool GenerateColliders { get; set; } = true;

    // import lands as one grabbable object, a grab on the import slot scalable or not and an object root so tools and
    // photos take it whole
    public bool Grabbable { get; set; } = true;
    public bool Scalable { get; set; } = true;

    // whether those colliders block walking users, see the attach site for why it's separate
    public bool SolidToPeople { get; set; }

    public bool SetupIK { get; set; } = true;

    public bool Center { get; set; } = true;

    public bool Rescale { get; set; } = true;

    public float TargetHeight { get; set; } = 1.7f;

    public bool BindInTPose { get; set; } = false;

    public bool IsAvatarImport { get; set; } = false;

    // import at the files declared size, FBX unit factor times Scale, not file units read as metres
    // applied before the rig is measured so avatar height comes out in metres too. ignored when Rescale is on
    public bool UseFileUnits { get; set; }

    // caller already scaled the target by an assumed unit, Scale. a file that states its unit wins and lands at real
    // size, one that doesnt keeps Scale
    // ignored when Rescale is on
    public bool PreferFileUnits { get; set; }

    // normals/tangents/flat-shaded need the shared decode post-process, NOT applied here, see ImportModelPhosAsync -xlinka

    public ModelMaterialType Material { get; set; } = ModelMaterialType.Lit;

    public bool MakeDualSided { get; set; } = false;

    public bool ImportAlbedoColor { get; set; } = true;

    public bool ImportEmissive { get; set; } = true;

    public bool ForceNoMipMaps { get; set; } = false;

    // -1 = original. Positive values shrink stored texture sources, keeping aspect ratio.
    public int MaxTextureSize { get; set; } = -1;

    // called once per surface on the world thread. null = importer builds its own -xlinka
    public Func<ModelMaterialRequest, MaterialProvider?>? MaterialOverride { get; set; }

    // materials a node keeps past its last surface, the request index is the first slot past it. the last renderer
    // of the node gets them and draws that surface again with each, world thread - xlinka
    public Func<ModelMaterialRequest, IReadOnlyList<MaterialProvider>>? ExtraMaterials { get; set; }

    // world thread, once the nodes exist, before skeleton, rig and markers read them
    public Action<ModelImportResult>? BeforeRig { get; set; }

    // world thread, after build and placement, before the import reports done
    public Action<ModelImportResult>? AfterBuild { get; set; }

    public IReadOnlyDictionary<BodyNode, string>? HumanBones { get; set; }

    // fitted primitive or convex hull per static part, needs GenerateColliders -xlinka
    public bool FitColliders { get; set; }

    public bool ImportLights { get; set; }

    public bool ImportCameras { get; set; }

    public bool AssetsOnly { get; set; }

    // materials with no texture in the file take images beside the model named after them
    public bool MatchTexturesByName { get; set; }

    // opens the avatar studio over the model once it's in, markers already on the rig
    public bool OpenAvatarStudio { get; set; }

    public ModelAssetPlacement AssetPlacement { get; set; } = ModelAssetPlacement.WithParts;

    public bool ShareAssets { get; set; }

    // material kind by the file's material name, unnamed ones take Material
    public IReadOnlyDictionary<string, ModelMaterialType>? MaterialTypes { get; set; }

    public bool VertexColors { get; set; }

    public ModelMaterialType MaterialTypeFor(string? sourceName)
        => sourceName != null && MaterialTypes != null && MaterialTypes.TryGetValue(sourceName, out var type) ? type : Material;
}

public readonly record struct ModelMaterialRequest(string SourceName, Slot Model, Slot Node, Slot Renderer, int Index);

public class ModelImportResult
{
    public bool Success { get; set; }
    public string ErrorMessage { get; set; } = null!;
    public Slot RootSlot { get; set; } = null!;
    public SkeletonBuilder Skeleton { get; set; } = null!;
    public List<SkinnedMeshRenderer> SkinnedMeshes { get; set; } = new();
    public readonly List<string> AmbiguousBones = new();
    public string LocalUri { get; set; } = null!;

    // source order, empty when the model has none
    public List<AnimationProvider> AnimationProviders { get; set; } = new();

    public Animator Animator { get; set; } = null!;

    // metres per file unit as declared, 1 when the file declares nothing
    public float FileUnitScale { get; set; } = 1f;

    // slot of the files root node, everything the file defines hangs under it
    // the model slot also holds what the import adds like references, animations, materials
    public Slot? NodeRoot { get; set; }

    // set when avatar setup was asked for and the bones didnt read as a body. what was missing and how each bone read
    public string? RigReport { get; set; }
}

public static partial class ModelImporter
{
    public static readonly string[] SupportedExtensions = new[]
    {
        ".glb",
        ".gltf",
        ".vrm",
        ".fbx",
        ".obj",
        ".dae",
        ".3ds",
        ".stl",
        ".ply",
        ".x",
        ".ase"
    };

    // fraction of bounding box diagonal since mesh files state no bloody units, a fixed 0.001 deletes a blink or
    // strips nothing
    // about 20 micrometres on a human-sized model, above exporter float noise and below any motion a face can show -xlinka
    private const float BlendShapeStripDiagonalFraction = 1e-5f;

    public static bool IsSupportedFormat(string filePath)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        foreach (var ext in SupportedExtensions)
        {
            if (extension == ext)
                return true;
        }
        return false;
    }

    public static async Task<ModelImportResult> ImportModelAsync(
        string filePath,
        Slot targetSlot,
        ModelImportSettings? settings = null,
        LocalDB? localDB = null,
        IProgress<ImportProgress>? progress = null)
    {
        settings ??= new ModelImportSettings();
        var result = new ModelImportResult();

        if (!File.Exists(filePath))
        {
            result.ErrorMessage = $"File not found: {filePath}";
            Logger.Error($"ModelImporter: {result.ErrorMessage}");
            return result;
        }

        if (!IsSupportedFormat(filePath))
        {
            result.ErrorMessage = $"Unsupported format: {Path.GetExtension(filePath)}";
            Logger.Error($"ModelImporter: {result.ErrorMessage}");
            return result;
        }

        return await ImportModelPhosAsync(filePath, targetSlot, settings, localDB, progress);
    }

    public static async Task<ModelImportResult> ImportAvatarAsync(
        string filePath,
        Slot targetSlot,
        LocalDB? localDB = null,
        IProgress<ImportProgress>? progress = null)
    {
        var settings = new ModelImportSettings
        {
            ImportBones = true,
            ImportAnimations = false,
            SetupIK = true,
            IsAvatarImport = true,
            Rescale = true,
            TargetHeight = 1.7f,
            GenerateColliders = true,
        };

        return await ImportModelAsync(filePath, targetSlot, settings, localDB, progress);
    }

    // Assimp, glTF and Godot are all right-handed Y-up so no axis negate, no winding flip
    // parse once and bake, a whole-file parse per mesh was 3.4 s and ~3.9 GB apiece ffs -xlinka
    private static async Task<ModelImportResult> ImportModelPhosAsync(
        string filePath, Slot targetSlot, ModelImportSettings settings, LocalDB? localDB,
        IProgress<ImportProgress>? progress)
    {
        var result = new ModelImportResult();
        bool ownsSourceGate = false;
        try
        {
            progress?.Report(new ImportProgress(ImportStage.Fetching, 0.05f));
            var humanBones = settings.HumanBones;
            if (settings.SetupIK && humanBones == null && File.Exists(filePath + ".meta"))
                humanBones = await Task.Run(() => ReadHumanoidSidecar(filePath + ".meta")).ConfigureAwait(false);
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string hint = ext == ".vrm" ? ".glb" : ext; // VRM is GLB, Assimp needs a known hint
            string modelDir = Path.GetDirectoryName(filePath) ?? ""; // for resolving external texture files

            // same post-process steps as the per-mesh decode or mesh indices wont line up
            // Task.Run since if an upstream await completes synchronously the bloody parse runs inline on the main
            // thread for seconds
            progress?.Report(new ImportProgress(ImportStage.Decoding, 0.12f));

            // same gate as the asset path, held through baking so the next native scene cant overlap this ones meshes
            await Assets.AssetManager.SourceParseGate.WaitAsync().ConfigureAwait(false);
            ownsSourceGate = true;
            Assimp.Scene scene = await System.Threading.Tasks.Task.Run(() =>
            {
                // read inside the gate so queued imports don't hold whole-file buffers
                var bytes = File.ReadAllBytes(filePath);
                if (ext == ".fbx") bytes = FbxImportLayers.Prepare(bytes);
                // model from these bytes, companions like OBJ .mtl and .gltf buffers only from its own folder, see
                // ModelFileAccess
                using var access = new ModelFileAccess(bytes, Path.GetFileNameWithoutExtension(filePath) + hint, modelDir);
                using var actx = new Assimp.AssimpContext();
                actx.SetIOSystem(access);
                MeshDecoder.KeepConstantUVs(actx);
                var parsed = actx.ImportFile(access.MainName, MeshDecoder.GetAssimpPostProcessSteps(perMesh: true, hint));
                if (settings.VertexColors)
                    PrepareVertexColors(parsed, hint);
                return parsed;
            }).ConfigureAwait(false);

            if (scene == null || !scene.HasMeshes || scene.MeshCount == 0)
            {
                result.ErrorMessage = "Assimp produced no meshes";
                Logger.Error($"ModelImporter(Phos): {result.ErrorMessage} for '{filePath}'");
                return result;
            }

            // EVERYTHING THE LATER STAGES NEED OUT OF THE PARSE, TAKEN NOW, AS PLAIN DATA
            // an Assimp node holds its parent chain and through that the whole bloody scene, copy out and never keep one -xlinka
            int meshCount = scene.MeshCount;
            var parts = MeshGrouping.Capture(scene);
            var boneNames = CollectBoneNames(scene);
            var nodeTree = CaptureNode(scene.RootNode);
            var boneNodes = ResolveBoneNodes(scene, nodeTree, result.AmbiguousBones);
            var extras = settings.AssetsOnly ? null : SceneExtras.Capture(scene, settings, hint);
            float? declaredUnit = FileUnitScale(scene);
            result.FileUnitScale = declaredUnit ?? 1f;
            float baseScale = settings.UseFileUnits && !settings.Rescale ? result.FileUnitScale * settings.Scale : 1f;
            // dialog already scaled by Scale. a file declaring its unit lands at that size, otherwise the two
            // multiply
            // "Meters" on a centimetre FBX, common shit tool output, would be a hundred times too big -xlinka
            if (settings.PreferFileUnits && !settings.Rescale && declaredUnit is float unit && settings.Scale > 0f)
                baseScale = unit / settings.Scale;

            // ONE RENDERER PER NODE AND KIND, NOT PER SCENE MESH
            // a multi-material object is one mesh per material on a node, rejoined by deform, so bones, shapes alone
            // or neither -xlinka
            var units = new List<MeshGrouping.Unit>();
            var noTriangles = new SortedSet<int>();
            GroupNodes(nodeTree, parts, units, new Dictionary<string, int>(StringComparer.Ordinal), noTriangles,
                mi => MeshGrouping.ExactBlendBytes(scene.Meshes[mi]));
            if (noTriangles.Count > 0)
                Logger.Log($"ModelImporter: left out {noTriangles.Count} mesh(es) of '{Path.GetFileName(filePath)}' with no triangles: {string.Join(", ", noTriangles)}");

            // OFF-THREAD, texture saves are file IO and never go on the world thread
            // ahead of the bake since it reads the scenes materials and embedded blobs and the bake releases the scene
            var resolvedMaterials = new Dictionary<int, ResolvedMaterial?>();
            var materialNames = new Dictionary<int, string>();
            int textureCount = CountTextureSlots(scene);
            int texturesDone = 0;
            var namedTextures = settings.MatchTexturesByName ? new TexturesByName(modelDir) : null;
            var textureResize = new TextureSourceResizer.ImportBatch(settings.MaxTextureSize, message => Logger.Warn(message));
            progress?.Report(new ImportProgress(ImportStage.Textures, 0.14f, 0, textureCount));
            foreach (var amesh in scene.Meshes)
            {
                if (amesh == null || resolvedMaterials.ContainsKey(amesh.MaterialIndex)) continue;
                if (amesh.MaterialIndex >= 0 && amesh.MaterialIndex < scene.MaterialCount)
                    materialNames[amesh.MaterialIndex] = scene.Materials[amesh.MaterialIndex]?.Name ?? "";
                var resolved = await ResolveMaterialAsync(scene, amesh.MaterialIndex, modelDir, localDB).ConfigureAwait(false);
                if (namedTextures != null && resolved != null)
                    await namedTextures.FillAsync(resolved, materialNames.GetValueOrDefault(amesh.MaterialIndex), localDB).ConfigureAwait(false);
                if (resolved != null)
                {
                    resolved.AlbedoUri = await textureResize.ResizeAsync(resolved.AlbedoUri).ConfigureAwait(false);
                    resolved.NormalUri = await textureResize.ResizeAsync(resolved.NormalUri, normalMap: true).ConfigureAwait(false);
                    resolved.EmissiveUri = await textureResize.ResizeAsync(resolved.EmissiveUri).ConfigureAwait(false);
                    resolved.MetallicUri = await textureResize.ResizeAsync(resolved.MetallicUri).ConfigureAwait(false);
                    resolved.OcclusionUri = await textureResize.ResizeAsync(resolved.OcclusionUri).ConfigureAwait(false);
                }
                resolvedMaterials[amesh.MaterialIndex] = resolved;
                texturesDone += CountResolvedTextures(resolved);
                textureCount = System.Math.Max(textureCount, texturesDone);
                progress?.Report(new ImportProgress(ImportStage.Textures,
                    0.14f + 0.16f * (textureCount > 0 ? System.Math.Min(1f, (float)texturesDone / textureCount) : 1f),
                    texturesDone, textureCount));
            }
            if (settings.VertexColors)
                MarkVertexColored(scene, resolvedMaterials, filePath);

            // clips go in the content-addressed DB, replicated by hash. no local DB means no URL, so animation import skips
            // ahead of the bake because morph channels are named off the meshes -xlinka
            var animations = new List<(Animation.AnimationClip clip, Uri uri)>();
            if (settings.ImportAnimations && scene.HasAnimations)
            {
                progress?.Report(new ImportProgress(ImportStage.Animations, 0.32f));
                var extracted = AnimationExtractor.Extract(scene);
                if (extracted.Count > 0 && localDB == null)
                {
                    Logger.Warn($"ModelImporter: '{Path.GetFileNameWithoutExtension(filePath)}' has {extracted.Count} animation(s) but no local DB is available - skipping animation import.");
                }
                else
                {
                    foreach (var clip in extracted)
                    {
                        var localUri = await localDB!.SaveAssetAsync(clip.ToBytes(), ".lanim").ConfigureAwait(false);
                        if (string.IsNullOrEmpty(localUri))
                        {
                            Logger.Warn($"ModelImporter: failed to store animation clip '{clip.Name}'");
                            continue;
                        }
                        animations.Add((clip, new Uri(localUri)));
                    }
                }
            }

            // BAKE, off-thread, one unit at a time, Clear()ed on the way out
            // a converted mesh is the imports biggest allocation, blend shape deltas run to hundreds of fucking MB -xlinka
            var unitUris = new Uri?[units.Count];
            var unitSubmeshParts = new int[]?[units.Count];
            var partUris = new Dictionary<int, Uri>();
            var partConverted = new bool[meshCount];
            var meshUsable = new bool[meshCount];
            // positions for the rescale/center bounds at the end, so the Assimp scene can go once the last mesh
            // converts, not pinned to the last chunk
            // one list per baked mesh, each measured where its own renderer draws it -xlinka
            var unitPoints = new List<float3>?[units.Count];
            var partPoints = new List<float3>?[meshCount];
            int strippedShapes = 0;
            var nodeRest = MeshDecoder.BuildNodeRestMap(scene);

            var lastUse = new int[meshCount];
            Array.Fill(lastUse, -1);
            for (int u = 0; u < units.Count; u++)
            {
                foreach (int mi in units[u].Parts)
                    lastUse[mi] = u;
            }
            for (int mi = 0; mi < meshCount; mi++)
            {
                if (lastUse[mi] < 0)
                    scene.Meshes[mi] = null!;
            }

            progress?.Report(new ImportProgress(ImportStage.Decoding, 0.34f, 0, units.Count));
            for (int u = 0; u < units.Count; u++)
            {
                var unitParts = units[u].Parts;
                if (unitParts.Length > 1 && localDB != null)
                {
                    var points = new List<float3>();
                    var group = await BakeGroupAsync(scene, unitParts, hint, nodeRest, localDB, points, filePath).ConfigureAwait(false);
                    strippedShapes += group.Stripped;
                    unitUris[u] = group.Uri;
                    unitSubmeshParts[u] = group.SubmeshParts;
                    if (group.Uri != null)
                        unitPoints[u] = points;
                }

                if (unitUris[u] == null)
                {
                    foreach (int mi in unitParts)
                    {
                        if (partConverted[mi])
                            continue;
                        partConverted[mi] = true;
                        var points = new List<float3>();
                        var part = await BakePartAsync(scene, mi, hint, nodeRest, localDB, points, filePath).ConfigureAwait(false);
                        partPoints[mi] = points;
                        strippedShapes += part.Stripped;
                        meshUsable[mi] = part.Usable;
                        if (part.Uri != null)
                            partUris[mi] = part.Uri;
                    }
                }

                foreach (int mi in unitParts)
                {
                    if (lastUse[mi] == u)
                        scene.Meshes[mi] = null!;
                }

                progress?.Report(new ImportProgress(ImportStage.Decoding,
                    0.34f + 0.26f * (float)(u + 1) / units.Count, u + 1, units.Count));
            }
            if (strippedShapes > 0)
                Logger.Debug($"ModelImporter: dropped {strippedShapes} blend shape(s) with no measurable deltas from '{Path.GetFileNameWithoutExtension(filePath)}'.");
            if (localDB == null)
                Logger.Warn("ModelImporter: no local DB - meshes cannot be baked, so each provider will re-parse the source model on every peer.");

            // LAST READER OF THE SCENE. past here only the plain arrays taken above -xlinka
            scene = null!;
            Assets.AssetManager.SourceParseGate.Release();
            ownsSourceGate = false;

            // record always, copy only on fallback since baked meshes never read the model file again
            // a fallback provider carries the URI on every peer for the contents life so those bytes have to be owned -xlinka
            if (localDB != null)
            {
                bool anyFallback = false;
                for (int mi = 0; mi < meshCount; mi++)
                {
                    if (meshUsable[mi] && !partUris.ContainsKey(mi))
                    {
                        anyFallback = true;
                        break;
                    }
                }
                result.LocalUri = await localDB.ImportLocalAssetAsync(filePath,
                    anyFallback ? LocalDB.ImportLocation.Copy : LocalDB.ImportLocation.Original).ConfigureAwait(false);
            }

            // WORLD THREAD, CHUNKED. data-model and scene-tree writes only legal here under the Implementer lock
            // each chunk via OnWorldAsync lands on its own frame -xlinka
            World world = targetSlot.World;

            // chunk 1 = node hierarchy, one Slot per captured node with its local TRS
            progress?.Report(new ImportProgress(ImportStage.Hierarchy, 0.64f));
            Slot modelSlot = null!;
            var nameToSlot = new Dictionary<string, Slot>();
            var nodeSlots = new Dictionary<NodeData, Slot>();
            var meshNodeSlots = new List<(int[] units, Slot slot)>();
            AssetHome home = null!;
            await OnWorldAsync(world, () =>
            {
                modelSlot = targetSlot.AddSlot(Path.GetFileNameWithoutExtension(filePath));
                result.RootSlot = modelSlot;
                home = new AssetHome(settings, modelSlot);
                if (settings.AssetsOnly)
                    return;
                if (settings.Grabbable)
                {
                    var grab = targetSlot.GetComponent<Grabbable>() ?? targetSlot.AttachComponent<Grabbable>();
                    grab.Scalable.Value = settings.Scalable;
                    if (targetSlot.GetComponent<ObjectRoot>() == null)
                        targetSlot.AttachComponent<ObjectRoot>();
                }
                if (baseScale != 1f)
                    modelSlot.LocalScale.Value = new float3(baseScale, baseScale, baseScale);
                result.NodeRoot = BuildNodeSlots(nodeTree, modelSlot, nameToSlot, meshNodeSlots, nodeSlots);
            });

            // sourceUri only matters when nothing could be baked, then the source model gets decoded per mesh by index
            var sourceUri = !string.IsNullOrEmpty(result.LocalUri) ? new Uri(result.LocalUri) : new Uri(filePath);

            if (settings.AssetsOnly)
            {
                var bake = new BakedMeshes(units, parts, unitUris, unitSubmeshParts, partUris, meshUsable, sourceUri);
                await BuildAssetsOnlyAsync(world, home, nodeTree, bake, resolvedMaterials, materialNames, animations, settings, result, progress).ConfigureAwait(false);
                result.Success = true;
                Logger.Debug($"ModelImporter: '{Path.GetFileNameWithoutExtension(filePath)}' as assets only - {home.Describe()}");
                return result;
            }

            // chunk 2 = skeleton from the union of mesh bone names + avatar rig/IK if it reads as a biped
            progress?.Report(new ImportProgress(ImportStage.Skeleton, 0.68f));
            SkeletonBuilder? skelBuilder = null;
            await OnWorldAsync(world, () =>
            {
                settings.BeforeRig?.Invoke(result);
                var skeletonSlots = new Dictionary<string, Slot>(nameToSlot);
                foreach (var (name, node) in boneNodes)
                    if (nodeSlots.TryGetValue(node, out var slot))
                        skeletonSlots[name] = slot;
                skelBuilder = BuildSkeletonAndRig(boneNames, modelSlot, skeletonSlots, settings, result, humanBones);
            });

            progress?.Report(new ImportProgress(ImportStage.Meshes, 0.70f, 0, meshNodeSlots.Count));
            int totalMeshNodes = meshNodeSlots.Count;
            int meshNodeDone = 0;
            int renderers = 0;
            var measured = new List<(List<float3> Points, Slot Slot)>();
            var unitFits = new ShapeFit?[units.Count];
            var partFits = new ShapeFit?[meshCount];
            bool fitShapes = settings.GenerateColliders && settings.FitColliders;
            foreach (var (nodeUnits, slot) in meshNodeSlots)
            {
                var unitIndices = nodeUnits;
                var capturedSlot = slot;
                await OnWorldAsync(world, () =>
                {
                    // merged unit = one renderer, a unit baked part by part = one per part
                    // a node left with a single renderer carries it on itself -xlinka
                    var entries = new List<(int Unit, int Part)>();
                    foreach (int u in unitIndices)
                    {
                        if (unitUris[u] != null)
                        {
                            entries.Add((u, -1));
                            continue;
                        }
                        foreach (int mi in units[u].Parts)
                        {
                            if (meshUsable[mi])
                                entries.Add((u, mi));
                        }
                    }

                    int nodeSurface = 0;
                    Slot? lastMeshSlot = null;
                    foreach (var (u, mi) in entries)
                    {
                        var unit = units[u];
                        Slot meshSlot = entries.Count == 1
                            ? capturedSlot
                            : capturedSlot.AddSlot($"Mesh{(mi >= 0 ? mi : unit.Parts[0])}");
                        lastMeshSlot = meshSlot;
                        if (mi >= 0)
                        {
                            bool baked = partUris.TryGetValue(mi, out var partUri);
                            if (fitShapes && partFits[mi] == null && partPoints[mi] is { Count: > 0 } fitPoints)
                                partFits[mi] = ShapeFit.Of(fitPoints);
                            AttachRenderer(meshSlot, unit.Kind, baked ? partUri! : sourceUri, baked ? -1 : mi,
                                new[] { parts[mi].MaterialIndex }, resolvedMaterials, settings, skelBuilder, result,
                                new SurfaceContext(modelSlot, capturedSlot, nodeSurface, materialNames), home, partFits[mi]);
                            nodeSurface++;
                            if (partPoints[mi] is { } points)
                                measured.Add((points, meshSlot));
                        }
                        else
                        {
                            var submeshParts = unitSubmeshParts[u] ?? unit.Parts;
                            var materialIndices = new int[submeshParts.Length];
                            for (int k = 0; k < submeshParts.Length; k++)
                                materialIndices[k] = parts[submeshParts[k]].MaterialIndex;
                            if (fitShapes && unitFits[u] == null && unitPoints[u] is { Count: > 0 } fitPoints)
                                unitFits[u] = ShapeFit.Of(fitPoints);
                            AttachRenderer(meshSlot, unit.Kind, unitUris[u]!, -1,
                                materialIndices, resolvedMaterials, settings, skelBuilder, result,
                                new SurfaceContext(modelSlot, capturedSlot, nodeSurface, materialNames), home, unitFits[u]);
                            nodeSurface += materialIndices.Length;
                            if (unitPoints[u] is { } points)
                                measured.Add((points, meshSlot));
                        }
                        renderers++;
                    }

                    // only when every part made a surface, else the slot numbers past the end would not be the extras
                    int nodeParts = 0;
                    foreach (int u in unitIndices)
                        nodeParts += units[u].Parts.Length;
                    if (settings.ExtraMaterials != null && lastMeshSlot != null && nodeSurface == nodeParts)
                        AddExtraMaterials(lastMeshSlot, settings.ExtraMaterials(new ModelMaterialRequest("", modelSlot, capturedSlot, lastMeshSlot, nodeSurface)));
                });
                meshNodeDone++;
                progress?.Report(new ImportProgress(ImportStage.Meshes,
                    0.70f + 0.25f * (totalMeshNodes > 0 ? (float)meshNodeDone / totalMeshNodes : 1f),
                    meshNodeDone, totalMeshNodes));
            }

            // binds the in-memory clip not the provider asset so track-index bindings stay valid when the same clip arrives
            if (animations.Count > 0)
            {
                progress?.Report(new ImportProgress(ImportStage.Animations, 0.96f));
                await OnWorldAsync(world, () =>
                {
                    var holder = modelSlot.AddSlot("Animations");
                    foreach (var (clip, uri) in animations)
                    {
                        var clipSlot = holder.AddSlot(string.IsNullOrEmpty(clip.Name) ? "Clip" : clip.Name);
                        var provider = clipSlot.AttachComponent<AnimationProvider>();
                        provider.URL.Value = uri;
                        result.AnimationProviders.Add(provider);
                    }

                    // a rigged avatars bones belong to its IK and hand posing, an Animator on them locks the fingers
                    // even paused the bloody thing still writes its first frame so the clips stay under Animations for later
                    bool rigged = modelSlot.GetComponent<AvatarIK>() != null || modelSlot.GetComponent<Components.Avatar.QuadrupedIK>() != null;
                    if (rigged)
                        Logger.Log($"ModelImporter: {result.AnimationProviders.Count} clip(s) kept under Animations; no Animator on a rigged avatar");
                    if (skelBuilder != null && result.AnimationProviders.Count > 0 && !rigged)
                    {
                        var animator = modelSlot.AttachComponent<Animator>();
                        animator.Clip.Target = result.AnimationProviders[0];
                        animator.Playback.LoopMode = PlaybackLoopMode.Loop;
                        // paused on purpose, an import shouldn't start moving by itself. bindings are live, play in
                        // the inspector works
                        int bound = animator.AutoBind(modelSlot, animations[0].clip);
                        result.Animator = animator;
                        Logger.Debug($"ModelImporter: animator bound {bound}/{animations[0].clip.TrackCount} tracks of '{animations[0].clip.Name}'");
                    }
                });
            }

            // final chunk = rescale to target height + center
            if (settings.Rescale || settings.Center)
            {
                progress?.Report(new ImportProgress(ImportStage.Finishing, 0.98f));
                await OnWorldAsync(world, () => ApplyModelTransform(measured, modelSlot, settings, baseScale));
            }

            // after the rescale since light range and lens clip planes are world distances and final size is only known here
            if (extras is { IsEmpty: false })
                await OnWorldAsync(world, () => extras.Build(modelSlot, nameToSlot, result.FileUnitScale));

            // head hide was added with the rig, before any mesh existed to list in it
            if (settings.IsAvatarImport && skelBuilder != null)
                await OnWorldAsync(world, () => AvatarCalibration.ListHeadMeshes(modelSlot));

            // avatar setup was asked for and failed, put the reason next to the model and not only in the log
            if (result.RigReport != null)
                await OnWorldAsync(world, () => RigReport.Spawn(world, modelSlot.SlotName.Value, result.RigReport, ReportSpot(world, modelSlot)));

            if (settings.AfterBuild != null)
                await OnWorldAsync(world, () => settings.AfterBuild(result));

            if (settings.OpenAvatarStudio)
                await OnWorldAsync(world, () => OpenStudioFor(modelSlot));

            progress?.Report(new ImportProgress(ImportStage.Complete, 1f));
            result.Success = true;
            int bakedMeshes = partUris.Count;
            foreach (var unitUri in unitUris)
            {
                if (unitUri != null)
                    bakedMeshes++;
            }
            Logger.Debug($"ModelImporter(Phos/Assimp): '{Path.GetFileNameWithoutExtension(filePath)}' - {meshCount} meshes as {renderers} renderer(s) ({bakedMeshes} baked), {result.SkinnedMeshes.Count} skinned; {home.Describe()}");
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex.Message;
            Logger.Error($"ModelImporter(Phos): failed '{filePath}': {ex}");
        }
        finally
        {
            if (ownsSourceGate)
                Assets.AssetManager.SourceParseGate.Release();
        }
        return result;
    }

    // world mutations need the render thread and Implementer lock
    // resume the continuation off-thread so the next chunk waits for another frame - xlinka
    private static System.Threading.Tasks.Task OnWorldAsync(World world, Action action)
    {
        var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>(
            System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        if (world == null)
        {
            // no world to marshal onto, shouldnt happen on a live import, run inline so it never hangs
            try { action(); tcs.TrySetResult(true); } catch (Exception e) { tcs.TrySetException(e); }
            return tcs.Task;
        }
        world.RunSynchronously(() =>
        {
            try { action(); tcs.TrySetResult(true); }
            catch (Exception e) { tcs.TrySetException(e); }
        });
        return tcs.Task;
    }

    // union of mesh bone names in first-seen order, taken while the parse is alive so the skeleton chunk only needs names -xlinka
    private static List<string> CollectBoneNames(Assimp.Scene scene)
    {
        var boneNames = new List<string>();
        var boneSeen = new HashSet<string>();
        foreach (var amesh in scene.Meshes)
            if (amesh != null && amesh.HasBones)
                foreach (var b in amesh.Bones)
                    if (b != null && !string.IsNullOrEmpty(b.Name) && boneSeen.Add(b.Name))
                        boneNames.Add(b.Name);
        return boneNames;
    }

    private static string DescribeStripped(List<string> namesBeforeStrip, List<int> removedIndices)
    {
        const int Shown = 12;
        var sb = new System.Text.StringBuilder();
        int shown = System.Math.Min(removedIndices.Count, Shown);
        for (int i = 0; i < shown; i++)
        {
            if (i > 0) sb.Append(", ");
            int idx = removedIndices[i];
            sb.Append(idx >= 0 && idx < namesBeforeStrip.Count ? namesBeforeStrip[idx] : $"#{idx}");
        }
        if (removedIndices.Count > shown)
            sb.Append($" (+{removedIndices.Count - shown} more)");
        return sb.ToString();
    }

    // same bake as a lone mesh so file and hash stay stable. Usable with null uri = converted but not stored -xlinka
    private static async Task<(Uri? Uri, bool Usable, int Stripped)> BakePartAsync(Assimp.Scene scene, int mi,
        string hint, Dictionary<string, System.Numerics.Matrix4x4> nodeRest, LocalDB? localDB,
        List<float3>? positions, string filePath)
    {
        var phos = await System.Threading.Tasks.Task.Run(
            () => MeshDecoder.ConvertScene(scene, mi, hint, nodeRest)).ConfigureAwait(false);
        if (phos == null || phos.VertexCount == 0)
        {
            Logger.Warn($"ModelImporter: mesh {mi} of '{Path.GetFileName(filePath)}' converted to nothing; skipping.");
            return (null, false, 0);
        }

        int stripped = StripFlatShapes(phos, positions, $"mesh {mi}");
        Uri? uri = null;
        if (localDB != null)
        {
            var meshLocal = await SaveMeshOrNullAsync(localDB, phos, $"mesh {mi}", filePath).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(meshLocal))
                uri = new Uri(meshLocal);
            else
                Logger.Warn($"ModelImporter: failed to store mesh {mi} of '{Path.GetFileName(filePath)}'; it will load from the source model instead.");
        }

        // release now or the next conversion allocates on top of this one
        phos.Clear();
        return (uri, true, stripped);
    }

    // unit's parts as one mesh, a submesh each. null uri = bake the parts one by one -xlinka
    private static async Task<(Uri? Uri, int[]? SubmeshParts, int Stripped)> BakeGroupAsync(
        Assimp.Scene scene, int[] unitParts, string hint, Dictionary<string, System.Numerics.Matrix4x4> nodeRest,
        LocalDB localDB, List<float3> positions, string filePath)
    {
        string what = $"meshes {string.Join(", ", unitParts)}";
        Phos.PhosMesh phos;
        int[] submeshParts;
        try
        {
            (phos, submeshParts) = await System.Threading.Tasks.Task.Run(() =>
            {
                var merged = MeshDecoder.ConvertMeshGroup(scene, unitParts, hint, nodeRest, out var map);
                return (merged, map);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"ModelImporter: {what} of '{Path.GetFileName(filePath)}' could not be merged ({ex.Message}); baking them one by one.");
            return (null, null, 0);
        }

        if (phos == null || phos.VertexCount == 0 || submeshParts.Length == 0)
        {
            Logger.Warn($"ModelImporter: {what} of '{Path.GetFileName(filePath)}' merged to nothing; baking them one by one.");
            return (null, null, 0);
        }

        int stripped = StripFlatShapes(phos, positions, what);
        var meshLocal = await SaveMeshOrNullAsync(localDB, phos, what, filePath).ConfigureAwait(false);
        phos.Clear();
        if (string.IsNullOrEmpty(meshLocal))
        {
            Logger.Warn($"ModelImporter: {what} of '{Path.GetFileName(filePath)}' could not be stored as one mesh; baking them one by one.");
            return (null, null, 0);
        }
        return (new Uri(meshLocal), submeshParts, stripped);
    }

    private static async Task<string?> SaveMeshOrNullAsync(LocalDB localDB, Phos.PhosMesh phos, string what, string filePath)
    {
        try
        {
            return await localDB.SaveMeshAsync(phos).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"ModelImporter: {what} of '{Path.GetFileName(filePath)}' could not be baked: {ex.Message}");
            return null;
        }
    }

    // one walk collects positions for rescale/center when positions is given and sizes the blend shape epsilon, no
    // second pass over the verts
    // returns how many flat shapes got stripped -xlinka
    internal static int StripFlatShapes(Phos.PhosMesh phos, List<float3>? positions, string what)
    {
        var raw = phos.RawPositions;
        int vc = phos.VertexCount;
        if (positions != null)
            positions.Capacity = System.Math.Max(positions.Capacity, positions.Count + vc);
        float3 lo = raw[0], hi = raw[0];
        for (int v = 0; v < vc; v++)
        {
            var p = raw[v];
            positions?.Add(p);
            if (p.x < lo.x) lo.x = p.x;
            if (p.y < lo.y) lo.y = p.y;
            if (p.z < lo.z) lo.z = p.z;
            if (p.x > hi.x) hi.x = p.x;
            if (p.y > hi.y) hi.y = p.y;
            if (p.z > hi.z) hi.z = p.z;
        }

        if (phos.BlendShapeCount == 0)
            return 0;

        float diagonal = (hi - lo).Length;
        float epsilon = diagonal > 0f && float.IsFinite(diagonal)
            ? diagonal * BlendShapeStripDiagonalFraction
            : Phos.PhosMesh.BlendShapeDeltaEpsilon;

        var shapeNames = new List<string>(phos.BlendShapes.Count);
        for (int s = 0; s < phos.BlendShapes.Count; s++)
            shapeNames.Add(phos.BlendShapes[s].Name);
        var strippedIndices = new List<int>();
        int dropped = phos.StripEmptyBlendShapes(strippedIndices, epsilon);
        if (dropped > 0)
            Logger.Debug($"ModelImporter: {what} dropped {dropped} flat blend shape(s) under {epsilon:G3} ({diagonal:G4} bounds diagonal): {DescribeStripped(shapeNames, strippedIndices)}");
        return dropped;
    }

    private static IReadOnlyDictionary<BodyNode, string>? ReadHumanoidSidecar(string path)
    {
        try
        {
            // same metadata limit as the package reader. an optional sidecar that's unreadable or has no usable
            // humanoid table must not block the model import
            using var stream = File.OpenRead(path);
            if (stream.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Humanoid metadata exceeds the 4 MB limit.");
            using var reader = new StreamReader(stream);
            var map = UnityModelMeta.Parse(reader.ReadToEnd()).HumanoidMap();
            return map.Count > 0 ? map : null;
        }
        catch (Exception ex)
        {
            Logger.Warn($"ModelImporter: could not read humanoid metadata from '{Path.GetFileName(path)}': {ex.Message}");
            return null;
        }
    }

    // skeleton from the union of mesh bone names plus avatar rig + full-body IK if it reads as a biped
    // ALL data-model writes, world thread only inside OnWorldAsync. null when the model has no bones -xlinka
    internal static SkeletonBuilder? BuildSkeletonAndRig(List<string> boneNames, Slot modelSlot,
        Dictionary<string, Slot> nameToSlot, ModelImportSettings settings, ModelImportResult result,
        IReadOnlyDictionary<BodyNode, string>? humanBones)
    {
        SkeletonBuilder? skelBuilder = null;
        if (boneNames.Count > 0)
        {
            skelBuilder = modelSlot.AttachComponent<SkeletonBuilder>();
            var boneSlots = new HashSet<Slot>();
            foreach (var bn in boneNames)
            {
                if (!nameToSlot.TryGetValue(bn, out var bslot)) continue;
                var p = bslot.LocalPosition.Value;
                var rq = bslot.LocalRotation.Value;
                var sc = bslot.LocalScale.Value;
                var rest = float4x4.Translate(p) * float4x4.Rotate(rq) * float4x4.Scale(sc);
                skelBuilder.AddBone(bn, bslot, rest);
                boneSlots.Add(bslot);
            }
            Slot? rootBoneSlot = FindTopmostBoneSlot(boneSlots, modelSlot);
            if (rootBoneSlot != null) skelBuilder.RootBone.Target = rootBoneSlot;
            skelBuilder.IsBuilt.Value = true;
            result.Skeleton = skelBuilder;
        }

        if (settings.SetupIK && skelBuilder != null && skelBuilder.IsBuilt.Value)
        {
            var rig = modelSlot.GetComponent<HumanoidRig>() ?? modelSlot.AttachComponent<HumanoidRig>();
            if (!(humanBones is { Count: > 0 } && rig.PopulateFromHumanMap(skelBuilder, humanBones, nameToSlot)))
            {
                rig.PopulateFromSkeleton(skelBuilder);
                // the skeleton is only the bones some mesh weights so a bare hips or spine is missing from it,
                // read the whole model before giving up on the rig. a model that fails both keeps the skin's map
                if (!rig.IsHumanoid)
                {
                    rig.Bones.Clear();
                    rig.PopulateFromHierarchy(modelSlot);
                    if (rig.IsHumanoid)
                    {
                        Logger.Log("ModelImporter(Phos): the skinned bones make no body; rigged from the model's whole hierarchy");
                    }
                    else
                    {
                        rig.Bones.Clear();
                        rig.PopulateFromSkeleton(skelBuilder);
                    }
                }
            }
            // T-pose before IK captures the rest pose or an A-pose model binds crooked as fuck. BindInTPose defaults off
            if (settings.BindInTPose)
                rig.MakeTPose();

            // aim the avatar root frame at the bodys front before references bake. equip resets the root to identity
            // so a +Z-authored model would wear backward and walk bloody tail-first
            // frame only, world-invariant, nothing visibly turns at import -xlinka
            AvatarCalibration.AlignAvatarFacing(modelSlot, rig);

            rig.GuessForwardFlipped();

            // four-legged rigs get a different solver, decided before the biped branch because the two must never
            // both be attached
            // null for non-quadrupeds, then the biped path below runs -xlinka
            var quadrupedIk = Components.Avatar.QuadrupedIK.TryAttachFor(modelSlot, skelBuilder, rig);
            if (quadrupedIk != null)
            {
                if (modelSlot.GetComponent<AvatarForm>() == null)
                    modelSlot.AttachComponent<AvatarForm>();
                AvatarCalibration.EnsureHeadViewOverride(modelSlot, rig);
            }
            else if (rig.IsHumanoid)
            {
                if (modelSlot.GetComponent<AvatarForm>() == null)
                    modelSlot.AttachComponent<AvatarForm>();
                AvatarCalibration.EnsureHeadViewOverride(modelSlot, rig);
                var avatarIk = modelSlot.GetComponent<AvatarIK>() ?? modelSlot.AttachComponent<AvatarIK>();
                avatarIk.Skeleton.Target = skelBuilder;
                avatarIk.Rig.Target = rig;
                bool hasFeet = rig.TryGetBone(BodyNode.LeftFoot) != null && rig.TryGetBone(BodyNode.RightFoot) != null;
                bool hasPelvis = rig.TryGetBone(BodyNode.Hips) != null;
                AvatarCalibration.AutoPlaceReferences(modelSlot, rig, hasFeet, hasPelvis);

                if (settings.Rescale)
                {
                    avatarIk.AvatarHeight.Value = settings.TargetHeight;
                }
                else
                {
                    var headBone = rig.TryGetBone(BodyNode.Head);
                    if (headBone != null)
                    {
                        float top = headBone.GlobalPosition.y;
                        float bottom;
                        var lf = rig.TryGetBone(BodyNode.LeftFoot);
                        var rf = rig.TryGetBone(BodyNode.RightFoot);
                        if (lf != null && rf != null)
                            bottom = System.Math.Min(lf.GlobalPosition.y, rf.GlobalPosition.y);
                        else if (hasPelvis)
                        {
                            var h = rig.TryGetBone(BodyNode.Hips);
                            bottom = h.GlobalPosition.y - System.Math.Abs(top - h.GlobalPosition.y);
                        }
                        else bottom = top - 1.7f;
                        float measured = (top - bottom) * 1.08f; // head crown + soles past the bones
                        if (measured > 0.3f && measured < 3.0f)
                            avatarIk.AvatarHeight.Value = measured;
                    }
                }

                // body colliders, head sphere + limb capsules, for grab/interaction hitboxes on a worn avatar. the IK
                // foot raycast already skips the users own colliders
                avatarIk.GenerateBodyColliders();

                // no skeleton overlay on import, a cage of balls and shafts gets in the way of looking at the model
                // and dragging studio markers onto it -xlinka
                Logger.Debug($"ModelImporter(Phos): rigged biped avatar ({rig.Bones.Count} bones)");
            }
            else
            {
                Logger.Log("ModelImporter(Phos): skeleton is not a biped - skipping IK rig.");
                result.RigReport = RigReport.Describe(rig, skelBuilder, modelSlot.SlotName.Value);
            }
        }
        if (skelBuilder != null && (settings.GenerateColliders || settings.IsAvatarImport)
            && modelSlot.GetComponentInChildren<Collider>() == null)
        {
            var bones = new List<Slot>();
            foreach (var bone in skelBuilder.BoneSlots)
            {
                if (bone != null)
                    bones.Add(bone);
            }
            int made = BoneColliders.Build(bones);
            Logger.Debug($"ModelImporter(Phos): {made} bone colliders");
        }
        return skelBuilder;
    }

    private static float3 ReportSpot(World world, Slot modelSlot)
    {
        float3 at = modelSlot.GlobalPosition;
        float3 toUser = (world.LocalUser?.Root?.HeadSlot?.GlobalPosition ?? at + float3.Forward) - at;
        toUser.y = 0f;
        toUser = toUser.LengthSquared > 1e-6f ? toUser.Normalized : float3.Forward;
        return at + float3.Cross(float3.Up, toUser) * 0.8f + toUser * 0.3f + float3.Up * 1.2f;
    }

    private static Slot? FindTopmostBoneSlot(HashSet<Slot> boneSlots, Slot modelSlot)
    {
        Slot? best = null;
        int bestDepth = int.MaxValue;
        foreach (var bone in boneSlots)
        {
            if (bone == null || bone.IsDestroyed)
                continue;

            bool hasBoneAncestor = false;
            int depth = 0;
            for (var p = bone.Parent; p != null && p != modelSlot; p = p.Parent)
            {
                depth++;
                if (boneSlots.Contains(p))
                {
                    hasBoneAncestor = true;
                    break;
                }
            }

            if (!hasBoneAncestor && depth < bestDepth)
            {
                best = bone;
                bestDepth = depth;
            }
        }
        return best;
    }

    // metres per unit as the file states it, null if unstated
    // FBX factor is bloody centimetres, Assimp passes it as scene metadata with geometry left in file units
    private static float? FileUnitScale(Assimp.Scene scene)
    {
        try
        {
            if (scene.Metadata != null && scene.Metadata.TryGetValue("UnitScaleFactor", out var entry) && entry.Data != null)
            {
                double factor = Convert.ToDouble(entry.Data, System.Globalization.CultureInfo.InvariantCulture);
                if (factor > 0 && double.IsFinite(factor))
                    return (float)(factor * 0.01);
            }
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException)
        {
        }
        return null;
    }

    private static void ApplyModelTransform(IReadOnlyList<(List<float3> Points, Slot Slot)> measured, Slot modelSlot, ModelImportSettings settings, float baseScale)
    {
        var toModel = float4x4.TRS(modelSlot.GlobalPosition, modelSlot.GlobalRotation, modelSlot.GlobalScale).Inverse;

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        bool any = false;
        foreach (var (points, slot) in measured)
        {
            if (slot == null || slot.IsDestroyed)
                continue;
            var place = toModel * float4x4.TRS(slot.GlobalPosition, slot.GlobalRotation, slot.GlobalScale);
            for (int i = 0; i < points.Count; i++)
            {
                var p = place.MultiplyPoint(points[i]);
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
                if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
                any = true;
            }
        }
        if (!any) return;
        float height = maxY - minY;
        float scale = (settings.Rescale && height > 0.001f) ? settings.TargetHeight / height : baseScale;
        modelSlot.LocalScale.Value = new float3(scale, scale, scale);
        if (settings.Center)
        {
            float cx = (minX + maxX) * 0.5f, cz = (minZ + maxZ) * 0.5f;
            modelSlot.LocalPosition.Value = new float3(-cx * scale, -minY * scale, -cz * scale);
        }
    }

    private sealed class NodeData
    {
        public string Name = string.Empty;
        public bool HasTransform;
        public float3 Position;
        public floatQ Rotation = floatQ.Identity;
        public float3 Scale = float3.One;
        public int[]? MeshIndices;
        public int[]? Units;
        public List<NodeData>? Children;
    }

    private static NodeData? CaptureNode(Assimp.Node node)
    {
        if (node == null) return null;

        var data = new NodeData { Name = node.Name ?? string.Empty };
        // transpose, AssimpNetter leaves translation in M14/M24/M34 and Decompose reads M41/M42/M43 and collapses the
        // rest
        // piss easy to break, must match MeshDecoder.ToFloat4x4 or rest and bind poses wont cancel -xlinka
        if (System.Numerics.Matrix4x4.Decompose(System.Numerics.Matrix4x4.Transpose(node.Transform), out var scale, out var rot, out var trans))
        {
            data.HasTransform = true;
            data.Position = new float3(trans.X, trans.Y, trans.Z);
            data.Rotation = new floatQ(rot.X, rot.Y, rot.Z, rot.W);
            data.Scale = new float3(scale.X, scale.Y, scale.Z);
        }
        if (node.HasMeshes) data.MeshIndices = node.MeshIndices.ToArray();

        if (node.ChildCount > 0)
        {
            data.Children = new List<NodeData>(node.ChildCount);
            foreach (var child in node.Children)
            {
                var captured = CaptureNode(child);
                if (captured != null) data.Children.Add(captured);
            }
        }
        return data;
    }

    private static Slot? BuildNodeSlots(NodeData? node, Slot parentSlot,
        Dictionary<string, Slot> nameToSlot, List<(int[], Slot)> meshNodeSlots, Dictionary<NodeData, Slot>? nodeSlots = null)
    {
        if (node == null) return null;

        var slot = parentSlot.AddSlot(string.IsNullOrEmpty(node.Name) ? "Node" : node.Name);
        nodeSlots?.Add(node, slot);
        if (node.HasTransform)
        {
            slot.LocalPosition.Value = node.Position;
            slot.LocalRotation.Value = node.Rotation;
            slot.LocalScale.Value = node.Scale;
        }
        if (!string.IsNullOrEmpty(node.Name) && !nameToSlot.ContainsKey(node.Name))
            nameToSlot[node.Name] = slot;

        if (node.Units != null) meshNodeSlots.Add((node.Units, slot));

        if (node.Children != null)
        {
            for (int i = 0; i < node.Children.Count; i++)
                BuildNodeSlots(node.Children[i], slot, nameToSlot, meshNodeSlots, nodeSlots);
        }
        return slot;
    }

    // node meshes as units, shared between nodes naming the same parts so instanced geometry bakes once -xlinka
    private static void GroupNodes(NodeData? node, MeshGrouping.Part[] parts, List<MeshGrouping.Unit> units,
        Dictionary<string, int> unitByKey, ISet<int> noTriangles, Func<int, long> exactBlend)
    {
        if (node == null) return;

        if (node.MeshIndices != null)
        {
            var nodeUnits = MeshGrouping.ForNode(node.MeshIndices, parts, exactBlend, noTriangles);
            if (nodeUnits.Count > 0)
            {
                node.Units = new int[nodeUnits.Count];
                for (int i = 0; i < nodeUnits.Count; i++)
                {
                    string key = nodeUnits[i].Key;
                    if (!unitByKey.TryGetValue(key, out int index))
                    {
                        index = units.Count;
                        units.Add(nodeUnits[i]);
                        unitByKey[key] = index;
                    }
                    node.Units[i] = index;
                }
            }
        }

        if (node.Children != null)
        {
            for (int i = 0; i < node.Children.Count; i++)
                GroupNodes(node.Children[i], parts, units, unitByKey, noTriangles, exactBlend);
        }
    }

    // resolve file IO off-thread before BuildMaterialSync touches the world - xlinka
    private sealed class ResolvedMaterial
    {
        public colorHDR AlbedoColor = new colorHDR(1f, 1f, 1f, 1f);
        public bool HasAlbedoColor;
        public colorHDR EmissiveColor = new colorHDR(0f, 0f, 0f, 1f);
        public bool HasEmissiveColor;
        public Uri? AlbedoUri;
        public Uri? NormalUri;
        public Uri? EmissiveUri;
        public Uri? MetallicUri;
        public Uri? OcclusionUri;
        public bool VertexColored;
    }

    // texture slots named by the scene's USED materials, same slots ResolveMaterialAsync looks for, so the progress
    // N-of-M matches the real work
    private static int CountTextureSlots(Assimp.Scene scene)
    {
        var seen = new HashSet<int>();
        int total = 0;
        foreach (var amesh in scene.Meshes)
        {
            if (amesh == null || !seen.Add(amesh.MaterialIndex)) continue;
            if (amesh.MaterialIndex < 0 || amesh.MaterialIndex >= scene.MaterialCount) continue;
            var amat = scene.Materials[amesh.MaterialIndex];
            if (amat == null) continue;
            if (amat.HasTextureDiffuse || HasTexture(amat, Assimp.TextureType.BaseColor)) total++;
            if (HasTexture(amat, Assimp.TextureType.Normals)) total++;
            if (HasTexture(amat, Assimp.TextureType.Emissive)) total++;
            if (HasTexture(amat, Assimp.TextureType.Metalness) || HasTexture(amat, Assimp.TextureType.Roughness)) total++;
            if (HasTexture(amat, Assimp.TextureType.AmbientOcclusion) || HasTexture(amat, Assimp.TextureType.Lightmap)) total++;
        }
        return total;
    }

    private static bool HasTexture(Assimp.Material amat, Assimp.TextureType type)
        => amat.GetMaterialTextureCount(type) > 0;

    private static int CountResolvedTextures(ResolvedMaterial? rm)
    {
        if (rm == null) return 0;
        int n = 0;
        if (rm.AlbedoUri != null) n++;
        if (rm.NormalUri != null) n++;
        if (rm.EmissiveUri != null) n++;
        if (rm.MetallicUri != null) n++;
        if (rm.OcclusionUri != null) n++;
        return n;
    }

    private static async Task<ResolvedMaterial?> ResolveMaterialAsync(Assimp.Scene scene, int materialIndex, string modelDir, LocalDB? localDB)
    {
        if (materialIndex < 0 || materialIndex >= scene.MaterialCount)
            return null;
        var amat = scene.Materials[materialIndex];
        var rm = new ResolvedMaterial();

        if (amat.HasColorDiffuse)
        {
            var c = amat.ColorDiffuse; // System.Numerics.Vector4 (rgba)
            rm.AlbedoColor = new colorHDR(c.X, c.Y, c.Z, c.W);
            rm.HasAlbedoColor = true;
        }
        if (amat.HasColorEmissive)
        {
            var e = amat.ColorEmissive;
            rm.EmissiveColor = new colorHDR(e.X, e.Y, e.Z, e.W);
            rm.HasEmissiveColor = true;
        }

        rm.AlbedoUri = await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.BaseColor, modelDir, localDB).ConfigureAwait(false)
                    ?? await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.Diffuse, modelDir, localDB).ConfigureAwait(false);
        rm.NormalUri = await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.Normals, modelDir, localDB).ConfigureAwait(false);
        rm.EmissiveUri = await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.Emissive, modelDir, localDB).ConfigureAwait(false);
        // glTF packs B=metallic, G=roughness and Assimp surfaces it as Metalness, DiffuseRoughness for the FBX split
        // assigned with no channel remap, repacking needs an image encoder we dont ship -xlinka
        rm.MetallicUri = await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.Metalness, modelDir, localDB).ConfigureAwait(false)
                      ?? await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.Roughness, modelDir, localDB).ConfigureAwait(false);
        rm.OcclusionUri = await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.AmbientOcclusion, modelDir, localDB).ConfigureAwait(false)
                       ?? await ResolveTextureUriAsync(scene, amat, Assimp.TextureType.Lightmap, modelDir, localDB).ConfigureAwait(false);
        return rm;
    }

    // world thread, call from inside OnWorldAsync. no IO or awaits, data-model writes only -xlinka
    private static MaterialProvider BuildMaterialSync(Slot matSlot, ResolvedMaterial rm, ModelImportSettings settings,
        ModelMaterialType type, AssetHome home)
    {
        // Assimp can hand back a bullshit slot, bogus metallic/occlusion maps show as soft blobs on the surface -xlinka
        Logger.Debug($"BuildMaterialSync[maps] on '{matSlot.Parent?.SlotName.Value}': type={type} albedo={rm.AlbedoUri} normal={rm.NormalUri != null} emissive={rm.EmissiveUri != null} metallic={rm.MetallicUri != null} occlusion={rm.OcclusionUri != null}");

        var cull = settings.MakeDualSided ? Culling.None : Culling.Back;
        bool noMips = settings.ForceNoMipMaps;

        if (type == ModelMaterialType.Unlit)
        {
            var unlit = matSlot.AttachComponent<UnlitMaterial>();
            unlit.Culling.Value = cull;
            if (rm.VertexColored)
                unlit.UseVertexColor.Value = true;
            if (settings.ImportAlbedoColor && rm.HasAlbedoColor)
                unlit.BaseColor.Value = rm.AlbedoColor;
            if (rm.AlbedoUri != null)
            {
                var tex = home.Texture(matSlot, rm.AlbedoUri, isNormal: false, noMips);
                unlit.BaseTexture.Target = tex;
                var ac = unlit.BaseColor.Value;
                if (ac.r <= 0.001f && ac.g <= 0.001f && ac.b <= 0.001f)
                    unlit.BaseColor.Value = new colorHDR(1f, 1f, 1f, ac.a <= 0.001f ? 1f : ac.a);
            }
            return unlit;
        }

        var pbs = matSlot.AttachComponent<LitMaterial>();
        pbs.Culling.Value = cull;

        if (settings.ImportAlbedoColor && rm.HasAlbedoColor) pbs.BaseColor.Value = rm.AlbedoColor;
        if (settings.ImportEmissive && rm.HasEmissiveColor) pbs.GlowColor.Value = rm.EmissiveColor;

        if (rm.AlbedoUri != null)
        {
            pbs.BaseTexture.Target = home.Texture(matSlot, rm.AlbedoUri, isNormal: false, noMips);
            // base-color FACTOR ~0 with a base-color TEXTURE is legal glTF somehow, but the shader does texture *
            // factor = black mesh. force the tint white -xlinka
            var ac = pbs.BaseColor.Value;
            if (ac.r <= 0.001f && ac.g <= 0.001f && ac.b <= 0.001f)
                pbs.BaseColor.Value = new colorHDR(1f, 1f, 1f, ac.a <= 0.001f ? 1f : ac.a);
        }

        if (rm.NormalUri != null)
            pbs.NormalTexture.Target = home.Texture(matSlot, rm.NormalUri, isNormal: true, noMips);

        if (settings.ImportEmissive && rm.EmissiveUri != null)
        {
            pbs.GlowTexture.Target = home.Texture(matSlot, rm.EmissiveUri, isNormal: false, noMips);
            // same bloody trap as albedo, emissive map with a ~0 factor multiplies to nothing, force white -xlinka
            var ec = pbs.GlowColor.Value;
            if (ec.r <= 0.001f && ec.g <= 0.001f && ec.b <= 0.001f)
                pbs.GlowColor.Value = new colorHDR(1f, 1f, 1f, 1f);
        }

        if (rm.MetallicUri != null)
            pbs.MetallicTexture.Target = home.Texture(matSlot, rm.MetallicUri, isNormal: false, noMips);

        if (rm.OcclusionUri != null)
            pbs.OcclusionTexture.Target = home.Texture(matSlot, rm.OcclusionUri, isNormal: false, noMips);

        if (rm.VertexColored && WithVertexColors(pbs, type) is { } colored)
            return colored;
        return ConvertMaterial(pbs, type);
    }

    private const float ImportOutlineMetres = 0.002f;

    private static MaterialProvider ConvertMaterial(LitMaterial pbs, ModelMaterialType type)
    {
        var slot = pbs.Slot;
        MaterialProvider? target = type switch
        {
            ModelMaterialType.Specular => slot.AttachComponent<LitSpecularMaterial>(),
            ModelMaterialType.DualSided => slot.AttachComponent<LitFrontBackMaterial>(),
            ModelMaterialType.Triplanar => slot.AttachComponent<LitTriplanarMaterial>(),
            ModelMaterialType.Toon or ModelMaterialType.ToonOutline => slot.AttachComponent<ToonExtendedMaterial>(),
            ModelMaterialType.Wireframe => slot.AttachComponent<UnlitWireframeMaterial>(),
            _ => null,
        };
        if (target == null)
            return pbs;

        MaterialConversion.CopyProperties(pbs, target);
        if (type == ModelMaterialType.ToonOutline && target is ToonExtendedMaterial toon)
        {
            toon.OutlineWidth.Value = ImportOutlineMetres;
            toon.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 1f);
        }
        pbs.Destroy();
        return target;
    }

    private readonly record struct SurfaceContext(Slot Model, Slot Node, int FirstIndex, Dictionary<int, string> MaterialNames);

    private static void AttachRenderer(Slot meshSlot, MeshGrouping.Kind kind, Uri meshUrl, int meshIndex,
        int[] materialIndices, Dictionary<int, ResolvedMaterial?> resolvedMaterials, ModelImportSettings settings,
        SkeletonBuilder? skelBuilder, ModelImportResult result, SurfaceContext surfaces, AssetHome home, ShapeFit? fit)
    {
        var provider = home.Mesh(meshSlot, meshUrl, meshIndex, meshSlot.SlotName.Value);

        home.BeginPart();
        var materials = new MaterialProvider?[materialIndices.Length];
        for (int k = 0; k < materialIndices.Length; k++)
        {
            if (settings.MaterialOverride != null)
            {
                surfaces.MaterialNames.TryGetValue(materialIndices[k], out var sourceName);
                var supplied = settings.MaterialOverride(new ModelMaterialRequest(
                    sourceName ?? "", surfaces.Model, surfaces.Node, meshSlot, surfaces.FirstIndex + k));
                if (supplied != null)
                {
                    materials[k] = supplied;
                    continue;
                }
            }
            resolvedMaterials.TryGetValue(materialIndices[k], out var rmat);
            surfaces.MaterialNames.TryGetValue(materialIndices[k], out var materialName);
            materials[k] = home.Material(meshSlot, materialIndices[k], rmat, materialName);
        }
        var firstMaterial = materials.Length > 0 ? materials[0] : null;

        if (kind != MeshGrouping.Kind.Plain)
        {
            var smr = meshSlot.AttachComponent<SkinnedMeshRenderer>();
            smr.MeshAsset.Target = provider;
            if (skelBuilder != null) smr.Skeleton.Target = skelBuilder;
            if (firstMaterial != null) smr.Material.Target = firstMaterial;
            if (materials.Length > 1)
            {
                foreach (var material in materials)
                    smr.Materials.Add(material!);
            }
            result.SkinnedMeshes.Add(smr);
            return;
        }

        var mr = meshSlot.AttachComponent<MeshRenderer>();
        mr.Mesh.Target = provider;
        if (materials.Length > 1)
        {
            foreach (var material in materials)
                mr.Materials.Add(material!);
        }
        else if (firstMaterial != null)
        {
            mr.Material.Target = firstMaterial;
        }

        // skinned meshes skipped, geometry deforms and a static collider wouldnt track it
        // solid to lasers, grabs, touches and physics objects, not characters. set CharacterSolid to block walking -xlinka
        if (settings.GenerateColliders)
        {
            if (settings.FitColliders && fit != null)
            {
                fit.Attach(meshSlot, provider, settings.SolidToPeople);
                return;
            }
            var collider = meshSlot.AttachComponent<MeshCollider>();
            collider.Mesh.Target = provider;
            collider.CharacterSolid.Value = settings.SolidToPeople;
        }
    }

    // the renderer keeps a material per surface first so the extras land past them, its hook chains them as passes
    private static void AddExtraMaterials(Slot meshSlot, IReadOnlyList<MaterialProvider>? extras)
    {
        if (extras == null || extras.Count == 0)
            return;
        if (meshSlot.GetComponent<SkinnedMeshRenderer>() is { } skinned)
        {
            if (skinned.Materials.Count == 0)
                skinned.Materials.Add(skinned.Material.Target!);
            foreach (var extra in extras)
                skinned.Materials.Add(extra);
        }
        else if (meshSlot.GetComponent<MeshRenderer>() is { } plain)
        {
            if (plain.Materials.Count == 0)
                plain.Materials.Add(plain.Material.Target!);
            foreach (var extra in extras)
                plain.Materials.Add(extra);
        }
    }

    private static async Task<Uri?> ResolveTextureUriAsync(Assimp.Scene scene, Assimp.Material amat, Assimp.TextureType type, string modelDir, LocalDB? localDB)
    {
        if (amat.GetMaterialTextureCount(type) == 0)
            return null;
        if (!amat.GetMaterialTexture(type, 0, out var slot) || string.IsNullOrEmpty(slot.FilePath))
            return null;
        string path = slot.FilePath;

        var embedded = scene.GetEmbeddedTexture(path);
        if (embedded != null)
        {
            try
            {
                byte[] bytes;
                string fmt;
                if (embedded.HasCompressedData && embedded.CompressedData is { Length: > 0 })
                {
                    // already an encoded image like png/jpg, save as is
                    bytes = embedded.CompressedData;
                    fmt = string.IsNullOrEmpty(embedded.CompressedFormatHint) ? "png" : embedded.CompressedFormatHint;
                }
                else if (embedded.HasNonCompressedData && embedded.NonCompressedData is { Length: > 0 } && embedded.Width > 0)
                {
                    // raw ARGB texels -> uncompressed 32-bit BMP, header + raw rows, no encoder lib needed and the
                    // loader reads it natively
                    // skip this and raw embedded textures silently fuck off and the mesh comes in untextured -xlinka
                    bytes = EncodeTexelsToBmp(embedded);
                    fmt = "bmp";
                    Logger.Debug($"ModelImporter: re-encoded uncompressed embedded texture '{path}' ({embedded.Width}x{embedded.Height}) to BMP.");
                }
                else
                {
                    Logger.Warn($"ModelImporter: embedded texture '{path}' has no usable data (compressed={embedded.HasCompressedData}, raw={embedded.HasNonCompressedData}); skipping.");
                    return null;
                }

                if (localDB != null)
                {
                    var uri = await localDB.SaveAssetAsync(bytes, fmt).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(uri)) return new Uri(await TextureStorage.ForTransferAsync(localDB, uri).ConfigureAwait(false));
                }
                string dir = Lumora.Core.Persistence.PathResolver.Resolve("tmp", "textures");
                Directory.CreateDirectory(dir);
                Persistence.LocalEncryption.WireSealedStorage();
                string tmp = Path.Combine(dir, Lumora.Nexus.Storage.SealedKeys.NameFor("tmptex", $"{(uint)path.GetHashCode():x8}.{fmt}"));
                if (!File.Exists(tmp))
                    Lumora.Nexus.Storage.SealedFile.WriteAllBytes(tmp, bytes);
                return new Uri(tmp);
            }
            catch (Exception ex)
            {
                Logger.Warn($"ModelImporter: failed to extract embedded texture '{path}': {ex.Message}");
                return null;
            }
        }

        string? full = ResolveExternalTexturePath(path, modelDir);
        if (full == null)
        {
            Logger.Warn($"ModelImporter: texture '{path}' not found beside the model; surface will be untextured.");
            return null;
        }
        if (localDB != null)
        {
            var uri = await localDB.ImportLocalAssetAsync(full, LocalDB.ImportLocation.Copy).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(uri)) return new Uri(await TextureStorage.ForTransferAsync(localDB, uri).ConfigureAwait(false));
        }
        return new Uri(full);
    }

    private static readonly string[] TextureSubfolders =
    {
        "Textures", "textures", "Texture", "tex", "Materials", "materials", "maps", "images",
    };

    private static string? ResolveExternalTexturePath(string path, string modelDir)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        if (string.IsNullOrEmpty(modelDir) || !Directory.Exists(modelDir))
            return null;

        // as written, only while inside the models folder. absolute or ".." paths use the name alone, below
        // textures get copied into the world for all users so a model must not be able to share any picture on this disk -xlinka
        string normalized = path.Replace('\\', '/');
        bool staysInside = !Path.IsPathRooted(path) && !normalized.Contains(':')
            && Array.IndexOf(normalized.Split('/'), "..") < 0;
        if (staysInside)
        {
            string asGiven = Path.Combine(modelDir, path);
            if (File.Exists(asGiven))
                return asGiven;
        }

        var parts = Array.FindAll(normalized.Split('/', StringSplitOptions.RemoveEmptyEntries),
            p => p != "." && p != ".." && !p.Contains(':'));
        for (int start = parts.Length - 1; start >= 0 && parts.Length - start <= 3; start--)
        {
            string tail = string.Join(Path.DirectorySeparatorChar, parts, start, parts.Length - start);
            string candidate = Path.Combine(modelDir, tail);
            if (File.Exists(candidate))
                return candidate;
        }

        if (parts.Length == 0)
            return null;
        string file = parts[^1];
        foreach (var folder in TextureSubfolders)
        {
            string candidate = Path.Combine(modelDir, folder, file);
            if (File.Exists(candidate))
                return candidate;
        }

        // depth-limited never recursive, a model at a drive root walks the whole fucking drive, 34 s per missing
        // texture
        // two levels covers every real layout, beside the model or one folder down -xlinka
        string? found = FindAtDepth(modelDir, file, 2);
        if (found != null)
            return found;

        // one level up too, for the exporter "Model/" + "Textures/" sibling layout. only the parent's texture folders
        // by name, never its whole tree
        var parent = Directory.GetParent(modelDir)?.FullName;
        if (parent == null)
            return null;
        foreach (var folder in TextureSubfolders)
        {
            var sibling = Path.Combine(parent, folder);
            if (Directory.Exists(sibling) && FindAtDepth(sibling, file, 1) is { } hit)
                return hit;
        }
        return null;
    }

    private static string? FindAtDepth(string root, string file, int depth)
    {
        try
        {
            string direct = Path.Combine(root, file);
            if (File.Exists(direct))
                return direct;

            if (depth <= 0)
                return null;

            int scanned = 0;
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                // bounded on DIRECTORIES, that's what actually costs
                if (++scanned > 32)
                    break;
                var hit = FindAtDepth(dir, file, depth - 1);
                if (hit != null)
                    return hit;
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"ModelImporter: texture search under '{root}' failed: {ex.Message}");
        }

        return null;
    }

    // Assimp raw ARGB texels -> uncompressed 32-bit BMP, BGRA, bottom-up rows
    // 54-byte header + raw rows, 4-byte aligned so no row padding. for embedded textures that arrive as raw pixels -xlinka
    private static byte[] EncodeTexelsToBmp(Assimp.EmbeddedTexture tex)
    {
        int w = tex.Width;
        int h = tex.Height;
        var texels = tex.NonCompressedData;
        const int headerSize = 54;             // 14 (file) + 40 (info)
        int pixelBytes = checked(w * h * 4);
        int fileSize = headerSize + pixelBytes;

        var buf = new byte[fileSize];
        // BITMAPFILEHEADER
        buf[0] = (byte)'B'; buf[1] = (byte)'M';
        WriteInt32LE(buf, 2, fileSize);
        WriteInt32LE(buf, 10, headerSize);     // pixel data offset
        // BITMAPINFOHEADER
        WriteInt32LE(buf, 14, 40);             // header size
        WriteInt32LE(buf, 18, w);
        WriteInt32LE(buf, 22, h);              // positive => bottom-up rows
        buf[26] = 1; buf[27] = 0;              // planes = 1
        buf[28] = 32; buf[29] = 0;             // 32 bpp
        // compression BI_RGB (0), sizes/resolutions left zero are valid for BI_RGB

        int dst = headerSize;
        // BMP rows are bottom-up, last source row first
        for (int y = h - 1; y >= 0; y--)
        {
            int rowStart = y * w;
            for (int x = 0; x < w; x++)
            {
                var t = texels[rowStart + x];
                buf[dst++] = t.B;
                buf[dst++] = t.G;
                buf[dst++] = t.R;
                buf[dst++] = t.A;
            }
        }
        return buf;
    }

    private static void WriteInt32LE(byte[] buf, int offset, int value)
    {
        buf[offset] = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        buf[offset + 2] = (byte)((value >> 16) & 0xFF);
        buf[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
