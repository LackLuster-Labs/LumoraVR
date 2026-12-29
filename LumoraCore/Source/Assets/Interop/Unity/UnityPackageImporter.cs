// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Import;
using Lumora.Core.Input;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop.Unity;

public sealed class UnityPackageReport : IDisposable
{
    public UnityPackageArchive Archive = null!;
    public List<UnityImportCandidate> Candidates = new();
    public List<string> Notes = new();
    public int Materials, Textures, Shaders, Models, AnimationClips, AnimatorControllers, Scripts;
    public int Animations => AnimationClips + AnimatorControllers;

    public void Dispose() => Archive?.Dispose();
}

public sealed class UnityImportResult
{
    public bool Succeeded;
    public string? FailureReason;
    public Slot? Root;
    public int SurfacesMatched, SurfacesUnmatched;
    // material slots past a renderer's last surface, each drawn as another pass over it
    public int ExtraPasses;
    public int TexturesImported;
    public int CubemapsImported;
    public bool VisemesMapped;
    public int Chains, ChainsSkipped, Colliders;
    public int Links, LinksSkipped;
    public int LinkBonesMatched, LinkBonesMerged, LinkBonesKept;
    public readonly List<string> LinkWarnings = new();
    public int Toggles, Gestures, Constraints, Animations, AnimationControllers, Contacts;
    // chain solvers and joint limits a creature rig came with
    public int BodySolvers;
    public int Sliders;
    public int Pads;
    // extra model files placed inside the avatar, outfits, eye meshes, props
    public int Models;
    // meshes built for project-added objects, built-in shapes and mesh assets
    public int AddedMeshes;
    internal readonly Dictionary<Slot, List<Component>> Scripts = new();
    public readonly Dictionary<UnityShaderFamily, int> MaterialsByFamily = new();
    public readonly List<string> Notes = new();
    public int MaterialsConverted => MaterialsByFamily.Values.Sum();
}

public static class UnityPackageImporter
{
    internal static readonly HashSet<string> ReadableImages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".webp", ".tif", ".tiff", ".psd", ".gif", ".dds", ".exr", ".hdr",
    };

    public static UnityPackageReport Read(string packagePath, CancellationToken cancel = default)
    {
        var archive = UnityPackageArchive.Extract(packagePath, PathResolver.TempPath, cancel);
        var report = new UnityPackageReport { Archive = archive };
        report.Candidates = UnityCandidateFinder.Find(archive, report.Notes);
        report.Notes = report.Notes.Distinct().ToList();
        foreach (var asset in archive.ByGuid.Values)
        {
            switch (asset.Extension)
            {
                case ".mat": report.Materials++; break;
                case ".shader": report.Shaders++; break;
                case ".anim": report.AnimationClips++; break;
                case ".controller": case ".overridecontroller": report.AnimatorControllers++; break;
                case ".cs": report.Scripts++; break;
                case ".fbx": case ".obj": case ".dae": case ".blend": report.Models++; break;
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".psd":
                case ".tif":
                case ".tiff":
                case ".exr":
                case ".bmp":
                case ".gif":
                case ".dds":
                case ".hdr":
                case ".webp": report.Textures++; break;
                // a build tool's bake keeps its materials, clips and controllers inside asset files
                case ".asset":
                    report.Materials += archive.ObjectCount(asset, 21);
                    report.AnimationClips += archive.ObjectCount(asset, 74);
                    report.AnimatorControllers += archive.ObjectCount(asset, 91) + archive.ObjectCount(asset, 221);
                    break;
            }
        }
        return report;
    }

    public static async Task<UnityImportResult> ImportAsync(UnityPackageReport report, UnityImportCandidate candidate, Slot target, bool asAvatar, int maxTextureSize = -1)
    {
        var result = new UnityImportResult();
        var archive = report.Archive;
        // clothing going on an avatar is no avatar and no prop: no grab handle or colliders of its own, it becomes part of that avatar
        bool wear = !asAvatar && candidate.WearOn != null;
        if (!candidate.IsPrepared)
            await Task.Run(() => candidate.Prepare(archive)).ConfigureAwait(false);
        result.Notes.AddRange(candidate.Notes);
        var model = candidate.Model;
        if (model.File == null || !File.Exists(model.File))
        {
            result.FailureReason = $"{model.Path} is not in the package.";
            return result;
        }
        if (!candidate.OwnObjects && !ModelImporter.IsSupportedFormat(model.File))
        {
            result.FailureReason = $"{Path.GetExtension(model.File)} models cannot be imported.";
            return result;
        }

        var meta = candidate.OwnObjects ? candidate.AvatarTable ?? new UnityModelMeta() : UnityModelMeta.Parse(model.Meta);
        var localDB = Engine.Current?.LocalDB;
        // menu first, materials its switches put on have to be converted with the rest
        UnityVrcPlan? vrc = null;
        if (asAvatar && candidate.Descriptor != null)
        {
            try
            {
                var contactParameters = UnityAvatarBuilder.ContactParameters(candidate);
                vrc = await Task.Run(() => UnityVrcPlan.Build(archive, candidate.Descriptor, contactParameters, UnityFullController.Merges(archive, candidate))).ConfigureAwait(false);
                if (vrc != null)
                    candidate.SwappedMaterials.UnionWith(vrc.MaterialGuids);
                if (candidate.Descriptor["expressionParameters"]?.Ref.Guid is { Length: > 0 } listGuid
                    && UnityExpressionParameters.Parse(archive.ObjectText(listGuid)) is { } listed)
                    foreach (var (name, kept, other) in listed.Repeats)
                        result.Notes.Add(UnityImportLocale.ParameterTwice(name, kept.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                            other.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Resolve());
            }
            catch (Exception ex)
            {
                result.Notes.Add("The avatar's menu could not be read: " + ex.Message);
            }
        }
        Uri? animatorUri = null;
        async Task<Uri> StoreAnimator(UnityAnimatorProgram animation)
        {
            var bytes = await Task.Run(animation.ToBytes).ConfigureAwait(false);
            if (localDB != null) return new Uri(await localDB.SaveAssetAsync(bytes, ".luanim").ConfigureAwait(false));
            string path = Path.Combine(PathResolver.TempPath, "animator-" + Guid.NewGuid().ToString("N") + ".luanim");
            await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
            return new Uri(path);
        }
        if (vrc?.Program is { } program)
        {
            try
            {
                animatorUri = await StoreAnimator(program).ConfigureAwait(false);
            }
            catch (Exception ex) { result.Notes.Add("Animator could not be stored; using converted poses: " + ex.Message); }
        }
        if (vrc != null)
            foreach (var body in vrc.BodyPrograms)
            {
                if (body.Type != 0 || body.Program.Clips.Count == 0)
                {
                    result.Notes.Add(body.Program.Clips.Count == 0
                        ? $"{body.Name}: its motion clips are absent from this package; keeping procedural motion."
                        : $"{body.Name}: this playable layer type is not supported yet; keeping procedural motion.");
                    continue;
                }
                try { body.AssetUri = await StoreAnimator(body.Program).ConfigureAwait(false); }
                catch (Exception ex) { result.Notes.Add($"{body.Name}: could not store body animation: {ex.Message}"); }
            }
        var models = new List<(UnityPackageAsset Model, UnityModelMeta Meta)>();
        if (!candidate.OwnObjects)
            models.Add((model, meta));
        foreach (var part in candidate.Parts)
            models.Add((part.Model, part.Meta));
        await UnityAvatarBuilder.StoreAudioAsync(archive, candidate, localDB).ConfigureAwait(false);
        var plan = await Task.Run(() => PlanMaterialsAsync(archive, candidate, models, localDB, result)).ConfigureAwait(false);
        var addedMeshes = await Task.Run(() => UnityAddedMeshes.BakeAsync(archive, candidate, localDB, result.Notes)).ConfigureAwait(false);
        var clips = new Dictionary<string, UnityAnimationClip?>(StringComparer.OrdinalIgnoreCase);
        UnityAnimationClip? ClipFor(string guid)
        {
            if (!clips.TryGetValue(guid, out var clip))
                clips[guid] = clip = UnityAnimationClip.Parse(archive.ObjectText(guid));
            return clip;
        }

        var built = new Dictionary<string, MaterialProvider>(StringComparer.OrdinalIgnoreCase);
        var matcher = new SurfaceMatcher(candidate.MaterialsById, candidate.MaterialsByName, candidate.ActiveById, candidate.EnabledById,
            candidate.ActiveByName, meta, plan, result, built)
        { KeptPaths = candidate.UnpackedPaths, KeptMeshes = candidate.UnpackedMeshes };
        Slot? nodeRoot = null;
        var settings = new ModelImportSettings
        {
            IsAvatarImport = asAvatar,
            SetupIK = asAvatar,
            // imports are grabbable whole, so something with no collider gets one to grab by. avatars keep the ones
            // they came with
            // scenery that should stay put comes in as a world
            Grabbable = !wear,
            GenerateColliders = !asAvatar && !wear,
            ImportAnimations = !asAvatar && !wear,
            ImportBones = true,
            Rescale = false,
            // size as shown in the project, the files unit when "Convert Units" was on, times the models scale factor
            UseFileUnits = meta.UseFileScale,
            Scale = meta.GlobalScale,
            // not centred on its meshes, an avatars root is its floor and body centre, and what the project hung off
            // the model like colliders, contacts or a floor plane is placed against that root
            // centring would lift the whole bloody model, floor plane and all, by any mesh hanging below the feet in
            // the bind pose
            Center = false,
            HumanBones = asAvatar && meta.HumanBones.Count > 0 ? meta.HumanoidMap() : null,
            MaterialOverride = matcher.Resolve,
            ExtraMaterials = matcher.Extras,
            BeforeRig = done => UnityAvatarBuilder.PoseNodes(candidate, done.RootSlot!, done.NodeRoot, meta),
            AfterBuild = done =>
            {
                result.Root = done.RootSlot;
                nodeRoot = done.NodeRoot;
                foreach (var bone in done.AmbiguousBones)
                    result.LinkWarnings.Add(UnityImportLocale.SkinBindingAmbiguous(candidate.ModelName, bone).Resolve());
                matcher.ApplyStates(done.NodeRoot);
            },
        };

        try
        {
            var handler = ImportHandlers.Model;
            if (candidate.OwnObjects)
                await OnWorld(target.World, () => result.Root = OwnRoot(candidate, target, grabbable: !wear)).ConfigureAwait(false);
            else if (handler != null)
                await handler.ImportAsync(target, model.File, new ModelImportRequest { Settings = settings }).ConfigureAwait(false);
            else
            {
                var imported = await ModelImporter.ImportModelAsync(model.File, target, settings, localDB).ConfigureAwait(false);
                if (!imported.Success)
                    result.FailureReason = imported.ErrorMessage;
            }
            if (result.Root is { IsDestroyed: false } root && result.FailureReason == null)
            {
                await AssembleAsync(candidate, root, nodeRoot, meta, plan, built, matcher, result, asAvatar, vrc, ClipFor, localDB, animatorUri, addedMeshes).ConfigureAwait(false);
                if (asAvatar)
                    await OnWorld(target.World, () => NoteHandPosers(root, result.Notes)).ConfigureAwait(false);
                await TextureSourceResizer.ResizeImportedAsync(root, maxTextureSize, result.Notes.Add).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            result.FailureReason = ex.Message;
            Logger.Warn($"UnityPackage: '{candidate.Name}' failed: {ex}");
        }
        NoteBinaryAssets(archive, result.Notes);
        if (result.Root == null && result.FailureReason == null)
            result.FailureReason = "The model did not import.";
        result.Succeeded = result.FailureReason == null;
        Logger.Log($"UnityPackage: '{candidate.Name}' from {Path.GetFileName(archive.SourcePath)}: {(result.Succeeded ? "imported" : "failed: " + result.FailureReason)}; "
            + $"{result.SurfacesMatched} surfaces given their Unity materials, {result.SurfacesUnmatched} left with the model's own; "
            + string.Join(", ", result.MaterialsByFamily.Select(f => $"{f.Value} {f.Key}")));
        return result;
    }

    // first in the list, the panel shows only the first few notes - xlinka
    internal static void NoteHandPosers(Slot root, List<string> notes)
    {
        var rig = OwnParts.Component<Lumora.Core.Components.Avatar.HumanoidRig>(root);
        if (rig == null || !rig.IsHumanoid || Lumora.Core.Components.Avatar.QuadrupedIK.ActiveOn(root) is { WearsHands: false })
            return;
        int at = 0;
        foreach (var side in new[] { Chirality.Left, Chirality.Right })
        {
            var hand = rig.TryGetBone(side.HandNode());
            if (hand == null || hand.IsDestroyed || rig.HasMinimalHand(side))
                continue;
            notes.Insert(at++, UnityImportLocale.NoHandPoser(side == Chirality.Left, rig.PosableFingerCount(side), hand.SlotName.Value ?? "").Resolve());
        }
    }

    internal static void NoteBinaryAssets(UnityPackageArchive archive, List<string> notes)
    {
        foreach (var path in archive.BinaryAssets)
        {
            var note = UnityImportLocale.BinaryAsset(path).Resolve();
            if (!notes.Contains(note))
                notes.Add(note);
        }
    }

    // no model file makes the root, so this is the slot everything hangs from, grabbable whole like any import
    private static Slot OwnRoot(UnityImportCandidate candidate, Slot target, bool grabbable)
    {
        if (grabbable)
        {
            var grab = target.GetComponent<Grabbable>() ?? target.AttachComponent<Grabbable>();
            grab.Scalable.Value = true;
            if (target.GetComponent<ObjectRoot>() == null)
                target.AttachComponent<ObjectRoot>();
        }
        return target.AddSlot(string.IsNullOrEmpty(candidate.Name) ? "Object" : candidate.Name);
    }

    // after the body, other placed models go in at their placements, project-added objects get created, then the
    // avatar setup goes on over all of it
    // root scale goes on last so every length worked out above is in the models own units
    private static async Task AssembleAsync(UnityImportCandidate candidate, Slot root, Slot? nodeRoot, UnityModelMeta meta, MaterialPlan plan,
        Dictionary<string, MaterialProvider> built, SurfaceMatcher matcher, UnityImportResult result, bool asAvatar, UnityVrcPlan? vrc,
        Func<string, UnityAnimationClip?> clipFor, LocalDB? localDB, Uri? animatorUri, Dictionary<UnityMeshRef, Uri> addedMeshes)
    {
        var world = root.World;
        UnityAvatarBuilder.Assembly assembly = null!;
        await OnWorld(world, () => assembly = UnityAvatarBuilder.Assemble(candidate, root, nodeRoot, meta)).ConfigureAwait(false);

        var noNames = new Dictionary<string, List<string?>>(StringComparer.Ordinal);
        var noSwitches = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in candidate.Parts.OrderBy(p => candidate.Parts.Count(other => !ReferenceEquals(other, p) && p.Root.IsUnder(other.Root))))
        {
            var file = part.Model.File;
            if (file == null || !File.Exists(file) || !ModelImporter.IsSupportedFormat(file))
            {
                result.Notes.Add($"{part.Root.Name}: {part.Model.Path} cannot be imported.");
                continue;
            }
            Slot? place = null;
            await OnWorld(world, () => place = UnityAvatarBuilder.PlaceFor(assembly, part)).ConfigureAwait(false);
            if (place == null)
            {
                result.Notes.Add($"{part.Root.Name}: nothing in the avatar to hang it from.");
                continue;
            }
            var partMeta = part.Meta;
            var partMatcher = new SurfaceMatcher(part.MaterialsById, noNames, part.ActiveById, part.EnabledById, noSwitches, partMeta, plan, result, built);
            var settings = new ModelImportSettings
            {
                IsAvatarImport = false,
                SetupIK = false,
                Grabbable = false,
                GenerateColliders = false,
                ImportAnimations = false,
                ImportBones = true,
                Rescale = false,
                Center = false,
                UseFileUnits = partMeta.UseFileScale,
                Scale = partMeta.GlobalScale,
                MaterialOverride = partMatcher.Resolve,
                ExtraMaterials = partMatcher.Extras,
                AfterBuild = done =>
                {
                    foreach (var bone in done.AmbiguousBones)
                        result.LinkWarnings.Add(UnityImportLocale.SkinBindingAmbiguous(part.Root.Name, bone).Resolve());
                    partMatcher.ApplyStates(done.NodeRoot);
                    UnityAvatarBuilder.AddPart(assembly, part, done.RootSlot, done.NodeRoot);
                },
            };
            var imported = await ModelImporter.ImportModelAsync(file, place, settings, localDB).ConfigureAwait(false);
            if (imported.Success)
                result.Models++;
            else
                result.Notes.Add($"{part.Root.Name}: {imported.ErrorMessage}");
        }

        List<(SkinnedMeshRenderer Renderer, List<(string Name, string Shape, float Weight)> Shapes)>? weights = null;
        await OnWorld(world, () =>
        {
            // no model file so the objects are everything, create them all first in file order for the rig to read
            if (candidate.OwnObjects)
                foreach (var node in candidate.AddedObjects)
                    assembly.Nodes.Resolve(node);
            var skeleton = UnityAddedMeshes.BuildSkeleton(candidate, assembly, root, asAvatar, meta);
            result.AddedMeshes = UnityAddedMeshes.Build(candidate, assembly, addedMeshes, guid => matcher.Material(root, guid), skeleton,
                candidate.OwnObjects ? result : null, candidate.OwnObjects && !asAvatar);
            UnityAvatarBuilder.Complete(assembly);
            var scale = candidate.RootScale;
            var size = new float3(MathF.Abs(scale.x), MathF.Abs(scale.y), MathF.Abs(scale.z));
            bool scaled = size.x > 1e-4f && size.y > 1e-4f && size.z > 1e-4f && float3.Distance(size, float3.One) > 1e-4f;
            // clothing links onto the avatar during the build, so it has to be at its own size by then
            bool wear = !asAvatar && candidate.WearOn != null;
            if (scaled && wear)
                root.LocalScale.Value *= size;
            UnityAvatarBuilder.Apply(candidate, root, nodeRoot, meta, result, asAvatar,
                guid => matcher.Material(root, guid), vrc, clipFor, localDB, animatorUri, assembly);
            if (scaled && !wear)
                root.LocalScale.Value *= size;
            weights = UnityAvatarBuilder.ShapeWeights(assembly);
            weights.AddRange(UnityAddedMeshes.ShapeWeights(candidate, assembly));
        }).ConfigureAwait(false);

        // a shape has no index until its mesh has loaded
        if (weights is { Count: > 0 } pending)
        {
            root.StartTask(async () =>
            {
                var left = pending.ToList();
                for (int frame = 0; frame < 3600 && left.Count > 0; frame++)
                {
                    await WorldContext.NextUpdate();
                    left.RemoveAll(w => UnityAvatarBuilder.TryWriteShapeWeights(w.Renderer, w.Shapes));
                }
                if (left.Count > 0)
                    Logger.Warn($"UnityPackage: {left.Count} renderers never loaded; their saved shape weights were not set.");
            });
        }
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

    internal sealed class MaterialPlan
    {
        public readonly Dictionary<string, (UnityMaterialData Data, UnityShaderFamily Family, string? Shader)> Materials = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> GuidByName = new(StringComparer.Ordinal);
        public readonly Dictionary<string, UnityTextureRef> Textures = new(StringComparer.OrdinalIgnoreCase);
        // cube textures, each redrawn as a panorama for our cubemaps
        public readonly Dictionary<string, Uri> Cubemaps = new(StringComparer.OrdinalIgnoreCase);
    }

    internal static async Task<MaterialPlan> PlanMaterialsAsync(UnityPackageArchive archive, UnityImportCandidate candidate,
        List<(UnityPackageAsset Model, UnityModelMeta Meta)> models, LocalDB? localDB, UnityImportResult result,
        IEnumerable<(string Guid, bool Normal)>? extraTextures = null, bool world = false)
    {
        var plan = new MaterialPlan();
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        wanted.UnionWith(candidate.MaterialGuids());
        foreach (var (_, meta) in models)
            wanted.UnionWith(meta.MaterialRemap.Values);

        foreach (var (model, _) in models)
        {
            string folder = Path.GetDirectoryName(model.Path)?.Replace('\\', '/') ?? "";
            foreach (var asset in archive.OfExtension(".mat"))
            {
                var dir = Path.GetDirectoryName(asset.Path)?.Replace('\\', '/') ?? "";
                if (dir == folder || dir == folder + "/Materials" || dir.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                {
                    wanted.Add(asset.Guid);
                    plan.GuidByName.TryAdd(asset.Name, asset.Guid);
                }
            }
        }

        var shaderNames = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var textureWants = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var cubeWants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var guessed = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var guid in wanted)
        {
            var data = UnityMaterialData.Parse(archive.ObjectText(guid));
            if (data == null)
                continue;
            var shader = UnityMaterialBuilder.ShaderName(data, archive, shaderNames);
            var family = UnityMaterialBuilder.Identify(data, shader);
            bool missing = shader == null && UnityMaterialBuilder.ShaderMissing(data, archive);
            // identified from every material on the missing shader, not only this one's leftovers
            if (missing && UnityMaterialBuilder.IdentifyMissing(data, archive) is { } shared)
                family = shared;
            if (world)
                family = UnityWorldMaterials.Family(data, shader, family);
            plan.Materials[guid] = (data, family, shader);
            plan.GuidByName.TryAdd(data.Name, guid);
            // families with their own marker properties read right without the shader, the generic ones are guesses
            if (family is UnityShaderFamily.Standard or UnityShaderFamily.StandardSpecular or UnityShaderFamily.Toon or UnityShaderFamily.Unknown
                && missing)
                guessed.Add(data.Name);
            foreach (var (tex, normal) in UnityMaterialBuilder.TexturesUsed(data, family))
                textureWants[tex] = textureWants.GetValueOrDefault(tex) || normal;
            if (world)
                foreach (var (tex, normal) in UnityWorldMaterials.ExtraTextures(data, shader))
                    textureWants[tex] = textureWants.GetValueOrDefault(tex) || normal;
            cubeWants.UnionWith(UnityMaterialBuilder.CubemapsUsed(data, family));
        }
        if (extraTextures != null)
            foreach (var (tex, normal) in extraTextures)
                textureWants[tex] = textureWants.GetValueOrDefault(tex) || normal;
        await Lumora.Core.Assets.Interop.Shaders.PackageShaderImport.PlanAsync(archive, plan.Materials.Values, localDB, result.Notes, textureWants, world)
            .ConfigureAwait(false);
        if (guessed.Count > 0)
            result.Notes.Add("Shaders not in the package, these are drawn with a stand-in: " + string.Join(", ", guessed) + ".");

        using (var gate = new SemaphoreSlim(System.Math.Clamp(Environment.ProcessorCount / 2, 1, 6)))
        {
            var imports = new List<Task>(textureWants.Count);
            foreach (var (guid, normalUse) in textureWants)
            {
                await gate.WaitAsync().ConfigureAwait(false);
                imports.Add(ImportTextureAsync(archive, guid, normalUse, plan, localDB, result).ContinueWith(_ => gate.Release(), TaskScheduler.Default));
            }
            await Task.WhenAll(imports).ConfigureAwait(false);
        }

        foreach (var guid in cubeWants)
        {
            var asset = archive.Find(guid);
            if (asset?.File == null)
                continue;
            if (!ReadableImages.Contains(asset.Extension) && !UnityPackageArchive.IsSavedAsset(asset))
            {
                result.Notes.Add(UnityImportLocale.TextureType(Path.GetFileName(asset.Path), asset.Extension).Resolve());
                continue;
            }
            if (await UnityCubemapSource.ImportAsync(archive, asset, localDB, result.Notes, guid).ConfigureAwait(false) is { } cube)
            {
                plan.Cubemaps[guid] = cube;
                result.CubemapsImported++;
            }
        }
        return plan;
    }

    private static async Task ImportTextureAsync(UnityPackageArchive archive, string guid, bool normalUse, MaterialPlan plan, LocalDB? localDB, UnityImportResult result)
    {
        var asset = archive.Find(guid);
        if (asset?.File == null)
        {
            if (UnityToonRamps.Known(guid) && await UnityToonRamps.ImportAsync(guid, localDB).ConfigureAwait(false) is { } ramp)
                lock (plan)
                    plan.Textures[guid] = new UnityTextureRef(ramp, false, true, TextureWrapMode.Clamp, TextureWrapMode.Clamp, false);
            else if (LilToonMaps.Known(guid) && await LilToonMaps.ImportAsync(guid, archive, localDB).ConfigureAwait(false) is { } baked)
                lock (plan)
                    plan.Textures[guid] = new UnityTextureRef(baked, false, false, TextureWrapMode.Repeat, TextureWrapMode.Repeat, true);
            return;
        }
        if (UnityPackageArchive.IsSavedAsset(asset))
        {
            await ImportSavedTextureAsync(archive, guid, asset, normalUse, plan, localDB, result).ConfigureAwait(false);
            return;
        }
        if (!ReadableImages.Contains(asset.Extension))
        {
            lock (plan)
                result.Notes.Add(UnityImportLocale.TextureType(Path.GetFileName(asset.Path), asset.Extension).Resolve());
            return;
        }
        var settings = TextureSettings(asset.Meta);
        Uri? uri = null;
        try
        {
            // a GIF on a material is its first frame, our image path would otherwise load the whole thing as a frame sheet
            if (asset.Extension == ".gif")
                uri = await FirstFrameAsync(asset, localDB).ConfigureAwait(false);
            if (uri == null && localDB != null)
            {
                var local = await localDB.ImportLocalAssetAsync(asset.File, LocalDB.ImportLocation.Copy).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(local))
                    uri = new Uri(await TextureStorage.ForTransferAsync(localDB, local).ConfigureAwait(false));
            }
            uri ??= new Uri(asset.File);
        }
        catch (Exception ex)
        {
            lock (plan)
                result.Notes.Add($"{Path.GetFileName(asset.Path)}: {ex.Message}");
            return;
        }
        lock (plan)
        {
            plan.Textures[guid] = new UnityTextureRef(uri, settings.Normal || normalUse, settings.Linear, settings.WrapU, settings.WrapV, settings.Mipmaps,
                Path.GetFileName(asset.Path));
            result.TexturesImported++;
        }
    }

    // a texture saved inside an asset file, atlases and bakes, decoded and filed as a picture. nothing leaves this machine
    private static async Task ImportSavedTextureAsync(UnityPackageArchive archive, string key, UnityPackageAsset asset, bool normalUse, MaterialPlan plan,
        LocalDB? localDB, UnityImportResult result)
    {
        string file = Path.GetFileName(asset.Path);
        var (pixels, unsupported) = await Task.Run(() =>
        {
            // a sprite saved on its own stands for the part of the texture it points at
            var doc = archive.ObjectDocument(key, 0);
            string? format = null;
            UnityTexturePixels? decoded = null;
            if (doc is { ClassId: UnityTexturePixels.TextureClass })
                decoded = UnityTexturePixels.Decode(doc.Body, out format);
            else if (doc is { ClassId: UnityTexturePixels.SpriteClass })
                decoded = UnityTexturePixels.DecodeSprite(archive, doc.Body, out format);
            return (decoded, format);
        }).ConfigureAwait(false);
        Uri? uri = null;
        if (pixels != null)
        {
            if (normalUse)
                pixels.RebuildNormalBlue();
            var (bytes, extension) = await Task.Run(pixels.Encode).ConfigureAwait(false);
            uri = await UnityTexturePixels.SaveAsync(archive, key, bytes, extension, localDB).ConfigureAwait(false);
        }
        lock (plan)
        {
            if (uri == null || pixels == null)
            {
                result.Notes.Add((unsupported != null ? UnityImportLocale.TextureFormat(file, unsupported) : UnityImportLocale.TextureUnreadable(file)).Resolve());
                return;
            }
            plan.Textures[key] = new UnityTextureRef(uri, normalUse, pixels.Linear, Wrap(pixels.WrapU), Wrap(pixels.WrapV), pixels.Mipmaps,
                pixels.Name.Length > 0 ? pixels.Name : file);
            result.TexturesImported++;
        }
    }

    private static async Task<Uri?> FirstFrameAsync(UnityPackageAsset asset, LocalDB? localDB)
    {
        if (asset.File == null || localDB == null)
            return null;
        var bytes = await File.ReadAllBytesAsync(asset.File).ConfigureAwait(false);
        var rgba = GifDecoder.DecodeFirstFrame(bytes, out int w, out int h);
        if (rgba == null || w <= 0 || h <= 0)
            return null;
        var local = await localDB.SaveAssetAsync(Lumora.Core.Photos.PhotoEncoder.Png(rgba, w, h), ".png").ConfigureAwait(false);
        return string.IsNullOrEmpty(local) ? null : new Uri(local);
    }

    internal static (bool Normal, bool Linear, TextureWrapMode WrapU, TextureWrapMode WrapV, bool Mipmaps) TextureSettings(string? metaText)
    {
        if (string.IsNullOrEmpty(metaText))
            return (false, false, TextureWrapMode.Repeat, TextureWrapMode.Repeat, true);
        var importer = UnityYaml.ParseMapping(metaText)["TextureImporter"];
        if (importer == null)
            return (false, false, TextureWrapMode.Repeat, TextureWrapMode.Repeat, true);
        bool normal = importer["textureType"]?.Int() == 1;
        bool linear = importer["mipmaps"]?["sRGBTexture"]?.Int(1) == 0;
        bool mipmaps = importer["mipmaps"]?["enableMipMap"]?.Int(1) != 0;
        var settings = importer["textureSettings"];
        int wrapMode = settings?["wrapMode"]?.Int(-1) ?? -1;
        int wrapU = settings?["wrapU"]?.Int(wrapMode) ?? wrapMode;
        int wrapV = settings?["wrapV"]?.Int(wrapMode) ?? wrapMode;
        return (normal, linear, Wrap(wrapU), Wrap(wrapV), mipmaps);
    }

    private static TextureWrapMode Wrap(int unity) => unity switch
    {
        1 => TextureWrapMode.Clamp,
        2 or 3 => TextureWrapMode.Mirror,
        _ => TextureWrapMode.Repeat,
    };

    // world thread
    private sealed class SurfaceMatcher
    {
        private readonly Dictionary<long, SortedDictionary<int, string>> _materialsById;
        private readonly Dictionary<string, List<string?>> _materialsByName;
        private readonly Dictionary<long, bool> _activeById;
        private readonly Dictionary<long, bool> _enabledById;
        private readonly Dictionary<string, bool> _activeByName;
        private readonly UnityModelMeta _meta;
        private readonly MaterialPlan _plan;
        private readonly UnityImportResult _result;
        // shared by every model in one import, so a material the body and an outfit both use is built once
        private readonly Dictionary<string, MaterialProvider> _built;
        private Slot? _holder;
        // an unpacked body's kept paths and drawn file meshes, a file renderer matching neither stays off - xlinka
        public HashSet<string>? KeptPaths;
        public HashSet<long>? KeptMeshes;

        public SurfaceMatcher(Dictionary<long, SortedDictionary<int, string>> materialsById, Dictionary<string, List<string?>> materialsByName,
            Dictionary<long, bool> activeById, Dictionary<long, bool> enabledById, Dictionary<string, bool> activeByName,
            UnityModelMeta meta, MaterialPlan plan, UnityImportResult result, Dictionary<string, MaterialProvider> built)
        {
            _materialsById = materialsById;
            _materialsByName = materialsByName;
            _activeById = activeById;
            _enabledById = enabledById;
            _activeByName = activeByName;
            _meta = meta;
            _plan = plan;
            _result = result;
            _built = built;
        }

        // converted material by guid, for later avatar swaps. built once, alongside the rest
        public MaterialProvider? Material(Slot model, string guid)
        {
            if (_built.TryGetValue(guid, out var material) && !material.IsDestroyed)
                return material;
            if (!_plan.Materials.TryGetValue(guid, out var entry))
                return null;
            _holder ??= model.AddSlot("Materials");
            material = UnityMaterialBuilder.Build(_holder, entry.Data, entry.Family, _plan.Textures, _plan.Cubemaps, entry.Shader);
            _built[guid] = material;
            _result.MaterialsByFamily[entry.Family] = _result.MaterialsByFamily.GetValueOrDefault(entry.Family) + 1;
            return material;
        }

        public MaterialProvider? Resolve(ModelMaterialRequest request)
        {
            string? guid = null;
            string how = "";
            var nodeRoot = NodeRootOf(request.Model, request.Node);
            var paths = UnityPaths(nodeRoot, request.Node).ToList();
            string path = paths.Count > 0 ? paths[0] : "";
            string name = request.Node.SlotName.Value ?? "";

            if (_materialsById.Count > 0)
            {
                foreach (var id in RendererIds(paths, name))
                {
                    if (_materialsById.TryGetValue(id, out var slots) && slots.TryGetValue(request.Index, out var g))
                    {
                        guid = g;
                        how = "placement";
                        break;
                    }
                }
            }
            if (guid == null && _materialsByName.TryGetValue(name, out var list) && request.Index < list.Count)
            {
                guid = list[request.Index];
                how = "renderer";
            }
            if (guid == null && _meta.MaterialRemap.TryGetValue(request.SourceName, out var remapped))
            {
                guid = remapped;
                how = "model settings";
            }
            if (guid == null && !string.IsNullOrEmpty(request.SourceName) && _plan.GuidByName.TryGetValue(request.SourceName, out guid))
                how = "same name";
            Logger.Debug($"UnityPackage: surface '{path}' #{request.Index} ('{request.SourceName}') -> {(guid == null ? "none" : how + " " + guid)}");

            if (guid == null || !_plan.Materials.TryGetValue(guid, out var entry))
            {
                _result.SurfacesUnmatched++;
                return null;
            }
            _result.SurfacesMatched++;
            if (_built.TryGetValue(guid, out var material) && !material.IsDestroyed)
                return material;

            _holder ??= request.Model.AddSlot("Materials");
            material = UnityMaterialBuilder.Build(_holder, entry.Data, entry.Family, _plan.Textures, _plan.Cubemaps, entry.Shader);
            _built[guid] = material;
            _result.MaterialsByFamily[entry.Family] = _result.MaterialsByFamily.GetValueOrDefault(entry.Family) + 1;
            return material;
        }

        // the slots the same renderer keeps past its last surface, in order
        public IReadOnlyList<MaterialProvider> Extras(ModelMaterialRequest request)
        {
            var extras = new List<MaterialProvider>();
            var nodeRoot = NodeRootOf(request.Model, request.Node);
            var paths = UnityPaths(nodeRoot, request.Node).ToList();
            string name = request.Node.SlotName.Value ?? "";
            IEnumerable<string?>? slots = null;
            if (_materialsById.Count > 0)
            {
                // the renderers own table, a slot override can leave the surface slots out of it
                foreach (var id in RendererIds(paths, name))
                {
                    if (_materialsById.TryGetValue(id, out var placed))
                    {
                        slots = placed.Where(p => p.Key >= request.Index).Select(p => (string?)p.Value);
                        break;
                    }
                }
            }
            if (slots == null && _materialsByName.TryGetValue(name, out var list))
                slots = list.Skip(request.Index);
            if (slots == null)
                return extras;
            foreach (var guid in slots)
            {
                if (guid != null && Material(request.Model, guid) is { } material)
                    extras.Add(material);
            }
            _result.ExtraPasses += extras.Count;
            if (extras.Count > 0)
                Logger.Debug($"UnityPackage: '{name}' keeps {extras.Count} material slots past its last surface, drawn as passes over it");
            return extras;
        }

        public void ApplyStates(Slot? nodeRoot)
        {
            if (nodeRoot == null || _activeById.Count == 0 && _enabledById.Count == 0 && _activeByName.Count == 0 && KeptPaths == null)
                return;
            var stack = new Stack<Slot>();
            stack.Push(nodeRoot);
            while (stack.Count > 0)
            {
                var slot = stack.Pop();
                foreach (var child in slot.Children)
                    stack.Push(child);
                if (ReferenceEquals(slot, nodeRoot))
                    continue;
                string name = slot.SlotName.Value ?? "";
                var paths = UnityPaths(nodeRoot, slot).ToList();
                bool off = _activeByName.TryGetValue(name, out bool on) && !on;
                foreach (var path in paths)
                {
                    // lone top node maps to the roots id, the root switch is on the model slot
                    if (path.Length == 0)
                        continue;
                    foreach (bool withRoot in new[] { true, false })
                    {
                        if (_activeById.TryGetValue(UnityModelMeta.GameObjectId(path, withRoot), out bool active) && !active)
                            off = true;
                    }
                }
                foreach (var id in RendererIds(paths, name))
                {
                    if (_enabledById.TryGetValue(id, out bool enabled) && !enabled)
                        off = true;
                }
                if (!off && KeptPaths != null && KeptMeshes != null && (slot.GetComponent<SkinnedMeshRenderer>() != null || slot.GetComponent<MeshRenderer>() != null)
                    && !Kept(nodeRoot, slot))
                    off = true;
                if (off && slot.ActiveSelf.Value)
                    slot.ActiveSelf.Value = false;
            }
        }

        private IEnumerable<long> RendererIds(IReadOnlyList<string> paths, string name)
        {
            foreach (var path in paths)
            {
                foreach (var type in new[] { "SkinnedMeshRenderer", "MeshRenderer" })
                {
                    yield return UnityModelMeta.ObjectId(type, path, withRootLevel: true);
                    yield return UnityModelMeta.ObjectId(type, path, withRootLevel: false);
                }
            }
            foreach (var (id, named) in _meta.NamedIds)
                if ((named.ClassId == 137 || named.ClassId == 23) && named.Name == name)
                    yield return id;
            foreach (var id in MeshIds(name))
                yield return id;
        }

        // a node's split parts sit on MeshN slots under it, the node decides for them - xlinka
        private bool Kept(Slot nodeRoot, Slot slot)
        {
            var node = slot;
            string name = slot.SlotName.Value ?? "";
            if (name.Length > 4 && name.StartsWith("Mesh", StringComparison.Ordinal) && name.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0
                && slot.Parent is { } parent && !ReferenceEquals(parent, nodeRoot))
                node = parent;
            return UnityPaths(nodeRoot, node).Any(KeptPaths!.Contains) || MeshIds(node.SlotName.Value ?? "").Any(KeptMeshes!.Contains);
        }

        // the file mesh a node draws is named for the node - xlinka
        private IEnumerable<long> MeshIds(string name)
        {
            yield return UnityModelMeta.NamedObjectId("Mesh", name);
            foreach (var (id, named) in _meta.NamedIds)
                if (named.ClassId == 43 && named.Name == name)
                    yield return id;
        }

    }

    internal static IEnumerable<string> UnityPaths(Slot? nodeRoot, Slot node)
    {
        if (nodeRoot == null || ReferenceEquals(node, nodeRoot))
            yield break;
        var names = new List<string>();
        var current = node;
        while (current != null && !ReferenceEquals(current, nodeRoot))
        {
            var name = current.SlotName.Value ?? "";
            if (!name.Contains("$AssimpFbx$", StringComparison.Ordinal))
                names.Add(name);
            current = current.Parent;
        }
        if (current == null || names.Count == 0)
            yield break;
        names.Reverse();
        yield return string.Join('/', names);
        if (nodeRoot.ChildCount == 1)
            yield return string.Join('/', names.Skip(1));
    }

    // node root of an imported slot, the model slots child on the way up
    internal static Slot? NodeRootOf(Slot model, Slot node)
    {
        var current = node;
        while (current != null && current.Parent != null && !ReferenceEquals(current.Parent, model))
            current = current.Parent;
        return current != null && ReferenceEquals(current.Parent, model) ? current : null;
    }
}
