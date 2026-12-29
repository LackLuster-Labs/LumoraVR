// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop;

public sealed class PackageImportResult
{
    public Slot? Root { get; set; }
    public string? FailureReason { get; set; }
    public List<string> TextureResizeNotes { get; } = new();

    public int SlotsCreated { get; set; }
    public int SlotsPruned { get; set; }

    public int SlotsConflicting { get; set; }

    // solid colliders in an avatar made query-only on import
    public int CollidersSoftened { get; set; }

    public int ParticlesTextured { get; set; }

    public int ParticlesMeshed { get; set; }

    public int ParticleModulesWired { get; set; }

    public bool AvatarFinished { get; set; }
    public int ComponentsAttached { get; set; }
    public int ComponentsStripped { get; set; }
    public int ComponentsSkipped { get; set; }

    // a component can attach fine and still render fuck all if its mesh or material ref never resolved
    // that fails silently so count it
    public int ReferencesResolved { get; set; }
    public int ReferencesDangling { get; set; }

    public int SkeletonsBuilt { get; set; }

    public int MeshesConverted { get; set; }
    public int TexturesImported { get; set; }
    public int AudioImported { get; set; }

    // textures whose precompressed chain came in the package and went straight into the GPU cache
    public int TexturesPrecompressed { get; set; }
    public int AssetsFailed { get; set; }

    public int ScriptsMade { get; set; }
    public int ScriptsRunning { get; set; }
    public int ScriptNodesConverted { get; set; }
    public int ScriptNodesUnconverted { get; set; }
    public Dictionary<string, int> UnconvertedNodes { get; } = new(StringComparer.Ordinal);

    // graph conversion failures, reason -> count
    public Dictionary<string, int> ScriptProblems { get; } = new(StringComparer.Ordinal);

    public bool Succeeded => Root != null && FailureReason == null;
}

public static partial class PackageObjectImporter
{
    public static async Task<PackageImportResult> ImportAsync(string file, Slot parent, int maxTextureSize = -1, bool? createCloudVariables = null)
    {
        bool createDefinitions = createCloudVariables ?? EngineSettings.CreateCloudVariablesOnImport;
        var result = new PackageImportResult();
        if (parent == null || parent.IsDestroyed)
        {
            result.FailureReason = "No slot to import into.";
            return result;
        }

        var world = parent.World;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        // an import allocates like a world arriving, gigabytes for an avatar, so it gets the same one GC once it settles
        using var arriving = GcPacer.Arriving();
        // reading and decoding the archive is the longest step, 10 s on a few hundred thousand slots, and never
        // touches the world so off thread -xlinka
        await WorldContext.ToBackground();
        using var archive = PackageArchive.Open(file);

        var record = archive.MainRecord;
        if (record == null || !record.IsObject)
        {
            result.FailureReason = record == null
                ? "Package has no main record."
                : $"Main record is a '{record.RecordType}' package; only object packages convert.";
            return result;
        }

        string? graphSignature = PackageArchive.SignatureOf(TryUri(record.AssetUri));
        if (graphSignature == null || !archive.HasAsset(graphSignature))
        {
            result.FailureReason = "Main record does not point at an object graph inside this package.";
            return result;
        }

        DataTreeDictionary graph;
        try
        {
            graph = PackageGraphReader.Read(archive.ReadAsset(graphSignature));
        }
        catch (Exception ex)
        {
            result.FailureReason = "Could not decode the object graph: " + ex.Message;
            return result;
        }

        var typeTable = ReadTypeTable(graph);
        // off thread like the rest of the graph read, walks every component once
        var plainColours = PackageMemberMapper.PlainColourComponents(graph, ReadTypeNames(graph));

        // assets first, everything the tree points at has to be in the local db before a component can point at it
        var bindPoses = new Dictionary<string, Dictionary<string, float4x4>>(StringComparer.OrdinalIgnoreCase);
        var bindOrder = new Dictionary<string, float4x4[]>(StringComparer.OrdinalIgnoreCase);
        var meshBounds = new Dictionary<string, BoundingBox>(StringComparer.OrdinalIgnoreCase);
        var shapeNames = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var graphRead = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        var assetUrls = await ConvertAssetsAsync(archive, graph, result, bindPoses, bindOrder, meshBounds, shapeNames).ConfigureAwait(false);
        var assetsConverted = System.Diagnostics.Stopwatch.GetElapsedTime(started);

        await WorldContext.ToWorld();
        if (parent.IsDestroyed)
        {
            result.FailureReason = "The target slot went away during import.";
            return result;
        }

        if (graph.TryGetNode("Object") is not DataTreeDictionary objectNode)
        {
            result.FailureReason = "The object graph has no root object.";
            return result;
        }

        var context = new BuildContext(world, typeTable, assetUrls, result);
        context.PlainColours = plainColours;
        context.TypeNames.AddRange(ReadTypeNames(graph));
        if (graph.TryGetNode("TypeVersions") is DataTreeDictionary versions)
        {
            foreach (var (encoded, node) in versions.Children)
            {
                if (node is DataTreeValue { Value: IConvertible version } && version is not string)
                    context.TypeVersions[PackageTypeMap.SimpleName(encoded)] = Convert.ToInt32(version, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        context.Graphs.Wanted = context.TypeNames.Exists(PackageNodeGraphs.IsNodeType);
        context.Graphs.TypeNames = context.TypeNames;
        foreach (var pair in bindPoses)
            context.MeshBindPoses[pair.Key] = pair.Value;
        foreach (var pair in bindOrder)
            context.MeshBindOrder[pair.Key] = pair.Value;
        foreach (var pair in meshBounds)
            context.MeshBounds[pair.Key] = pair.Value;
        foreach (var pair in shapeNames)
            context.MeshShapeNames[pair.Key] = pair.Value;
        var root = parent.AddSlot(CleanName(record.Name));
        bool built = await BuildTreeAsync(objectNode, root, context).ConfigureAwait(false);
        await WorldContext.ToWorld();
        var treeBuilt = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        if (!built)
        {
            // nothing survived the strip, don't leave an empty slot behind
            root.Destroy();
            result.FailureReason = "Everything in this package was stripped; nothing left to import.";
            return result;
        }

        await AttachLooseAssetsAsync(graph, root, context).ConfigureAwait(false);
        await WorldContext.ToWorld();
        WorldK7.LinkTemplateLists(context.TemplateLists, context.ById, context.Graphs);
        context.RefLinks.RemoveAll(link => WorldUi.TakePaletteLink(context.Graphs, link.Reference, link.TargetId));
        await ResolveLinksAsync(context).ConfigureAwait(false);
        await WorldContext.ToWorld();
        await KeepStoredObjectsAsync(archive, context).ConfigureAwait(false);
        await WorldContext.ToWorld();
        PackageMemberMapper.FinishMats(context.ById.Values);
        FinishShapeNames(context);
        FinishVisemes(context);
        FinishExpressions(context);
        FinishFontChains(context);
        FinishCanvases(context);
        PackageMirrors.Finish(root);
        FinishLodGroups(context);
        FinishLights(context);
        FinishMenus(context);
        FinishBuilders(context);
        FinishLocomotion(context);
        WorldUi.Finish(root, context.Locomotion);
        WorldK2.FinishBenches(context.Benches);
        if (ShareSpent(context))
        {
            await WorldContext.NextUpdate();
            NewShare(context);
        }
        BuildSkeletons(root, context);
        WireParticleLook(context);
        if (ShareSpent(context))
        {
            await WorldContext.NextUpdate();
            NewShare(context);
        }
        FinishAvatar(root, objectNode, context);
        FinishTouchTips(root, context);
        FinishEyes(root, context);
        FinishWorldScope(root);
        PackageCloudPaths.MoveComponents(root, createDefinitions);
        if (ShareSpent(context))
        {
            await WorldContext.NextUpdate();
            NewShare(context);
        }
        if (context.Graphs.Wanted)
        {
            await PackageNodeGraphs.ConvertAsync(root, context.Graphs, context.ById, result, createDefinitions).ConfigureAwait(false);
            await WorldContext.ToWorld();
            if (ShareSpent(context))
            {
                await WorldContext.NextUpdate();
                NewShare(context);
            }
        }
        WorldK7.FinishTemplateLists(context.TemplateLists, context.ById);
        DropDeadCopies(context);

        // saved root position is from the world it was packaged from, stale here
        // rotation and scale are authored, left as is -xlinka
        float3 packagedPosition = root.LocalPosition.Value;
        if (PackageWorldLanding.IsWorld(context.TypeNames))
            PackageWorldLanding.Land(root, parent);
        else if (packagedPosition != float3.Zero)
        {
            root.LocalPosition.Value = float3.Zero;
            Logger.Debug($"Package import: dropped the packaged root position {packagedPosition} so it lands on the import anchor (the dialog panel) instead.");
        }

        result.Root = root;
        await TextureSourceResizer.ResizeImportedAsync(root, maxTextureSize, result.TextureResizeNotes.Add,
            image => !VolumeTwins.TryGetValue(image, out _)).ConfigureAwait(false);
        await WorldContext.ToWorld();
        if (root.GetComponentInChildren<AvatarForm>() != null)
            Security.ItemSeals.ProtectImported(root);
        Logger.Log($"Package import: {result.SlotsCreated} slots, {result.ComponentsAttached} components, "
                 + $"{result.MeshesConverted} meshes, {result.TexturesImported} textures ({result.TexturesPrecompressed} came compressed) "
                 + $"({result.SlotsPruned} slots pruned, {result.SlotsConflicting} orphan/userspace trees dropped, "
                 + $"{result.ComponentsStripped} stripped, {result.ComponentsSkipped} skipped); "
                 + $"references {result.ReferencesResolved} wired, {result.ReferencesDangling} dangling; "
                 + $"{System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} s: graph {graphRead.TotalSeconds:0.0}, assets "
                 + $"{(assetsConverted - graphRead).TotalSeconds:0.0}, tree {(treeBuilt - assetsConverted).TotalSeconds:0.0}, the rest "
                 + $"{(System.Diagnostics.Stopwatch.GetElapsedTime(started) - treeBuilt).TotalSeconds:0.0}");
        Logger.Debug($"Package import: {result.SkeletonsBuilt} skeleton(s) built for skinned meshes");
        if (result.ParticlesTextured > 0 || result.ParticlesMeshed > 0 || result.ParticleModulesWired > 0)
            Logger.Debug($"Package import: particles - {result.ParticleModulesWired} modules wired, "
                     + $"{result.ParticlesMeshed} got their mesh, {result.ParticlesTextured} got their texture");
        if (ShareSpent(context))
        {
            await WorldContext.NextUpdate();
            NewShare(context);
        }
        LogRendererWiring(result.Root);
        if (ShareSpent(context))
        {
            await WorldContext.NextUpdate();
            NewShare(context);
        }
        LogMaterialReferences(result.Root, context);
        LogDanglingReferences(context);
        return result;
    }

    private static void DropDeadCopies(BuildContext context)
    {
        var failed = new Dictionary<Component, List<ISyncRef>>(ReferenceEqualityComparer.Instance);
        foreach (var reference in context.RefFailures.Keys)
        {
            if (reference.Target != null || CopyHolding(reference) is not { } copy)
                continue;
            if (!failed.TryGetValue(copy, out var held))
                failed[copy] = held = new List<ISyncRef>(2);
            held.Add(reference);
        }
        if (failed.Count == 0)
            return;

        var stored = new Dictionary<ISyncRef, string>(ReferenceEqualityComparer.Instance);
        foreach (var link in context.RefLinks)
            stored[link.Reference] = link.TargetId;

        int neither = 0, settled = 0;
        foreach (var (copy, held) in failed)
        {
            bool dead = held.Count >= 2;
            if (!dead && held.Count == 1
                && (held[0] as Lumora.Core.Networking.Sync.ISyncMember)?.Name == "Source"
                && stored.TryGetValue(held[0], out var sourceId) && context.Graphs.Unattached.ContainsKey(sourceId)
                && copy.GetType().GetField("Target")?.GetValue(copy) is ISyncRef { Target: not null })
            {
                dead = true;
                settled++;
            }
            else if (dead)
                neither++;
            if (!dead)
                continue;
            foreach (var reference in held)
                context.RefFailures.Remove(reference);
            context.Result.ReferencesDangling -= held.Count;
            copy.Destroy();
        }
        if (neither + settled > 0)
            Logger.Debug($"Package import: dropped {neither} copies with neither end here and {settled} copies of a part that did not come across");
    }

    private static Component? CopyHolding(ISyncRef reference)
    {
        var owner = (reference as Lumora.Core.Networking.Sync.SyncElement)?.Parent;
        while (owner is Lumora.Core.Networking.Sync.SyncElement { Parent: { } up } && owner is not Component)
            owner = up;
        if (owner is not Component { IsDestroyed: false } copy || !copy.GetType().IsGenericType)
            return null;
        var open = copy.GetType().GetGenericTypeDefinition();
        return open == typeof(Components.Utility.CopyValue<>) || open == typeof(Components.Utility.CopyReference<>) ? copy : null;
    }

    // unset refs grouped by holding member and reason, ids stripped, so the dangling count reads as causes, not a number -xlinka
    private static void LogDanglingReferences(BuildContext context)
    {
        if (context.RefFailures.Count == 0)
            return;
        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (reference, why) in context.RefFailures)
        {
            var member = reference as Lumora.Core.Networking.Sync.ISyncMember;
            var owner = (reference as Lumora.Core.Networking.Sync.SyncElement)?.Parent;
            while (owner is Lumora.Core.Networking.Sync.SyncElement { Parent: { } up } && owner is not Component)
                owner = up;
            string reason = System.Text.RegularExpressions.Regex.Replace(why, "target [0-9a-fA-F-]+", "target");
            string key = $"{owner?.GetType().Name ?? "?"}.{member?.Name ?? "?"}: {reason}";
            groups[key] = groups.GetValueOrDefault(key) + 1;
        }
        var ordered = new List<KeyValuePair<string, int>>(groups);
        ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
        foreach (var (key, count) in ordered)
            Logger.Debug($"Package import: dangling x{count} {key}");
    }

    // meshes and materials arent in the slot tree, the graph root has a top-level "Assets" list and renderers use it
    // by id
    // attached to one slot under the import root, matching package storage. skip it and every renderer ref dangles -xlinka
    private static async Task AttachLooseAssetsAsync(DataTreeDictionary graph, Slot root, BuildContext context)
    {
        var list = graph.TryGetNode("Assets") as DataTreeList
                   ?? graph.TryGetNode("Dependencies") as DataTreeList;
        if (list == null || list.Count == 0)
            return;

        var holder = root.AddSlot("Assets");

        foreach (var entry in list.Children)
        {
            // every provider starts loading here, the burst that eats frames. yield on the tree builds budget
            if (ShareSpent(context))
            {
                await WorldContext.NextUpdate();
                NewShare(context);
                if (holder.IsDestroyed)
                    return;
            }

            if (entry is not DataTreeDictionary worker)
                continue;
            if (worker.TryGetNode("Type") is not DataTreeValue typeValue)
                continue;

            int index = SafeInt(typeValue);
            if (index < 0 || index >= context.Types.Count)
                continue;

            var resolution = context.Types[index];
            // capture before strip, a stripped style or particle renderer is read here and an earlier return drops it
            // from the table, then every particle system comes in on bare fucking defaults -xlinka
            var passData = worker.TryGetNode("Data") as DataTreeDictionary;
            if (passData != null && PassThroughTypes.Contains(resolution.SimpleName)
                && (passData.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() is string capturedId
                && capturedId.Length > 0)
            {
                context.PassThrough[capturedId] = passData;
                context.PassThroughTypes[capturedId] = resolution.SimpleName;
            }

            if (resolution.Fate == PackageTypeFate.Stripped)
            {
                context.Result.ComponentsStripped++;
                continue;
            }

            var data = passData;

            if (resolution.Target == null || data == null)
            {
                context.Result.ComponentsSkipped++;
                continue;
            }

            if (!TryAttach(holder, resolution, data, context))
                context.Result.ComponentsSkipped++;
        }
    }

    // particle sprite textures resolve through Style then Renderer then Material
    // mesh particles use billboards - xlinka
    private static void WireParticleLook(BuildContext context)
    {
        foreach (var (system, data) in context.ParticleSystems)
        {
            if (system.IsDestroyed)
                continue;

            string name = system.Slot?.SlotName.Value ?? "?";

            // A MISSING STYLE IS NOT A REASON TO STOP
            // a system whose modules are plain components on its slot has no style and the adoption below is the only
            // thing wiring those modules
            DataTreeDictionary? style = null;
            if (ReadValue(data, "Style") is string styleId
                && context.PassThrough.TryGetValue(styleId, out var foundStyle))
            {
                style = foundStyle;
            }

            // A MISSING RENDERER IS NOT A REASON TO STOP
            // trail and ribbon systems have none, the module wiring below still runs. the renderer is only needed for
            // the mesh and texture further down -xlinka
            DataTreeDictionary? renderer = null;
            string rendererType = string.Empty;
            if (style != null && ReadValue(style, "Renderer") is string rendererId)
            {
                context.PassThrough.TryGetValue(rendererId, out renderer);
                context.PassThroughTypes.TryGetValue(rendererId, out var foundType);
                rendererType = foundType ?? string.Empty;
            }

            if (rendererType == "NullParticleRenderer")
            {
                system.RenderParticles.Value = false;
            }

            // THE MODULES. package modules carry no System reference, the style holds a plain list and ours register
            // through a SyncRef, so each one gets pointed at its system here -xlinka
            int modulesWired = 0;
            if (style != null
                && style.TryGetNode("Modules") is DataTreeDictionary modulesHolder
                && modulesHolder.TryGetNode("Data") is DataTreeList moduleList)
            {
                foreach (var entry in moduleList.Children)
                {
                    string? moduleId = entry switch
                    {
                        DataTreeDictionary holder => (holder.TryGetNode("Data") as DataTreeValue)?.Value?.ToString(),
                        DataTreeValue value => value.Value?.ToString(),
                        _ => null,
                    };

                    if (string.IsNullOrEmpty(moduleId) || !context.ById.TryGetValue(moduleId, out var moduleElement))
                        continue;
                    if (moduleElement is not ParticleModuleBase module || module.IsDestroyed)
                        continue;
                    if (module.System.Target != null)
                        continue;

                    module.System.Target = system;
                    modulesWired++;
                }
            }
            int adopted = 0;
            var ownSlot = system.Slot;
            if (ownSlot != null && !ownSlot.IsDestroyed)
            {
                foreach (var module in ownSlot.GetComponents<ParticleModuleBase>())
                {
                    if (module == null || module.IsDestroyed || module.System.Target != null)
                        continue;
                    module.System.Target = system;
                    adopted++;
                }
            }

            modulesWired += adopted;
            context.Result.ParticleModulesWired += modulesWired;

            if (PinnedToSlot(data))
                system.Space.Value = Lumora.Simulation.Particles.ParticleSpace.System;

            string meshResult = "none";
            if (renderer != null
                && system.ParticleMesh.Target == null && system.ParticleMeshAsset.Target == null
                && ReadValue(renderer, "Mesh") is string meshId
                && context.ById.TryGetValue(meshId, out var meshElement)
                && meshElement is Component meshComponent && !meshComponent.IsDestroyed)
            {
                // a provider needs the ASSET ref to decode at all, a procedural mesh only needs pointing at
                if (meshComponent is IAssetProvider<MeshDataAsset> meshProvider)
                {
                    system.ParticleMeshAsset.Target = meshProvider;
                }
                else
                {
                    system.ParticleMesh.Target = meshComponent;
                }

                context.Result.ParticlesMeshed++;
                meshResult = meshComponent.GetType().Name;
            }

            // sprite is one more hop away, on the renderer's material
            string textureResult = "none";
            if (renderer != null
                && system.Texture.Target == null
                && ReadValue(renderer, "Material") is string materialId
                && context.ById.TryGetValue(materialId, out var materialElement)
                && materialElement is Component material && !material.IsDestroyed)
            {
                var texture = FirstTexture(material);
                if (texture != null)
                {
                    system.Texture.Target = texture;
                    context.Result.ParticlesTextured++;
                    textureResult = material.GetType().Name;
                }
                else
                {
                    textureResult = material.GetType().Name + " (no texture)";
                }

                // package particles draw with the material itself, no particle shader, only a renderer on an ordinary material
                if (system.Material.Target == null && material is IAssetProvider<MaterialAsset> materialProvider)
                {
                    system.Material.Target = materialProvider;
                    textureResult += " (used as material)";
                }

                if (BlendModeOf(material) is { } blend)
                {
                    system.BlendMode.Value = blend;
                    textureResult += $" blend={blend}";
                }
            }

            Logger.Debug($"Package import: particle '{name}' - {modulesWired} module(s) wired"
                     + (adopted > 0 ? $" ({adopted} off its own slot)" : string.Empty) + ", "
                     + $"mesh={meshResult} texture={textureResult}"
                     + (renderer == null ? " (no particle renderer; ribbons/trails carry the look)" : string.Empty)
                     + (style == null ? " (no style; modules taken off the slot)" : string.Empty)
                     + (rendererType == "NullParticleRenderer" ? " (null renderer; no sprite drawn)" : string.Empty));
        }
    }

    // package particle materials carry a member named exactly BlendMode, anything without one keeps our additive default
    private static Assets.BlendMode? BlendModeOf(Component material)
    {
        for (int i = 0; i < material.SyncMemberCount; i++)
        {
            if (!string.Equals(material.GetSyncMemberName(i), "BlendMode", StringComparison.Ordinal))
                continue;
            if (material.GetSyncMember(i) is Sync<Assets.BlendMode> blend)
                return blend.Value;
        }
        return null;
    }

    // the picture member by name first
    // try these names in order, then fall back to the first texture ref on the material
    private static readonly string[] TextureMemberOrder = { "BaseTexture", "MainTexture" };

    private static IAssetProvider<TextureAsset>? FirstTexture(Component material)
    {
        foreach (var preferred in TextureMemberOrder)
        {
            for (int i = 0; i < material.SyncMemberCount; i++)
            {
                if (!string.Equals(material.GetSyncMemberName(i), preferred, StringComparison.Ordinal))
                    continue;
                if (material.GetSyncMember(i) is AssetRef<TextureAsset> { Target: { } named })
                    return named;
            }
        }

        for (int i = 0; i < material.SyncMemberCount; i++)
        {
            if (material.GetSyncMember(i) is AssetRef<TextureAsset> { Target: { } any })
                return any;
        }
        return null;
    }

    // package world variables sit in a root "World" scope ours lack, so the import root takes that scope
    // an avatar, humanoid at or just under the root, gets none since its "World/" reads target the world its worn in -xlinka
    private static void FinishWorldScope(Slot root)
    {
        foreach (var rig in root.GetComponentsInChildren<HumanoidRig>())
        {
            if (rig.IsHumanoid && (rig.Slot == root || rig.Slot?.Parent == root))
                return;
        }
        foreach (var scope in root.GetComponents<Components.Variables.VariableScope>())
        {
            if (scope.ScopeName.Value == "World")
                return;
        }
        // named lookups only, a variable with no scope in its path binds to the nearest unnamed scope, never this one
        var world = root.AttachComponent<Components.Variables.VariableScope>();
        world.ScopeName.Value = "World";
        world.DirectBindingOnly.Value = true;
    }

    // "Equip Avatar" only appears where the context menu finds an AvatarForm, the package marker has no counterpart
    private static void FinishAvatar(Slot root, DataTreeDictionary objectNode, BuildContext context)
    {
        HumanoidRig? rig = null;
        foreach (var candidate in root.GetComponentsInChildren<HumanoidRig>())
        {
            if (candidate.IsHumanoid)
            {
                rig = candidate;
                break;
            }
        }

        var avatar = rig?.Slot;
        if (rig == null || avatar == null || avatar.IsDestroyed)
            return;
        var skeleton = avatar.GetComponentInChildren<SkeletonBuilder>();
        if (skeleton == null)
            return;

        // stance = stored default pose, never the saved slot pose, a worn avatar saves its last worn frame
        // no stored pose = keep the saved one. bind pose is no substitute, the digitigrade bend lives in the
        // difference -xlinka
        int stanceBones = 0;
        var storedStance = FindStoredStance(objectNode, index =>
            index >= 0 && index < context.Types.Count ? context.Types[index].SimpleName : null);
        if (storedStance != null)
        {
            stanceBones = RestoreStoredStance(storedStance, id =>
                context.ById.TryGetValue(id, out var element) && element is Slot slot && !slot.IsDestroyed ? slot : null);
            int filled = FillRigFromStance(storedStance, rig, id =>
                context.ById.TryGetValue(id, out var element) && element is Slot slot && !slot.IsDestroyed ? slot : null);
            if (filled > 0)
                Logger.Log($"Package import: {filled} rig bone(s) the rig table left empty taken from the IK worker's references");
        }

        SoftenAvatarColliders(avatar, context);

        if (avatar.GetComponent<AvatarForm>() == null)
            avatar.AttachComponent<AvatarForm>();

        // quadruped gets decided here, else humanoid facing and reference placement and no quadruped rig until equip -xlinka
        var quadrupedIk = Components.Avatar.QuadrupedIK.TryAttachFor(avatar, skeleton, rig);
        // a taurs top half is a person so hands, references and tool anchors as for two legs
        if (quadrupedIk == null || quadrupedIk.WearsHands)
        {
            // the package keys its bones explicitly so an offset eye pivot is no reason to swap the whole rig, report only - xlinka
            rig.ValidateLimbSides(skeleton, reportOnly: true);

            rig.DetectHandRigs();

            // proxies are saved at the wearers last tracked pose off the bones, reseat before any read
            int proxies = ReseatPoseProxies(avatar, rig);
            if (proxies > 0)
                Logger.Debug($"Package import: {proxies} pose prox{(proxies == 1 ? "y" : "ies")} re-seated on the stance bones");

            // facing first, then references. equip resets the root to identity, a ref baked against a stale frame
            // wears the avatar yawed off the user's forward
            AvatarCalibration.AlignAvatarFacing(avatar, rig);
            // the rig front measured off the stance the way a model import stores it -xlinka
            rig.GuessForwardFlipped();
            // feet and pelvis off, opt-in for full-body tracking. placed by default a 3-point user gets targets never set
            AvatarCalibration.AutoPlaceReferences(avatar, rig, feet: false, pelvis: false);
            ReadToolAnchors(avatar, rig, context);
        }

        var headOverride = AvatarCalibration.EnsureHeadViewOverride(avatar, rig);

        var grab = avatar.GetComponent<Grabbable>() ?? avatar.AttachComponent<Grabbable>();
        grab.BlockWhenWorn.Value = true;

        context.Result.AvatarFinished = true;
        Logger.Log($"Package import: avatar ready to equip - {(quadrupedIk != null ? "QUADRUPED, " : "")}{rig.Bones.Count} rig bones"
                 + (rig.TryGetBone(Lumora.Core.Input.BodyNode.LeftEye) != null || rig.TryGetBone(Lumora.Core.Input.BodyNode.RightEye) != null
                     ? ", eyes mapped" : ", no eye bones")
                 + (stanceBones > 0 ? $", stance restored from the stored default pose ({stanceBones} bones)" : ", no stored stance, saved pose kept")
                 + (headOverride != null ? $", head hidden from the wearer via '{headOverride.Slot?.SlotName.Value}'" : ", no head bone to hide")
                 + $", {context.Result.CollidersSoftened} collider(s) made query-only");
    }

    // tool and grab points can sit anywhere on the hand as slots under the hand bone. position is kept
    // rotation isn't, it's measured against the creator's hand reference, not our grip
    private const float ToolPointPastFingers = 1.25f;

    private static void ReadToolAnchors(Slot avatar, HumanoidRig rig, BuildContext context)
    {
        foreach (var (slot, data) in context.ToolAnchors)
        {
            var left = rig.TryGetBone(Lumora.Core.Input.BodyNode.LeftHand);
            var right = rig.TryGetBone(Lumora.Core.Input.BodyNode.RightHand);
            bool onLeft = left != null && slot.IsDescendantOf(left);
            bool onRight = right != null && slot.IsDescendantOf(right);
            if (onLeft == onRight)
                continue;
            string point = ((data.TryGetNode("AnchorPoint") as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value?.ToString() ?? string.Empty;
            AvatarReferenceKind kind = point switch
            {
                "Tool" or "Tooltip" => onLeft ? AvatarReferenceKind.LeftHandToolAnchor : AvatarReferenceKind.RightHandToolAnchor,
                "GrabArea" => onLeft ? AvatarReferenceKind.LeftHandGrabAnchor : AvatarReferenceKind.RightHandGrabAnchor,
                _ => AvatarReferenceKind.None,
            };
            if (kind == AvatarReferenceKind.None)
                continue;
            var reference = avatar.FindChild("AvatarReferences", recursive: false)?.FindChild(kind.ToString(), recursive: false);
            if (reference == null || reference.IsDestroyed)
                continue;
            float3 place = slot.GlobalPosition;
            if (point != "GrabArea")
            {
                // keep the creators side of the hand not the depth, a point left where the setup tool put it stops
                // short of the fingers on most hands
                // depth runs from the fingertips, just measured into the reference, to a little past them
                var hand = onLeft ? left! : right!;
                float3 forward = reference.GlobalRotation * float3.Backward;
                float reach = float3.Dot(reference.GlobalPosition - hand.GlobalPosition, forward);
                float along = float3.Dot(place - hand.GlobalPosition, forward);
                place += forward * (System.Math.Clamp(along, reach, reach * ToolPointPastFingers) - along);
            }
            reference.GlobalPosition = place;
        }
    }

    // AvatarAssembler adds index fingertip probes on equip so imported duplicates would press twice - xlinka
    private static void FinishTouchTips(Slot root, BuildContext context)
    {
        if (context.TouchTips.Count == 0)
            return;
        HumanoidRig? rig = null;
        foreach (var candidate in root.GetComponentsInChildren<HumanoidRig>())
        {
            if (candidate.IsHumanoid)
            {
                rig = candidate;
                break;
            }
        }
        var fingertips = new List<Slot>();
        if (rig != null)
        {
            foreach (var side in new[] { Lumora.Core.Input.Chirality.Left, Lumora.Core.Input.Chirality.Right })
            {
                foreach (var segment in new[] { Lumora.Core.Input.FingerSegmentType.Tip, Lumora.Core.Input.FingerSegmentType.Distal,
                             Lumora.Core.Input.FingerSegmentType.Intermediate })
                {
                    var node = Lumora.Core.Input.BodyNodeExtensions.ComposeFinger(Lumora.Core.Input.FingerType.Index, segment, side);
                    if (rig.TryGetBone(node) is { IsDestroyed: false } bone)
                        fingertips.Add(bone);
                }
            }
        }
        var lists = new List<WearerReferences>(root.GetComponentsInChildren<WearerReferences>());
        int ours = 0, kept = 0;
        foreach (var tip in context.TouchTips)
        {
            if (tip.IsDestroyed || tip.Slot == null || tip.Slot.IsDestroyed)
                continue;
            if (OnFingertip(tip.Slot, fingertips))
            {
                tip.Destroy();
                context.Result.ComponentsAttached--;
                context.Result.ComponentsStripped++;
                ours++;
                continue;
            }
            kept++;
            if (!lists.Exists(list => !list.IsDestroyed && list.References.Contains(tip.Owner)))
                tip.Slot.AttachComponent<WearerReferences>().References.Add(tip.Owner);
        }
        Logger.Debug($"Package import: touch points: {ours} on the worn rig's index fingertips left to ours, {kept} kept as the wearer's own");
    }

    // on a fingertip bone or under one
    private static bool OnFingertip(Slot slot, List<Slot> fingertips)
    {
        foreach (var bone in fingertips)
        {
            if (ReferenceEquals(slot, bone) || slot.IsDescendantOf(bone))
                return true;
        }
        return false;
    }

    // order of stored default-pose arrays, entry i belongs to reference i + 1 and root at index 0 has no stored pose
    private static readonly string[] StoredStanceBones =
    {
        "root", "pelvis", "spine", "chest", "neck", "head",
        "leftShoulder", "leftUpperArm", "leftForearm", "leftHand",
        "rightShoulder", "rightUpperArm", "rightForearm", "rightHand",
        "leftThigh", "leftCalf", "leftFoot", "leftToes",
        "rightThigh", "rightCalf", "rightFoot", "rightToes",
    };

    // the IK worker's names for the rig's bones, same order as StoredStanceBones without the root
    private static readonly Lumora.Core.Input.BodyNode[] StoredStanceNodes =
    {
        Lumora.Core.Input.BodyNode.Hips, Lumora.Core.Input.BodyNode.Spine, Lumora.Core.Input.BodyNode.Chest,
        Lumora.Core.Input.BodyNode.Neck, Lumora.Core.Input.BodyNode.Head,
        Lumora.Core.Input.BodyNode.LeftShoulder, Lumora.Core.Input.BodyNode.LeftUpperArm, Lumora.Core.Input.BodyNode.LeftLowerArm, Lumora.Core.Input.BodyNode.LeftHand,
        Lumora.Core.Input.BodyNode.RightShoulder, Lumora.Core.Input.BodyNode.RightUpperArm, Lumora.Core.Input.BodyNode.RightLowerArm, Lumora.Core.Input.BodyNode.RightHand,
        Lumora.Core.Input.BodyNode.LeftUpperLeg, Lumora.Core.Input.BodyNode.LeftLowerLeg, Lumora.Core.Input.BodyNode.LeftFoot, Lumora.Core.Input.BodyNode.LeftToes,
        Lumora.Core.Input.BodyNode.RightUpperLeg, Lumora.Core.Input.BodyNode.RightLowerLeg, Lumora.Core.Input.BodyNode.RightFoot, Lumora.Core.Input.BodyNode.RightToes,
    };

    // a rig table can lose a bone the IK worker still names, a rig with no head draws no face and hides nothing
    // only empty entries get filled, a bone the table names stays - xlinka
    public static int FillRigFromStance(DataTreeDictionary solver, HumanoidRig rig, Func<string, Slot?> resolveSlot)
    {
        if (solver.TryGetNode("BoneReferences") is not DataTreeDictionary references)
            return 0;
        int filled = 0;
        for (int i = 1; i < StoredStanceBones.Length; i++)
        {
            var node = StoredStanceNodes[i - 1];
            if (rig.TryGetBone(node) != null)
                continue;
            if ((references.TryGetNode(StoredStanceBones[i]) as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeValue { Value: string id }
                || id.Length == 0 || PackageMemberMapper.IsNullId(id) || resolveSlot(id) is not { } bone)
                continue;
            rig.Bones.GetOrAdd(node).Target = bone;
            filled++;
        }
        return filled;
    }

    // finds the stored default pose wherever the IK worker sits in the tree
    // the worker is never attached since its a licensed solver, so read the graph directly
    public static DataTreeDictionary? FindStoredStance(DataTreeDictionary node, Func<int, string?> typeNameOf)
    {
        if (node.TryGetNode("Components") is DataTreeNode componentsNode
            && FindWorkerList(componentsNode) is { } workers)
        {
            foreach (var entry in workers)
            {
                if (entry is not DataTreeDictionary worker
                    || worker.TryGetNode("Type") is not DataTreeValue typeValue
                    || typeNameOf(SafeInt(typeValue)) != "VRIK")
                    continue;
                if ((worker.TryGetNode("Data") as DataTreeDictionary)?.TryGetNode("Solver") is DataTreeDictionary solver
                    && solver.TryGetNode("BoneReferences") is DataTreeDictionary)
                    return solver;
            }
        }

        if (node.TryGetNode("Children") is DataTreeList children)
        {
            foreach (var child in children.Children)
            {
                if (child is DataTreeDictionary childNode && FindStoredStance(childNode, typeNameOf) is { } found)
                    return found;
            }
        }
        return null;
    }

    // unreadable stance data leaves the saved pose unchanged - xlinka
    public static int RestoreStoredStance(DataTreeDictionary solver, Func<string, Slot?> resolveSlot)
    {
        if (solver.TryGetNode("BoneReferences") is not DataTreeDictionary references
            || (solver.TryGetNode("defaultLocalPositions") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList positions
            || (solver.TryGetNode("defaultLocalRotations") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList rotations)
        {
            Logger.Warn("Package import: the IK worker carries no stored default pose; saved pose kept");
            return 0;
        }

        int referenceCount = references.Children.Count - (references.ContainsKey("ID") ? 1 : 0);
        if (referenceCount != StoredStanceBones.Length
            || positions.Count != referenceCount - 1 || rotations.Count != referenceCount - 1)
        {
            Logger.Warn($"Package import: stored default pose does not match its bone references "
                      + $"({referenceCount} references, {positions.Count} positions, {rotations.Count} rotations); saved pose kept");
            return 0;
        }

        int written = 0;
        for (int i = 1; i < StoredStanceBones.Length; i++)
        {
            if ((references.TryGetNode(StoredStanceBones[i]) as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeValue { Value: string id }
                || id.Length == 0 || PackageMemberMapper.IsNullId(id))
                continue;
            var bone = resolveSlot(id);
            if (bone == null)
                continue;

            var position = positions[i - 1] is DataTreeList p ? PackageMemberMapper.ReadNumbers(p) : null;
            var rotation = rotations[i - 1] is DataTreeList r ? PackageMemberMapper.ReadNumbers(r) : null;
            if (position is not { Length: >= 3 } || rotation is not { Length: >= 4 })
                continue;

            // stored stance is left-handed like the rest of the package
            bone.LocalPosition.Value = PackageHandedness.Point(new float3(position[0], position[1], position[2]));
            bone.LocalRotation.Value = PackageHandedness.Rotation(new floatQ(rotation[0], rotation[1], rotation[2], rotation[3]));
            written++;
        }

        Logger.Debug($"Package import: stance restored from the stored default pose, {written} bones");
        return written;
    }

    public static int ReseatPoseProxies(Slot avatar, HumanoidRig rig)
    {
        int seated = 0;
        foreach (var driver in avatar.GetComponentsInChildren<AvatarPoseDriver>())
        {
            if (driver.IsDestroyed || driver.Slot == null || driver.Slot.IsDestroyed)
                continue;

            Slot? bone = driver.Node.Value switch
            {
                Lumora.Core.Input.BodyNode.Head => rig.TryGetBone(Lumora.Core.Input.BodyNode.Head),
                Lumora.Core.Input.BodyNode.Hips => rig.TryGetBone(Lumora.Core.Input.BodyNode.Hips),
                Lumora.Core.Input.BodyNode.LeftHand => rig.TryGetBone(Lumora.Core.Input.BodyNode.LeftHand),
                Lumora.Core.Input.BodyNode.RightHand => rig.TryGetBone(Lumora.Core.Input.BodyNode.RightHand),
                Lumora.Core.Input.BodyNode.LeftFoot => rig.TryGetBone(Lumora.Core.Input.BodyNode.LeftToes) ?? rig.TryGetBone(Lumora.Core.Input.BodyNode.LeftFoot),
                Lumora.Core.Input.BodyNode.RightFoot => rig.TryGetBone(Lumora.Core.Input.BodyNode.RightToes) ?? rig.TryGetBone(Lumora.Core.Input.BodyNode.RightFoot),
                _ => null,
            };
            if (bone == null || bone.IsDestroyed)
                continue;

            var proxy = driver.Slot;
            var target = proxy.FindChild("Target", recursive: false);
            if (target == null || target.IsDestroyed)
                continue;

            proxy.GlobalRotation = bone.GlobalRotation * target.LocalRotation.Value.Inverse;
            proxy.GlobalPosition += bone.GlobalPosition - target.GlobalPosition;
            seated++;
        }
        return seated;
    }

    private static void SoftenAvatarColliders(Slot avatar, BuildContext context)
    {
        foreach (var collider in avatar.GetComponentsInChildren<Collider>())
        {
            if (collider.IsDestroyed || collider.Type.Value != Lumora.Core.Physics.ColliderType.Static)
                continue;

            collider.Type.Value = Lumora.Core.Physics.ColliderType.Trigger;
            context.Result.CollidersSoftened++;
        }
    }

    private static void BuildSkeletons(Slot root, BuildContext context)
    {
        // snapshot first, each skeleton mutates the walked hierarchy and live enumeration throws "Collection was modified"
        var pending = new List<SkinnedMeshRenderer>();
        foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (renderer.Skeleton.Target == null && renderer.Bones.Count > 0)
                pending.Add(renderer);
        }

        foreach (var renderer in pending)
        {
            if (renderer.IsDestroyed || renderer.Slot == null)
                continue;

            // a slot listed for several mesh bones goes in once, two skeleton bones on one slot split its name and pose - xlinka
            var bones = new List<Slot>();
            int twice = 0;
            foreach (var bone in renderer.Bones)
            {
                if (bone == null || bone.IsDestroyed)
                    continue;
                if (bones.Contains(bone))
                    twice++;
                else
                    bones.Add(bone);
            }
            if (bones.Count == 0)
                continue;
            if (twice > 0)
                Logger.Debug($"Package import: '{renderer.Slot.SlotName.Value}' lists {twice} bone slots again for other mesh bones, each goes in the skeleton once");

            var rigRoot = Topmost(bones);
            if (rigRoot == null)
                continue;

            // SkeletonHook offset = `inverse(builderSlot.global) * firstBone.Parent.global`, FIRST BONE ADDED not
            // RootBone
            // builder anywhere but right under the root bone's parent = non-identity offset and the skin shifts off
            // its bones ffs -xlinka
            var skeletonParent = rigRoot.Parent ?? NearestShared(renderer.Slot, rigRoot) ?? rigRoot;
            var holder = skeletonParent.AddSlot("Skeleton");
            var builder = holder.AttachComponent<SkeletonBuilder>();

            builder.ClearBones();
            builder.RootBone.Target = rigRoot;

            // parents before children, the skeleton builds in order and a bone needs its parent added first
            bones.Sort((a, b) => Depth(a).CompareTo(Depth(b)));

            // rest from the meshs bind poses not slot transforms, skinning needs global rest as the exact inverse of
            // bind
            // globalRest = bind^-1, localRest = bind_parent * bind^-1. a bone the mesh doesnt bind uses its slot
            // transform -xlinka
            var binds = BindPosesFor(renderer, context);
            var boneSet = new HashSet<Slot>(bones);

            // POSITION, NOT NAME. renderer.Bones[i] is the meshs bone i, the name table is only for unequal lengths
            var bindByBone = new Dictionary<Slot, float4x4>();
            var picked = new Dictionary<Slot, int>();
            var order = BindOrderFor(renderer, context);
            if (order != null)
            {
                int limit = System.Math.Min(order.Length, renderer.Bones.Count);
                for (int i = 0; i < limit; i++)
                {
                    var bone = renderer.Bones[i];
                    if (bone == null || bone.IsDestroyed)
                        continue;
                    // a slot listed twice takes the bind of the mesh bone named after it, so a spare bone parked on the
                    // slot never sets its rest or name, failing that the last one wins - xlinka
                    if (picked.TryGetValue(bone, out int had) && BindNamesSlot(binds, order[had], bone) && !BindNamesSlot(binds, order[i], bone))
                        continue;
                    picked[bone] = i;
                    bindByBone[bone] = order[i];
                }
                if (order.Length != renderer.Bones.Count)
                {
                    Logger.Warn($"Package import: '{renderer.Slot.SlotName.Value}' binds {renderer.Bones.Count} bones "
                              + $"but its mesh carries {order.Length}; the overlap is paired by position, "
                              + "the rest fall back to names.");
                }
            }

            bool TryBind(Slot? bone, out float4x4 bind)
            {
                bind = default;
                if (bone == null)
                    return false;
                if (bindByBone.TryGetValue(bone, out bind))
                    return true;
                return binds != null && binds.TryGetValue(bone.SlotName.Value, out bind);
            }

            var skeletonNames = SkeletonNamesAsMeshBinds(bones, renderer, order, binds, picked);

            foreach (var bone in bones)
            {
                float4x4 rest;
                string boneName = skeletonNames.GetValueOrDefault(bone, bone.SlotName.Value);

                if (TryBind(bone, out var bind))
                {
                    var parentBone = NearestBoneAncestor(bone, boneSet);
                    if (TryBind(parentBone, out var parentBind))
                        rest = parentBind * bind.Inverse;
                    else
                        rest = bind.Inverse;
                }
                else
                {
                    rest = float4x4.Translate(bone.LocalPosition.Value)
                         * float4x4.Rotate(bone.LocalRotation.Value)
                         * float4x4.Scale(bone.LocalScale.Value);
                }

                builder.AddBone(boneName, bone, rest);
            }

            builder.IsBuilt.Value = true;
            builder.BoneHierarchyChanged = true;
            renderer.Skeleton.Target = builder;

            context.Result.SkeletonsBuilt++;
            Logger.Debug($"Package import: skeleton for '{renderer.Slot.SlotName.Value}' - {bones.Count} bones, "
                     + $"root '{rigRoot.SlotName.Value}' under '{skeletonParent.SlotName.Value}'"
                     + $", {bindByBone.Count}/{bones.Count} rests from bind poses by position"
                     + (binds != null ? string.Empty : ", no bind table"));
        }
    }

    private static Dictionary<string, float4x4>? BindPosesFor(SkinnedMeshRenderer renderer, BuildContext context)
        => MeshUrlOf(renderer) is string url ? context.MeshBindPoses.GetValueOrDefault(url) : null;

    // same table in mesh bone ORDER, parallel to renderer.Bones
    private static float4x4[]? BindOrderFor(SkinnedMeshRenderer renderer, BuildContext context)
        => MeshUrlOf(renderer) is string url ? context.MeshBindOrder.GetValueOrDefault(url) : null;

    // skin binds by mesh bone name and the package by position, so a renamed or reordered slot drags verts off
    // somewhere stupid
    // a bone that would bind wrong takes the meshs name unless two bones would share it -xlinka
    private static Dictionary<Slot, string> SkeletonNamesAsMeshBinds(List<Slot> bones, SkinnedMeshRenderer renderer,
        float4x4[]? order, Dictionary<string, float4x4>? binds, Dictionary<Slot, int> picked)
    {
        var names = new Dictionary<Slot, string>();
        foreach (var bone in bones)
            names[bone] = bone.SlotName.Value;
        if (order == null || binds == null)
            return names;

        var meshNames = new Dictionary<Slot, string>();
        int limit = System.Math.Min(order.Length, renderer.Bones.Count);
        for (int i = 0; i < limit; i++)
        {
            var bone = renderer.Bones[i];
            if (bone == null || bone.IsDestroyed || (picked.TryGetValue(bone, out int at) && at != i))
                continue;
            string? found = null;
            bool alike = false;
            foreach (var (name, pose) in binds)
            {
                if (pose != order[i])
                    continue;
                alike = found != null;
                found = name;
                if (alike)
                    break;
            }
            if (found != null && !alike)
                meshNames[bone] = found;
        }

        var bySlotName = new Lumora.Core.Assets.BoneNameMatcher();
        for (int b = 0; b < bones.Count; b++)
            bySlotName.Add(bones[b].SlotName.Value, b);
        for (int b = 0; b < bones.Count; b++)
        {
            var bone = bones[b];
            if (!meshNames.TryGetValue(bone, out var meshName) || meshName == bone.SlotName.Value)
                continue;
            if (!bySlotName.TryResolve(meshName, out int lands, out _) || !ReferenceEquals(bones[lands], bone))
                names[bone] = meshName;
        }

        bool undone = true;
        while (undone)
        {
            undone = false;
            var uses = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var name in names.Values)
                uses[name] = uses.GetValueOrDefault(name) + 1;
            foreach (var bone in bones)
            {
                if (names[bone] != bone.SlotName.Value && uses[names[bone]] > 1)
                {
                    names[bone] = bone.SlotName.Value;
                    undone = true;
                }
            }
        }
        int renamed = 0;
        foreach (var (bone, name) in names)
            if (name != bone.SlotName.Value)
                renamed++;
        if (renamed > 0)
            Logger.Debug($"Package import: {renamed} bones of '{renderer.Slot.SlotName.Value}' named as its mesh names them");
        return names;
    }

    private static bool BindNamesSlot(Dictionary<string, float4x4>? binds, float4x4 pose, Slot bone)
    {
        if (binds == null)
            return false;
        string slot = Lumora.Core.Assets.BoneNameMatcher.Normalize(bone.SlotName.Value);
        foreach (var (name, bind) in binds)
        {
            if (bind == pose && Lumora.Core.Assets.BoneNameMatcher.Normalize(name) == slot)
                return true;
        }
        return false;
    }

    private static string? MeshUrlOf(SkinnedMeshRenderer renderer)
        => ((renderer.MeshAsset.Target as StaticAssetProvider<MeshDataAsset>)?.URL.Value)?.OriginalString;

    private static Slot? NearestBoneAncestor(Slot bone, HashSet<Slot> bones)
    {
        for (var walk = bone.Parent; walk != null; walk = walk.Parent)
        {
            if (bones.Contains(walk))
                return walk;
        }
        return null;
    }

    private static Slot? Topmost(List<Slot> bones)
    {
        Slot? best = null;
        int bestDepth = int.MaxValue;
        foreach (var bone in bones)
        {
            int depth = Depth(bone);
            if (depth < bestDepth)
            {
                bestDepth = depth;
                best = bone;
            }
        }
        return best;
    }

    private static Slot? NearestShared(Slot? a, Slot? b)
    {
        if (a == null || b == null)
            return null;

        var ancestors = new HashSet<Slot>();
        for (var walk = a; walk != null; walk = walk.Parent)
            ancestors.Add(walk);
        for (var walk = b; walk != null; walk = walk.Parent)
        {
            if (ancestors.Contains(walk))
                return walk;
        }
        return null;
    }

    private static int Depth(Slot slot)
    {
        int depth = 0;
        for (var walk = slot?.Parent; walk != null; walk = walk.Parent)
            depth++;
        return depth;
    }

    private static void LogRendererWiring(Slot root)
    {
        int renderers = 0, withMesh = 0, withMaterial = 0;
        int skinned = 0, skinnedWithMesh = 0, skinnedWithBones = 0;

        // one walk for the whole report, sorted by kind
        var everything = new List<Component>();
        root.GetComponentsInChildren(everything);
        var meshRenderers = new List<MeshRenderer>();
        var skinnedRenderers = new List<SkinnedMeshRenderer>();
        var materials = new List<MaterialProvider>();
        var lights = new List<Light>();
        foreach (var component in everything)
        {
            switch (component)
            {
                case MeshRenderer mesh: meshRenderers.Add(mesh); break;
                case SkinnedMeshRenderer skin: skinnedRenderers.Add(skin); break;
                case MaterialProvider material: materials.Add(material); break;
                case Light light: lights.Add(light); break;
            }
        }

        foreach (var renderer in meshRenderers)
        {
            renderers++;
            if (renderer.Mesh.Target != null) withMesh++;
            if (renderer.Materials.Count > 0) withMaterial++;
        }
        foreach (var renderer in skinnedRenderers)
        {
            skinned++;
            if (renderer.MeshAsset.Target != null) skinnedWithMesh++;
            if (renderer.Bones.Count > 0) skinnedWithBones++;
        }

        Logger.Debug($"Package import: {withMesh}/{renderers} mesh renderers have a mesh, {withMaterial} have a material; "
                 + $"{skinnedWithMesh}/{skinned} skinned renderers have a mesh, {skinnedWithBones} have bones");

        foreach (var renderer in meshRenderers)
        {
            if (renderer.Mesh.Target != null)
                continue;
            Logger.Warn($"Package import: renderer '{PathOf(renderer.Slot)}' has NO MESH; "
                      + $"it has {renderer.Materials.Count} material(s) and will draw nothing");
        }

        // canvas chunk renderers arent the packages, filled at layout, under an inactive slot only when it comes on -xlinka
        foreach (var renderer in meshRenderers)
        {
            if (renderer.Mesh.Target == null || renderer.Materials.Count > 0 || renderer.Mesh.Target is Helio.UI.LocalMeshSource)
                continue;
            Logger.Warn($"Package import: renderer '{PathOf(renderer.Slot)}' has mesh "
                      + $"{renderer.Mesh.Target.GetType().Name} but NO material; it would draw as an "
                      + "untextured grey default, so it is left hidden");
        }

        foreach (var material in materials)
        {
            if (material == null || material.IsDestroyed)
                continue;
            string alpha = "n/a";
            string cull = "n/a";
            var type = material.GetType();
            if (type.GetField("AlphaMode")?.GetValue(material) is Sync<AlphaMode> am)
                alpha = am.Value.ToString();
            else if (type.GetField("BlendMode")?.GetValue(material) is Sync<Assets.BlendMode> bm)
                alpha = bm.Value.ToString();
            if (type.GetField("Culling")?.GetValue(material) is Sync<Culling> cu)
                cull = cu.Value.ToString();
            Logger.Debug($"Package import: material '{material.Slot?.SlotName.Value}' {type.Name} "
                     + $"alpha={alpha} culling={cull}");
        }

        AuditRenderers(meshRenderers, materials);
        AuditLights(lights);
    }

    private static void AuditLights(List<Light> lights)
    {
        if (!Logger.EnableDebug)
            return;
        foreach (var light in lights)
        {
            if (light == null || light.IsDestroyed)
                continue;

            var c = light.LightColor.Value;
            // log scale too, light range is LOCAL so a lamp under a scaled bone chain has an effective range its own
            // numbers dont show
            var scale = light.Slot?.GlobalScale ?? Lumora.Core.Math.float3.One;

            Logger.Debug($"LIGHT: '{PathOf(light.Slot)}' type={light.Type.Value}"
                     + $" colour={c.r:0.##},{c.g:0.##},{c.b:0.##}"
                     + $" intensity={light.Intensity.Value:0.###}"
                     + $" range={light.Range.Value:0.##}"
                     + $" spotAngle={light.SpotAngle.Value:0.#}(full)"
                     + $" shadows={light.Shadows.Value}"
                     + $" enabled={light.Enabled}"
                     + $" scale={scale.x:0.###},{scale.y:0.###},{scale.z:0.###}"
                     + $" effectiveRange={light.Range.Value * System.Math.Max(scale.x, System.Math.Max(scale.y, scale.z)):0.###}");
        }
    }

    private static void AuditRenderers(List<MeshRenderer> renderers, List<MaterialProvider> materials)
    {
        if (!Logger.EnableDebug)
            return;
        var owners = new Dictionary<MaterialAsset, MaterialProvider>();
        foreach (var provider in materials)
        {
            if (provider == null || provider.IsDestroyed)
                continue;
            var asset = provider.Asset;
            if (asset != null)
                owners[asset] = provider;
        }

        // a scene of tens of thousands spent most of a bloody second logging lines past the first few hundred -xlinka
        int listed = 0, unlisted = 0;
        foreach (var renderer in renderers)
        {
            if (renderer == null || renderer.IsDestroyed || renderer.Slot == null)
                continue;
            if (listed >= AuditLineLimit)
            {
                unlisted++;
                continue;
            }
            listed++;

            var scale = renderer.Slot.GlobalScale;
            bool mirrored = scale.x * scale.y * scale.z < 0f;

            var line = new StringBuilder();
            line.Append("RENDER: '").Append(PathOf(renderer.Slot)).Append("'");
            line.Append(" mesh=").Append(renderer.Mesh.Target?.GetType().Name ?? "NULL");
            line.Append(" scale=").Append($"{scale.x:0.###},{scale.y:0.###},{scale.z:0.###}");
            if (mirrored)
                line.Append(" MIRRORED");
            line.Append(" mats=").Append(renderer.Materials.Count);

            for (int i = 0; i < renderer.Materials.Count; i++)
            {
                var asset = renderer.Materials.GetElement(i).Target?.Asset;
                line.Append(" [").Append(i).Append("] ");
                if (asset == null)
                {
                    line.Append("NULL");
                    continue;
                }
                if (!owners.TryGetValue(asset, out var provider) || provider == null)
                {
                    line.Append("orphan-asset");
                    continue;
                }
                line.Append(DescribeMaterial(provider));
            }

            Logger.Debug(line.ToString());
        }
        if (unlisted > 0)
            Logger.Debug($"RENDER: {unlisted} more renderers not listed");
    }

    private const int AuditLineLimit = 256;

    private static string DescribeMaterial(MaterialProvider provider)
    {
        var type = provider.GetType();
        var text = new StringBuilder(type.Name);

        if (type.GetField("BlendMode")?.GetValue(provider) is Sync<Assets.BlendMode> bm)
            text.Append(" blend=").Append(bm.Value);
        else if (type.GetField("AlphaMode")?.GetValue(provider) is Sync<AlphaMode> am)
            text.Append(" blend=").Append(am.Value);

        if (type.GetField("BaseColor")?.GetValue(provider) is Sync<colorHDR> albedo)
        {
            var c = albedo.Value;
            text.Append(" tint=").Append($"{c.r:0.##},{c.g:0.##},{c.b:0.##},{c.a:0.##}");
            if (c.r > 1f || c.g > 1f || c.b > 1f)
                text.Append("(HDR>1)");
        }

        if (type.GetField("BaseTexture")?.GetValue(provider) is IAssetRef tex)
            text.Append(" baseTex=").Append(tex.Target != null ? "set" : "NONE");

        text.Append(provider.IsAssetAvailable ? " ready" : " NOTREADY");

        var asset = provider.Asset;
        if (asset != null && asset.HasTexturesStillArriving)
            text.Append(" NOTONGPU=").Append(asset.TexturesStillArriving);

        return text.ToString();
    }

    // unset isn't loading, so a lost albedo link passes readiness -xlinka
    private static void LogMaterialReferences(Slot root, BuildContext context)
    {
        int materials = 0, wired = 0, dangling = 0, empty = 0, pending = 0;

        foreach (var material in root.GetComponentsInChildren<MaterialProvider>())
        {
            if (material == null || material.IsDestroyed)
                continue;
            materials++;
            string owner = $"'{material.Slot?.SlotName.Value}' {material.GetType().Name}";

            for (int i = 0; i < material.SyncMemberCount; i++)
            {
                if (material.GetSyncMember(i) is not IAssetRef reference)
                    continue;
                string member = material.GetSyncMemberName(i);

                if (reference is ISyncRef syncRef && context.RefFailures.TryGetValue(syncRef, out var why))
                {
                    dangling++;
                    Logger.Warn($"MATREF: {owner}.{member} -> DANGLING: {why}");
                    continue;
                }

                var target = reference.Target;
                if (target == null)
                {
                    empty++;
                    Logger.Debug($"MATREF: {owner}.{member} -> empty (authored null)");
                    continue;
                }

                wired++;
                string state;
                string url = "";
                if (target is IUrlAssetProvider urlProvider)
                {
                    if (urlProvider.IsLoadPending)
                        pending++;
                    url = " url=" + (urlProvider.SourceUrl?.ToString() ?? "<none>");
                    state = target is StaticAssetProvider<TextureAsset> texture ? texture.LoadStateDescription
                        : target is StaticAssetProvider<CubemapAsset> cubemap ? cubemap.LoadStateDescription
                        : urlProvider.IsLoadPending ? "pending" : "ready";
                }
                else
                {
                    state = target.IsAssetAvailable ? "available (procedural)" : "not built yet (procedural)";
                }

                var targetComponent = target as Component;
                string home = targetComponent?.Slot != null ? $" on '{PathOf(targetComponent.Slot)}'" : "";
                Logger.Debug($"MATREF: {owner}.{member} -> {target.GetType().Name} [{state}]{url}{home}");
            }
        }

        Logger.Debug($"MATREF: summary - {materials} materials, {wired} asset refs wired ({pending} still loading at import end), "
                 + $"{dangling} dangling, {empty} authored empty");
    }

    private static string ShortId(string id) => id.Length > 12 ? id[..12] : id;

    private static string PathOf(Slot? slot)
    {
        if (slot == null)
            return "(none)";
        var parts = new System.Collections.Generic.List<string>();
        for (var s = slot; s != null && parts.Count < 12; s = s.Parent)
            parts.Add(s.SlotName.Value ?? "?");
        parts.Reverse();
        return string.Join("/", parts);
    }

    private sealed class BuildContext
    {
        public readonly World World;
        public readonly List<PackageTypeMap.Resolution> Types;
        public readonly Dictionary<string, Uri> AssetUrls;
        public readonly PackageImportResult Result;

        public readonly Dictionary<string, IWorldElement> ById = new(StringComparer.OrdinalIgnoreCase);

        // package type names and what its node graphs need kept, nodes, slots, members
        public readonly List<string> TypeNames = new();
        public readonly PackageNodeInput Graphs = new();
        public readonly List<PendingLink> Links = new();
        public readonly List<PendingRef> RefLinks = new();

        public readonly Dictionary<ISyncRef, string> RefFailures = new(ReferenceEqualityComparer.Instance);

        public readonly Dictionary<string, DataTreeDictionary> PassThrough = new(StringComparer.OrdinalIgnoreCase);

        public readonly Dictionary<string, string> PassThroughTypes = new(StringComparer.OrdinalIgnoreCase);

        // sprite id -> texture id, ours take the texture where the package takes a sprite
        public readonly Dictionary<string, string> SpriteTextures = new(StringComparer.OrdinalIgnoreCase);

        // package submenu components, the ring a menu entry opens, with their slots
        public readonly List<(Slot Slot, DataTreeDictionary Data)> Submenus = new();

        // package files and the bytes beside them, and every menu entry with its stored press, see KeepStoredObjectsAsync
        public readonly List<(Slot Slot, string Type, DataTreeDictionary Data)> StoredFiles = new();
        public readonly List<(Components.UI.ContextMenuEntry Entry, DataTreeDictionary Data)> MenuEntries = new();

        // package body builder, locomotions land as WorldLocomotions and the rest on the AvatarAssembler beside it
        public readonly List<(Slot Slot, DataTreeDictionary Data)> Builders = new();

        public readonly List<(Slot Slot, string Type, DataTreeDictionary Data)> Locomotion = new();

        public readonly List<(Slot Slot, string Type, DataTreeDictionary Data)> Benches = new();

        public readonly List<(Slot Slot, string Type, DataTreeDictionary Data)> TemplateLists = new();

        // package tool and grab points, read after the avatar's references are placed
        public readonly List<(Slot Slot, DataTreeDictionary Data)> ToolAnchors = new();

        // touch points come in as fingertip probes, which ones sit on the rig's fingertips is only known once the rig is built
        public readonly List<Components.Touch.FingertipProbe> TouchTips = new();

        public readonly List<(Helio.UI.Canvas Canvas, DataTreeDictionary Data)> Canvases = new();

        // converted mesh bounds by local asset url, for sizing LOD groups
        public readonly Dictionary<string, BoundingBox> MeshBounds = new(StringComparer.OrdinalIgnoreCase);

        public readonly List<(LodGroup Group, DataTreeDictionary Data)> LodGroups = new();

        // saved version per package type by simple name, missing from the table = version 0
        public readonly Dictionary<string, int> TypeVersions = new(StringComparer.Ordinal);

        // components whose package colour closes over our plain color, see PlainColourComponents
        public Dictionary<string, Type> PlainColours = new(StringComparer.OrdinalIgnoreCase);

        // package scales light range by the slot's world scale
        public readonly List<Light> Lights = new();

        public readonly List<(Components.Assets.FontProvider Provider, DataTreeDictionary Data)> FontChains = new();

        public readonly List<(Components.ParticleSystem System, DataTreeDictionary Data)> ParticleSystems = new();

        // bind poses per converted mesh, keyed by local asset url
        // captured at decode, the skeleton gets built before the provider finishes loading the asset back
        public readonly Dictionary<string, float4x4[]> MeshBindOrder =
            new(StringComparer.OrdinalIgnoreCase);

        public readonly Dictionary<string, Dictionary<string, float4x4>> MeshBindPoses =
            new(StringComparer.OrdinalIgnoreCase);

        public readonly Dictionary<string, string[]> MeshShapeNames = new(StringComparer.OrdinalIgnoreCase);

        public readonly List<(VisemeWeightDriver Driver, DataTreeDictionary Data)> Visemes = new();
        public readonly List<DataTreeDictionary> NamedShapeDrivers = new();

        // face tracking onto named mouth shapes and package eye parts, read into our face drivers
        public readonly List<(MouthExpressionDriver Driver, DataTreeDictionary Data)> Expressions = new();
        public readonly List<(string Type, DataTreeDictionary Data)> EyeParts = new();

        // Stopwatch timestamp where this frame's world thread budget runs out
        public long FrameEnd;

        public BuildContext(World world, List<PackageTypeMap.Resolution> types,
            Dictionary<string, Uri> assetUrls, PackageImportResult result)
        {
            World = world;
            Types = types;
            AssetUrls = assetUrls;
            Result = result;
        }
    }

    private readonly struct PendingLink
    {
        public readonly Component Owner;
        public readonly object List;
        public readonly string TargetId;

        public PendingLink(Component owner, object list, string targetId)
        {
            Owner = owner;
            List = list;
            TargetId = targetId;
        }
    }

    // SyncRefList<T>.Add(T) and SyncAssetList<A>.Add(IAssetProvider<A>) differ, pick whichever public Add takes this target
    private static bool AppendToList(object list, IWorldElement target)
    {
        foreach (var method in list.GetType().GetMethods())
        {
            if (method.Name != "Add")
                continue;
            var parameters = method.GetParameters();
            if (parameters.Length != 1)
                continue;
            if (!parameters[0].ParameterType.IsInstanceOfType(target))
                continue;
            method.Invoke(list, new object[] { target });
            return true;
        }
        return false;
    }

    private static bool AppendEmptySlot(object list)
    {
        // by hand since SyncAssetList declares its own Add(IAssetProvider<A>) and reflection stops at the first level
        // declaring a name, so Add() with no arguments returns bloody null on these lists
        for (var level = list.GetType(); level != null; level = level.BaseType)
        {
            foreach (var method in level.GetMethods(System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (method.Name != "Add" || method.GetParameters().Length != 0 || method.ReturnType == typeof(void))
                    continue;
                method.Invoke(list, null);
                return true;
            }
        }
        return false;
    }

    private readonly struct PendingRef
    {
        public readonly ISyncRef Reference;
        public readonly string TargetId;

        public PendingRef(ISyncRef reference, string targetId)
        {
            Reference = reference;
            TargetId = targetId;
        }
    }

    private static async Task ResolveLinksAsync(BuildContext context)
    {
        // TrySet refuses a wrong-type target, a mismatch is one silent skip, no exception
        var toMembers = new List<PendingRef>();
        foreach (var pending in context.RefLinks)
        {
            if (ShareSpent(context))
            {
                await WorldContext.NextUpdate();
                NewShare(context);
            }
            // holder component got pruned after it was read
            if (pending.Reference is Lumora.Core.Networking.Sync.SyncElement { IsDisposed: true })
                continue;
            var target = context.SpriteTextures.TryGetValue(pending.TargetId, out var texture)
                && !pending.Reference.TargetType.IsAssignableFrom(typeof(Helio.UI.Sprite))
                && context.ById.TryGetValue(texture, out var drawn) ? drawn : null;
            if (target == null && !context.ById.TryGetValue(pending.TargetId, out target))
            {
                if (context.Graphs.Members.ContainsKey(pending.TargetId))
                {
                    toMembers.Add(pending);
                    continue;
                }
                context.Result.ReferencesDangling++;
                context.RefFailures[pending.Reference] = $"target {ShortId(pending.TargetId)} was never built (stripped, skipped or on a dropped slot)";
                continue;
            }
            if (target.IsDestroyed)
            {
                context.Result.ReferencesDangling++;
                context.RefFailures[pending.Reference] = $"target {ShortId(pending.TargetId)} ({target.GetType().Name}) was built and then destroyed (pruned slot)";
                continue;
            }
            try
            {
                target = VolumeTwinFor(target, pending.Reference.TargetType);
                if (pending.Reference.TrySet(target))
                {
                    context.Result.ReferencesResolved++;
                }
                else
                {
                    context.Result.ReferencesDangling++;
                    context.RefFailures[pending.Reference] = $"target {ShortId(pending.TargetId)} is a {target.GetType().Name}, which this reference does not accept";
                }
            }
            catch (Exception ex)
            {
                context.Result.ReferencesDangling++;
                context.RefFailures[pending.Reference] = $"target {ShortId(pending.TargetId)} threw on assignment: {ex.Message}";
            }
        }

        var cleared = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var gaps = new Dictionary<string, int>(StringComparer.Ordinal);
        int listStale = 0;
        void Gap(PendingLink link, string why)
        {
            string key = $"{link.Owner.GetType().Name}.{(link.List as Lumora.Core.Networking.Sync.ISyncMember)?.Name ?? "?"}[]: {why}";
            gaps[key] = gaps.GetValueOrDefault(key) + 1;
        }
        foreach (var link in context.Links)
        {
            if (ShareSpent(context))
            {
                await WorldContext.NextUpdate();
                NewShare(context);
            }
            if (link.Owner.IsDestroyed)
                continue;
            if (cleared.Add(link.List))
            {
                try { link.List.GetType().GetMethod("Clear", Type.EmptyTypes)?.Invoke(link.List, null); } catch { }
            }
            if (link.TargetId == PackageMemberMapper.EmptyEntry)
            {
                try { AppendEmptySlot(link.List); } catch { }
                continue;
            }
            if (!context.ById.ContainsKey(link.TargetId) && context.Graphs.Members.ContainsKey(link.TargetId)
                && ListTargetType(link.List) is { } held && HoldsWholeThings(held))
            {
                listStale++;
                try { AppendEmptySlot(link.List); } catch { }
                continue;
            }
            // a list entry naming a field, what a text format reads, maps to our member same as a single field ref
            // one with no counterpart keeps its place so later entries keep their index
            if (!context.ById.ContainsKey(link.TargetId) && context.Graphs.Members.TryGetValue(link.TargetId, out var field))
            {
                var member = field.Owner.IsDestroyed ? null : PackageNodeIndex.MemberOf(field.Owner, field.Member, field.Index, field.Within)
                    ?? (field.Within == null ? PackageMemberMapper.DriveTargetOf(field.Owner, field.Member, field.Index) : null);
                bool landed = false;
                try { landed = member != null && AppendToList(link.List, member); } catch { }
                if (landed)
                {
                    context.Result.ReferencesResolved++;
                    continue;
                }
                context.Result.ReferencesDangling++;
                Gap(link, member == null ? $"field {field.Member} of {field.Owner.GetType().Name} has no counterpart here"
                    : $"field {field.Member} is a {member.GetType().Name}, which this list does not take");
                try { AppendEmptySlot(link.List); } catch { }
                continue;
            }
            if (!context.ById.TryGetValue(link.TargetId, out var target) || target.IsDestroyed)
            {
                context.Result.ReferencesDangling++;
                Gap(link, target == null ? "target was never built (stripped, skipped or on a dropped slot)" : "target was built and then destroyed (pruned slot)");

                // A GAP IN A MATERIAL LIST IS NOT THE SAME AS A SHORTER LIST
                // materials match submeshes by position, skip one and every later material shifts and its all fucked,
                // so leave an empty slot -xlinka
                try { AppendEmptySlot(link.List); } catch { }
                continue;
            }

            try
            {
                if (AppendToList(link.List, target))
                    context.Result.ReferencesResolved++;
                else
                {
                    context.Result.ReferencesDangling++;
                    Gap(link, $"target is a {target.GetType().Name}, which this list does not take");
                    try { AppendEmptySlot(link.List); } catch { }
                }
            }
            catch
            {
                context.Result.ReferencesDangling++;
                Gap(link, "target threw on assignment");
            }
        }
        foreach (var (key, count) in gaps)
            Logger.Debug($"Package import: dangling x{count} {key}");
        if (listStale > 0)
            Logger.Debug($"Package import: {listStale} list entr(ies) stored naming a field; empty in the package too");

        // field refs next, driver targets, button flips, a press's material slot swap
        // package names the field by its own id, recorded with owner and name when the owner was built. ours is the
        // member of that name or that list entry -xlinka
        int stale = 0;
        foreach (var pending in toMembers)
        {
            if (ShareSpent(context))
            {
                await WorldContext.NextUpdate();
                NewShare(context);
            }
            if (pending.Reference is Lumora.Core.Networking.Sync.SyncElement { IsDisposed: true })
                continue;
            var record = context.Graphs.Members[pending.TargetId];
            // whole-object reference like a texture, component or slot stored with a fields id can never resolve
            // id was reassigned, the package loads it empty. not a loss
            if (pending.Reference is not PackageMemberMapper.IMemberOwnerReference && HoldsWholeThings(pending.Reference.TargetType))
            {
                stale++;
                continue;
            }
            var member = record.Owner.IsDestroyed ? null : PackageNodeIndex.MemberOf(record.Owner, record.Member, record.Index, record.Within)
                ?? (record.Within == null ? PackageMemberMapper.DriveTargetOf(record.Owner, record.Member, record.Index) : null)
                ?? (pending.Reference is PackageMemberMapper.IMemberOwnerReference ? record.Owner : null);
            if (member == null)
            {
                context.Result.ReferencesDangling++;
                context.RefFailures[pending.Reference] = record.Owner.IsDestroyed
                    ? $"field {record.Member} sat on a {record.Owner.GetType().Name} that was pruned"
                    : $"field {record.Member} of {record.Owner.GetType().Name} has no counterpart here";
                continue;
            }
            try
            {
                if (pending.Reference.TrySet(member))
                    context.Result.ReferencesResolved++;
                else if (BridgeFanOutColour(pending.Reference, member))
                    context.Result.ReferencesResolved++;
                else
                {
                    context.Result.ReferencesDangling++;
                    context.RefFailures[pending.Reference] = $"field {record.Member} of {record.Owner.GetType().Name} is a {member.GetType().Name}, which this reference does not accept";
                }
            }
            catch (Exception ex)
            {
                context.Result.ReferencesDangling++;
                context.RefFailures[pending.Reference] = $"field {record.Member} threw on assignment: {ex.Message}";
            }
        }
        if (stale > 0)
            Logger.Debug($"Package import: {stale} reference(s) stored naming a field where they hold a whole thing; empty in the package too");
    }

    // a package colour fan-out drives high and plain colours at once, ours is one or the other. a high one aimed at a
    // plain field goes through a converting copy of the fan-out's own value, so lamp tints and button colours keep
    // following it -xlinka
    private static bool BridgeFanOutColour(ISyncRef reference, IWorldElement member)
    {
        if (reference is not FieldDrive<colorHDR> || member is not IField<color> plain)
            return false;
        var owner = (reference as Lumora.Core.Networking.Sync.SyncElement)?.Parent;
        while (owner is Lumora.Core.Networking.Sync.SyncElement { Parent: { } up } && owner is not Component)
            owner = up;
        if (owner is not Components.Utility.ValueFanOut<colorHDR> { IsDestroyed: false } fan || fan.Slot == null)
            return false;
        var bridge = fan.Slot.AttachComponent<Components.Utility.ColorFromHdr>();
        bridge.Source.Target = fan.Value;
        bridge.Target.DriveTarget(plain);
        return bridge.Target.IsLinkValid;
    }

    private static bool HoldsWholeThings(Type wanted)
        => typeof(Component).IsAssignableFrom(wanted) || wanted == typeof(Slot) || wanted == typeof(User)
            || (wanted.IsGenericType && wanted.GetGenericTypeDefinition() == typeof(IAssetProvider<>));

    // element type of a ref list, providers for an asset list and targets for a ref list
    private static Type? ListTargetType(object list)
    {
        for (var type = list.GetType(); type != null; type = type.BaseType)
        {
            if (!type.IsGenericType)
                continue;
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(SyncAssetList<>))
                return typeof(IAssetProvider<>).MakeGenericType(type.GetGenericArguments()[0]);
            if (definition == typeof(SyncRefList<>))
                return type.GetGenericArguments()[0];
        }
        return null;
    }

    private static void FinishFontChains(BuildContext context)
    {
        foreach (var (provider, data) in context.FontChains)
        {
            if (provider.IsDestroyed)
                continue;
            if (ReadId(data, "MainFont") is { } mainId && FontUrl(mainId, context) is { } main)
                provider.URL.Value = main;
            if ((data.TryGetNode("FallbackFonts") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeList fallbacks)
            {
                foreach (var node in fallbacks)
                {
                    if (node is DataTreeDictionary entry && entry.TryGetNode("Data") is DataTreeValue { Value: string id } && FontUrl(id, context) is { } url
                        && url != provider.URL.Value)
                        provider.FallbackURLs.Add(url);
                }
            }
            if (provider.URL.Value == null && provider.FallbackURLs.Count > 0)
            {
                provider.URL.Value = provider.FallbackURLs[0];
                provider.FallbackURLs.RemoveAt(0);
            }
            // a chain naming fonts the package never carried (a saved world leaves its shared default font out) reads
            // in our default font, not nothing - xlinka
            if (provider.URL.Value == null && NamesFonts(data))
                provider.URL.Value = Lumora.Core.Components.UI.DashTheme.FontRegular;
        }
    }

    private static bool NamesFonts(DataTreeDictionary data)
        => ReadId(data, "MainFont") != null
            || (data.TryGetNode("FallbackFonts") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeList { Count: > 0 };

    // ours has no size of its own, the root rect is the canvas. left stretched it measures 0 x 0 and takes no presses
    // the packages unit scale moves into the slots scale, canvas colliders scaled back to keep world size
    // a canvas its fitter sizes keeps its unit scale and draws at it, its slot, collider and children stay as stored
    // and whatever reads its size reads the stored metres. a canvas inside one does the same - xlinka
    private static void FinishCanvases(BuildContext context)
    {
        var drawnInUnits = new HashSet<Slot>();
        foreach (var (canvas, data) in context.Canvases)
        {
            if (!canvas.IsDestroyed && canvas.Slot != null && CanvasSize(data) is { Count: >= 2 } fit && fit[0] <= 0f && fit[1] <= 0f
                && CanvasUnitScale(data) != 1f)
                drawnInUnits.Add(canvas.Slot);
        }
        foreach (var (canvas, data) in context.Canvases)
        {
            if (canvas.IsDestroyed || canvas.Slot == null)
                continue;
            if (CanvasSize(data) is not { } values)
                continue;
            float unitScale = CanvasUnitScale(data);
            bool inUnits = unitScale != 1f && drawnInUnits.Count > 0 && WithinAny(canvas.Slot, drawnInUnits);
            if (inUnits)
                canvas.UnitScale.Value = unitScale;
            if (values.Count < 2 || (values[0] <= 0f && values[1] <= 0f))
                continue;
            // an axis sized <= 0, like a list as tall as its rows, starts with no extent and the canvas fitter grows
            // it from its pivot
            var half = new float2(System.Math.Max(values[0], 0f), System.Math.Max(values[1], 0f)) * (0.5f * unitScale);
            if (unitScale != 1f && !inUnits)
            {
                canvas.Slot.LocalScale.Value = canvas.Slot.LocalScale.Value / unitScale;
                foreach (var collider in canvas.Slot.GetComponents<Collider>())
                {
                    collider.Offset.Value = collider.Offset.Value * unitScale;
                    if (collider is BoxCollider box)
                        box.Size.Value = box.Size.Value * unitScale;
                }
            }
            var rect = canvas.Slot.GetComponent<Helio.UI.RectTransform>() ?? canvas.Slot.AttachComponent<Helio.UI.RectTransform>();
            rect.AnchorMin.Value = new float2(0.5f, 0.5f);
            rect.AnchorMax.Value = new float2(0.5f, 0.5f);
            rect.OffsetMin.Value = -half;
            rect.OffsetMax.Value = half;
            // size stays on the canvas too so whatever drives it, like a mirrors shape, drives ours
            float sizeScale = inUnits ? 1f : unitScale;
            canvas.Size.Value = new float2(values[0] > 0f ? values[0] * sizeScale : 0f, values[1] > 0f ? values[1] * sizeScale : 0f);
        }
    }

    private static List<float>? CanvasSize(DataTreeDictionary data)
    {
        if ((data.TryGetNode("Size") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList size)
            return null;
        var values = new List<float>(2);
        foreach (var node in size)
        {
            if (node is DataTreeValue { Value: IConvertible number })
                values.Add(Convert.ToSingle(number, System.Globalization.CultureInfo.InvariantCulture));
        }
        return values;
    }

    private static float CanvasUnitScale(DataTreeDictionary data)
    {
        float unitScale = ReadNumber(data, "UnitScale") ?? 1f;
        return unitScale <= 0f || float.IsNaN(unitScale) ? 1f : unitScale;
    }

    private static bool WithinAny(Slot slot, HashSet<Slot> roots)
    {
        for (var up = slot; up != null; up = up.Parent)
        {
            if (roots.Contains(up))
                return true;
        }
        return false;
    }

    private static void FinishLodGroups(BuildContext context)
    {
        const float HalfFovTan = 0.57735026f;
        foreach (var (group, data) in context.LodGroups)
        {
            if (group.IsDestroyed || group.Slot == null)
                continue;
            if ((data.TryGetNode("LODs") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList lods)
                continue;
            var levels = new List<(float Height, List<Slot> Roots)>();
            var bounds = BoundingBox.Empty;
            bool usable = true;
            foreach (var node in lods)
            {
                if (node is not DataTreeDictionary lod)
                    continue;
                float height = ReadNumber(lod, "ScreenRelativeTransitionHeight") ?? 0f;
                var roots = new List<Slot>();
                if ((lod.TryGetNode("Renderers") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeList renderers)
                {
                    foreach (var entry in renderers)
                    {
                        if (entry is not DataTreeDictionary holder || holder.TryGetNode("Data") is not DataTreeValue { Value: string id }
                            || !context.ById.TryGetValue(id, out var target) || target is not Component { IsDestroyed: false } renderer
                            || renderer.Slot == null)
                            continue;
                        if (renderer.Slot == group.Slot)
                            usable = false;
                        if (!roots.Contains(renderer.Slot))
                            roots.Add(renderer.Slot);
                        if (MeshUrlOfRenderer(renderer) is { } url && context.MeshBounds.TryGetValue(url, out var meshBox) && !meshBox.IsEmpty)
                        {
                            foreach (var corner in Corners(meshBox))
                                bounds.Encapsulate(renderer.Slot.LocalPointToSpace(corner, group.Slot));
                        }
                    }
                }
                levels.Add((height, roots));
            }
            if (!usable || levels.Count == 0)
                continue;
            float size = bounds.IsEmpty ? 1f : System.Math.Max(bounds.Size.x, System.Math.Max(bounds.Size.y, bounds.Size.z));
            group.Levels.Clear();
            bool cullsAfterLast = levels[^1].Height > 0f;
            // switches by screen height as authored against this machine's own view, the distances are what a 60 degree view
            // gives and stay for a group switched back to distances
            group.SwitchBy.Value = LodSwitch.ScreenHeight;
            group.Size.Value = bounds.IsEmpty ? 0f : size;
            foreach (var (height, roots) in levels)
            {
                float distance = height > 0f ? size / (2f * height * HalfFovTan) : 100000f;
                var level = group.Levels.Add();
                level.Distance.Value = distance;
                level.ScreenHeight.Value = System.Math.Clamp(height, 0f, 1f);
                foreach (var root in roots)
                    level.Renderers.Add(root);
            }
            group.CullBeyondLast.Value = cullsAfterLast;
        }
    }

    private static string? MeshUrlOfRenderer(Component renderer) => renderer switch
    {
        MeshRenderer { Mesh.Target: MeshProvider provider } => provider.URL.Value?.OriginalString,
        SkinnedMeshRenderer skinned => MeshUrlOf(skinned),
        _ => null,
    };

    private static IEnumerable<float3> Corners(BoundingBox box)
    {
        for (int i = 0; i < 8; i++)
            yield return new float3((i & 1) == 0 ? box.Min.x : box.Max.x, (i & 2) == 0 ? box.Min.y : box.Max.y, (i & 4) == 0 ? box.Min.z : box.Max.z);
    }

    // package applies these to old saves on load, refraction with no depth guard and fog at 2.2 gamma
    private static void ApplyOldSaveDefaults(Component component, string packageType, BuildContext context)
    {
        int version = context.TypeVersions.GetValueOrDefault(packageType);
        if (version >= 1)
            return;
        if (component is ScreenRefractMaterial refract)
        {
            refract.DepthFade.Value = 1e-6f;
            refract.DepthBias.Value = 1f;
        }
        else if (component is BoxFogMaterial fog)
        {
            fog.Gamma.Value = 2.2f;
        }
    }

    // package light reach = range * average world scale of its slot at draw, ours uses range as written
    // so fold the scale in once the tree exists. falloff = LightFalloff.Inverse
    private static void FinishLights(BuildContext context)
    {
        foreach (var light in context.Lights)
        {
            if (light.IsDestroyed || light.Slot == null)
                continue;
            var scale = light.Slot.GlobalScale;
            float average = (System.Math.Abs(scale.x) + System.Math.Abs(scale.y) + System.Math.Abs(scale.z)) / 3f;
            if (average > 0f && float.IsFinite(average))
                light.Range.Value *= average;
            light.Falloff.Value = LightFalloff.Inverse;
        }
    }

    private static Uri? FontUrl(string id, BuildContext context)
        => context.ById.TryGetValue(id, out var target) && target is Components.Assets.FontProvider { IsDestroyed: false } font
            ? font.URL.Value
            : null;

    // the solver itself is not carried, its switches that force the pose proxies on as goals are, onto the IK this
    // avatar gets at equip, made now so drives from a posing rig have fields to land on. equip takes this one - xlinka
    private static void TakePoseProxySwitches(Slot slot, DataTreeDictionary data, BuildContext context)
    {
        var ik = slot.GetComponent<AvatarIK>() ?? slot.AttachComponent<AvatarIK>();
        context.Graphs.RecordMembers(ik, data);
        foreach (var (packageName, field) in new[]
                 {
                     ("ForceUsePelvisProxy", ik.ForcePelvisProxy), ("ForceUseChestProxy", ik.ForceChestProxy),
                     ("ForceUseElbowProxies", ik.ForceElbowProxies), ("ForceUseKneeProxies", ik.ForceKneeProxies),
                     ("ForceUseFeetProxies", ik.ForceFeetProxies),
                 })
        {
            if ((data.TryGetNode(packageName) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: bool on })
                field.Value = on;
        }
    }

    // an empty label in the package stays empty, never our placeholder text. the ring falls back to where the
    // entry goes or its slots name - xlinka
    private static void KeepEmptyLabel(Components.UI.ContextMenuEntry entry, DataTreeDictionary data)
    {
        if ((data.TryGetNode("Label") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: null })
            entry.Label.Value = string.Empty;
    }

    // the package has the tint in sRGB and the ring draws it raw on a linear canvas, so it gets converted here
    private static colorHDR OnCanvas(in colorHDR c) => new(Channel(c.r), Channel(c.g), Channel(c.b), c.a);

    private static float Channel(float value) => value is > 0f and < 1f ? ColorSpace.GammaToLinear(value) : value;

    private static void FinishMenus(BuildContext context)
    {
        foreach (var (slot, data) in context.Submenus)
        {
            if (slot.IsDestroyed || slot.GetComponent<Components.UI.ContextMenuEntry>() is not { } entry)
                continue;
            if (ReadId(data, "ItemsRoot") is { } id && context.ById.TryGetValue(id, out var target) && target is Slot { IsDestroyed: false } opens)
                entry.Opens.Target = opens;
            if ((data.TryGetNode("SearchWholeHierarchy") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: bool deep })
                entry.Deep.Value = deep;
        }
    }

    // copies the builder's per-user slot, avatars and favourites flag onto the AvatarAssembler its spawner uses
    // an empty list is stored as an empty dictionary, so only a list is read
    private static void FinishBuilders(BuildContext context)
    {
        foreach (var (slot, data) in context.Builders)
        {
            if (slot.IsDestroyed)
                continue;
            var builder = slot.GetComponent<AvatarAssembler>() ?? slot.AttachComponent<AvatarAssembler>();
            if (ReadValue(data, "LoadCloudAvatars") is bool favourites)
                builder.LoadFavouriteAvatars.Value = favourites;
            if (ReadId(data, "AutoInject") is { } kitId && context.ById.TryGetValue(kitId, out var kit) && kit is Slot { IsDestroyed: false } inject)
                builder.InjectIntoUsers.Target = inject;
            if ((data.TryGetNode("CustomAvatarTemplates") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList templates)
                continue;
            foreach (var node in templates)
            {
                if (node is not DataTreeDictionary template)
                    continue;
                var entry = builder.WorldAvatars.Add();
                if (ReadId(template, "TemplateRoot") is { } rootId && context.ById.TryGetValue(rootId, out var root) && root is Slot { IsDestroyed: false } avatar)
                    entry.Template.Target = avatar;
                entry.GoesTo.Value = ReadValue(template, "OnlyForRole") switch
                {
                    "HostOnly" or 1 or 1L => WorldAvatarFor.HostOnly,
                    "GuestOnly" or 2 or 2L => WorldAvatarFor.GuestsOnly,
                    _ => WorldAvatarFor.Everyone,
                };
                if (ReadNumber(template, "Weight") is float weight)
                    entry.Weight.Value = weight;
                if (ReadValue(template, "MaxUsers") is IConvertible max and not string)
                    entry.MaxUsers.Value = Convert.ToInt32(max, System.Globalization.CultureInfo.InvariantCulture);
                if (ReadValue(template, "BlockCloudAvatar") is bool keepsOff)
                    entry.KeepsFavouriteOff.Value = keepsOff;
            }
        }
    }

    // walk speed comes from the character settings beside it. a flying one becomes our walk with flying on,
    // WorldUi.Flies
    // any other movement has no counterpart and gets dropped
    // character settings with no walk beside them are a ball or a cart someone rolls about, those become a rigid body
    private static void FinishLocomotion(BuildContext context)
    {
        var walking = new HashSet<Slot>();
        foreach (var (slot, type, _) in context.Locomotion)
        {
            if (type == "PhysicalLocomotion")
                walking.Add(slot);
        }
        foreach (var (slot, type, data) in context.Locomotion)
        {
            if (slot.IsDestroyed)
                continue;
            if (type == "CharacterController" && !walking.Contains(slot))
            {
                CharacterAsBody(slot, data, context);
                continue;
            }
            if (slot.GetComponent<Components.PhysicalLocomotion>() is not { } walk)
                continue;
            if (type == "PhysicalLocomotion")
            {
                if ((data.TryGetNode("Mode") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string mode }
                    && mode != "GroundTraction" && !WorldUi.Flies(walk, mode))
                {
                    Logger.Log($"Package import: '{slot.SlotName.Value}' moves by {mode}, which no locomotion here does; left out");
                    walk.Destroy();
                }
                continue;
            }
            if (ReadNumber(data, "Speed") is { } speed)
                walk.Speed.Value = speed;
            if (ReadNumber(data, "AirSpeed") is { } air)
                walk.AirSpeed.Value = air;
            if (ReadNumber(data, "JumpSpeed") is { } jump)
                walk.JumpSpeed.Value = jump;
            if (ReadFloat3(data, "Gravity") is { } gravity && gravity != Components.CharacterController.EarthGravity)
            {
                walk.OwnGravity.Value = true;
                walk.Gravity.Value = PackageHandedness.Member("Gravity", gravity);
            }
        }
    }

    // its shape is the character colliders on its slot, made solid, and it turns only when the package let it. its own
    // gravity, step up, traction and glue have nothing on a body here -xlinka
    private static void CharacterAsBody(Slot slot, DataTreeDictionary data, BuildContext context)
    {
        if (slot.GetComponent<Components.RigidBody>() != null)
            return;
        float mass = 0f;
        int shapes = 0;
        foreach (var collider in slot.GetComponents<Components.Collider>())
        {
            if (collider.IsDestroyed || collider.Type.Value != Physics.ColliderType.CharacterOnly)
                continue;
            collider.Type.Value = Physics.ColliderType.Active;
            if (float.IsFinite(collider.Mass.Value) && collider.Mass.Value > 0f)
                mass += collider.Mass.Value;
            shapes++;
        }
        context.Result.ComponentsStripped--;
        if (shapes == 0)
        {
            Logger.Log($"Package import: the character body on '{slot.SlotName.Value}' has no shape to roll on; left out");
            context.Result.ComponentsSkipped++;
            return;
        }

        var body = slot.AttachComponent<Components.RigidBody>();
        if (mass > 0f)
            body.Mass.Value = mass;
        if (ReadValue(data, "Enabled") is bool enabled)
            body.Enabled.Value = enabled;
        bool turns = ReadValue(data, "SimulateRotation") is true;
        body.FreezeRotationX.Value = !turns;
        body.FreezeRotationY.Value = !turns;
        body.FreezeRotationZ.Value = !turns;
        if (ReadNumber(data, "LinearDamping") is float linear && float.IsFinite(linear) && linear >= 0f)
            body.LinearDamping.Value = linear;
        if (ReadNumber(data, "AngularDamping") is float angular && float.IsFinite(angular) && angular >= 0f)
            body.AngularDamping.Value = angular;
        if (ReadFloat3(data, "Gravity") is { } gravity)
        {
            if (gravity.LengthSquared < 1e-8f)
                body.UseGravity.Value = false;
            else if ((gravity - Components.CharacterController.EarthGravity).LengthSquared > 1e-4f)
                Logger.Log($"Package import: '{slot.SlotName.Value}' fell with its own gravity {gravity}; it falls with the world's here");
        }
        context.Result.ComponentsAttached++;
    }

    private static float? ReadNumber(DataTreeDictionary data, string member)
        => (data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: { } value }
            && value is IConvertible ? Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture) : null;

    // target id of a stored ref member, null if unset
    private static string? ReadId(DataTreeDictionary data, string member)
        => (data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string id }
            && id.Length > 0 && !PackageMemberMapper.IsNullId(id) ? id : null;

    // copy members whose name and shape match, queue refs for the second pass
    private static void CopyMembers(Component component, DataTreeDictionary data, BuildContext context)
    {
        int matched = PackageMemberMapper.Apply(
            component,
            data,
            (reference, id) => context.RefLinks.Add(new PendingRef(reference, id)),
            (member, name, ids) =>
            {
                foreach (var id in ids)
                    context.Links.Add(new PendingLink(component, member, id));
            },
            original =>
            {
                var signature = PackageArchive.ContentSignatureOf(original);
                if (signature == null)
                    return null;   // points outside the package, we never fetch those
                return context.AssetUrls.TryGetValue(signature, out var local) ? local : null;
            });

        // A COMPONENT THAT TOOK NOTHING IS ALMOST ALWAYS A WRONG ALIAS. -xlinka
        const int SubstantialMemberCount = 4;
        if (matched == 0 && CountRealMembers(data) >= SubstantialMemberCount)
        {
            Logger.Warn($"Package import: {component.GetType().Name} on '{component.Slot?.SlotName.Value}' took "
                      + $"NONE of the {CountRealMembers(data)} members the package stored for it. "
                      + "The type mapping points at a component with different member names.");
        }
    }

    private static int CountRealMembers(DataTreeDictionary data)
    {
        int count = 0;
        foreach (var pair in data.Children)
        {
            if (pair.Key is "ID" or "persistent-ID" or "persistent" or "UpdateOrder" or "Enabled"
                or "HighPriorityIntegration")
                continue;
            if (pair.Key.EndsWith("-ID", StringComparison.Ordinal))
                continue;
            count++;
        }
        return count;
    }

    // import budget per frame = the staged world loads budget, true when this updates share is spent
    // time not slot count, a slot count caps cheap trees at 48 a frame and lets a costly step run unbounded, 196612
    // slots spent 4 s in one frame ffs
    // the caller waits the frame itself with await WorldContext.NextUpdate() and then takes a NewShare. a wait inside
    // a method of its own finished inside the update and handed the caller to whatever context that frame ran under,
    // a frame runs on main one time and on the world thread the next, so the rest of the import got posted to main
    // between frames, outside the worlds hold, where a sync batch owns the world - xlinka
    private static bool ShareSpent(BuildContext context)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (context.FrameEnd == 0)
        {
            context.FrameEnd = now + World.StagedBudgetTicks;
            return false;
        }
        return now >= context.FrameEnd;
    }

    private static void NewShare(BuildContext context)
        => context.FrameEnd = System.Diagnostics.Stopwatch.GetTimestamp() + World.StagedBudgetTicks;

    // one slot on the walk, its children still to build and what came of the ones done
    private sealed class SlotStep
    {
        public DataTreeDictionary Node = null!;
        public Slot Slot = null!;
        public string? Id;
        public int Attached;
        public int Stripped;
        public int Surviving;
        public List<DataTreeDictionary>? Children;
        public int Next;
        public Slot? Building;
    }

    // false when the root and everything under it was stripped
    // depth first with a stack of its own, so the only waits are the frame waits, each one resumes inside the worlds
    // update on whichever thread runs it. a recursion of awaited methods handed every finished level to the context
    // its frame ran under, off the world - xlinka
    private static async Task<bool> BuildTreeAsync(DataTreeDictionary rootNode, Slot root, BuildContext context)
    {
        var stack = new List<SlotStep>();
        bool rootSurvives = false;
        Slot next = root;
        DataTreeDictionary? nextNode = rootNode;
        string? nextParent = null;
        while (true)
        {
            if (nextNode != null)
            {
                if (ShareSpent(context))
                {
                    await WorldContext.NextUpdate();
                    NewShare(context);
                }
                var step = next.IsDestroyed ? null : EnterSlot(nextNode, next, context, nextParent);
                nextNode = null;
                if (step != null)
                {
                    stack.Add(step);
                }
                else if (stack.Count == 0)
                {
                    return false;
                }
                else
                {
                    var parent = stack[^1];
                    if (parent.Building is { IsDestroyed: false } refused)
                        refused.Destroy();
                    parent.Building = null;
                }
            }

            if (stack.Count == 0)
                return rootSurvives;
            var top = stack[^1];
            if (top.Children != null && top.Next < top.Children.Count)
            {
                nextNode = top.Children[top.Next++];
                next = top.Building = top.Slot.AddSlot("Slot");
                nextParent = top.Id;
                continue;
            }

            // prune ONLY what stripping emptied, bones hold no components so dropping every empty slot eats the whole
            // fucking rig -xlinka
            stack.RemoveAt(stack.Count - 1);
            bool survives = true;
            if (top.Attached == 0 && top.Surviving == 0 && top.Stripped > 0)
            {
                context.Result.SlotsPruned++;
                context.Result.SlotsCreated--;
                survives = false;
            }
            if (stack.Count == 0)
            {
                rootSurvives = survives;
                return rootSurvives;
            }
            var owner = stack[^1];
            if (survives)
                owner.Surviving++;
            else if (!top.Slot.IsDestroyed)
                top.Slot.Destroy();
            owner.Building = null;
        }
    }

    // builds one slot and its components, null when it and its subtree are refused
    private static SlotStep? EnterSlot(DataTreeDictionary node, Slot slot, BuildContext context, string? parentId)
    {
        // refused BEFORE anything is built so the whole subtree goes
        // a package laser is the component plus mesh, cursor and line slots under it, dropping only the component
        // leaves those dangling off the hand
        if (CarriesUserspaceConflict(node, context))
        {
            context.Result.SlotsConflicting++;
            return null;
        }

        // same for scaffolding a component generated for itself, refused before its subtree is built so the mesh and
        // renderer inside don't survive as orphans
        if (ReadValue(node, "Name") is string generatedName
            && PackageTypeMap.IsGeneratedOrphanSlot(StripMarkup(generatedName)))
        {
            context.Result.SlotsConflicting++;
            Logger.Debug($"Package import: dropped generated slot '{StripMarkup(generatedName)}' and its subtree; "
                     + "the component that owns it is not ported");
            return null;
        }

        // same for an authored nameplate, we already draw one over every user
        if (ReadValue(node, "Name") is string suppliedName
            && PackageTypeMap.IsSuppliedByUs(StripMarkup(suppliedName)))
        {
            context.Result.SlotsConflicting++;
            Logger.Debug($"Package import: dropped '{StripMarkup(suppliedName)}' and its subtree; "
                     + "this engine supplies its own nameplate");
            return null;
        }

        context.Result.SlotsCreated++;

        string? slotId = (node.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() is { Length: > 0 } id ? id : null;
        if (slotId != null)
            context.ById[slotId] = slot;

        if (ReadValue(node, "Name") is string rawName)
        {
            var name = StripMarkup(rawName);
            if (name.Length > 0)
                slot.SlotName.Value = name;
        }
        if (ReadValue(node, "Tag") is string tag && tag.Length > 0)
            slot.Tag.Value = tag;
        if (ReadValue(node, "Active") is bool active)
            slot.ActiveSelf.Value = active;

        ApplyTransform(node, slot);

        if (slotId != null)
            context.Graphs.Slots[slotId] = new PackageSlotRecord(slotId, parentId, StripMarkup(ReadValue(node, "Name") as string ?? string.Empty), slot);
        context.Graphs.RecordMembers(slot, node);

        var step = new SlotStep { Node = node, Slot = slot, Id = slotId };
        step.Attached = AttachComponents(node, slot, context, slotId, out step.Stripped);
        if (node.TryGetNode("Children") is DataTreeList children)
        {
            foreach (var child in children.Children)
            {
                if (child is DataTreeDictionary childNode)
                    (step.Children ??= new List<DataTreeDictionary>()).Add(childNode);
            }
        }
        return step;
    }

    private static void ApplyTransform(DataTreeDictionary node, Slot slot)
    {
        // mirrored on the way in since the package is left-handed, see PackageHandedness. scale is a per-axis
        // magnitude, left as is
        if (ReadFloat3(node, "Position") is { } position)
            slot.LocalPosition.Value = PackageHandedness.Point(position);
        if (ReadFloatQ(node, "Rotation") is { } rotation)
            slot.LocalRotation.Value = PackageHandedness.Rotation(rotation);
        if (ReadFloat3(node, "Scale") is { } scale)
            slot.LocalScale.Value = scale;
    }

    // particle look chain links only, the map is a read-through, not a general cache
    private static readonly HashSet<string> PassThroughTypes = new(StringComparer.Ordinal)
    {
        "ParticleStyle",
        "BillboardParticleRenderer",
        "MeshParticleRenderer",
        // captured, not attached, only read to know the system draws no sprite
        "NullParticleRenderer",
    };

    private static bool CarriesUserspaceConflict(DataTreeDictionary node, BuildContext context)
    {
        if (node.TryGetNode("Components") is not DataTreeNode componentsNode)
            return false;

        var list = FindWorkerList(componentsNode);
        if (list == null)
            return false;

        foreach (var entry in list)
        {
            if (entry is not DataTreeDictionary worker)
                continue;
            if (worker.TryGetNode("Type") is not DataTreeValue typeValue)
                continue;

            int index = SafeInt(typeValue);
            if (index < 0 || index >= context.Types.Count)
                continue;

            if (PackageTypeMap.ConflictsWithUserspace(context.Types[index].SimpleName))
                return true;
        }
        return false;
    }

    private static int AttachComponents(DataTreeDictionary node, Slot slot, BuildContext context, string? slotId, out int stripped)
    {
        stripped = 0;
        if (node.TryGetNode("Components") is not DataTreeNode componentsNode)
            return 0;

        var list = FindWorkerList(componentsNode);
        if (list == null)
            return 0;

        int attached = 0;
        foreach (var entry in list)
        {
            if (entry is not DataTreeDictionary worker)
                continue;
            if (worker.TryGetNode("Type") is not DataTreeValue typeValue)
                continue;

            int index = SafeInt(typeValue);
            if (index < 0 || index >= context.Types.Count)
                continue;

            var resolution = context.Types[index];
            // capture BEFORE strip, a stripped style or particle renderer gets read here. return earlier and its gone
            // from the table and every particle system comes in on bare defaults, ffs -xlinka
            var passData = worker.TryGetNode("Data") as DataTreeDictionary;
            if (passData != null && PassThroughTypes.Contains(resolution.SimpleName)
                && (passData.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() is string capturedId
                && capturedId.Length > 0)
            {
                context.PassThrough[capturedId] = passData;
                context.PassThroughTypes[capturedId] = resolution.SimpleName;
            }

            if (passData != null && resolution.SimpleName == "SpriteProvider"
                && (passData.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() is { Length: > 0 } spriteId
                && ReadId(passData, "Texture") is { } textureId)
                context.SpriteTextures[spriteId] = textureId;
            if (passData != null && resolution.SimpleName == "ContextMenuSubmenu")
                context.Submenus.Add((slot, passData));
            if (passData != null && (resolution.SimpleName is "FileMetadata" or "StaticBinary"
                || (resolution.SimpleName == "InventoryLink" && StoredLinkTarget(passData) != null)))
            {
                // read once the tree is built, never counted as stripped so the slot stays for what they become
                context.StoredFiles.Add((slot, resolution.SimpleName, passData));
                continue;
            }
            if (passData != null && resolution.SimpleName == "CommonAvatarBuilder")
                context.Builders.Add((slot, passData));
            if (passData != null && resolution.SimpleName == "DynamicBlendShapeDriver")
                context.NamedShapeDrivers.Add(passData);
            if (passData != null && resolution.SimpleName is "EyeManager" or "EyeLinearDriver" or "EyeRotationDriver")
                context.EyeParts.Add((resolution.SimpleName, passData));
            if (passData != null && resolution.SimpleName == "PlatformColorPalette")
                WorldUi.CollectPalette(context.Graphs, passData);
            if (passData != null && resolution.SimpleName is "CharacterController" or "PhysicalLocomotion")
                context.Locomotion.Add((slot, resolution.SimpleName, passData));
            if (passData != null && resolution.SimpleName is "SnapPlane" or "MultiUserAvatarAnchor")
                context.Benches.Add((slot, resolution.SimpleName, passData));
            if (passData != null && resolution.SimpleName == "AvatarToolAnchor")
                context.ToolAnchors.Add((slot, passData));
            if (passData != null && WorldK7.Collects(resolution.SimpleName))
                context.TemplateLists.Add((slot, resolution.SimpleName, passData));

            if (resolution.Fate == PackageTypeFate.Stripped)
            {
                context.Result.ComponentsStripped++;
                stripped++;
                if (context.Graphs.Wanted && passData != null && slotId != null && index < context.TypeNames.Count
                    && PackageNodeGraphs.IsNodeType(context.TypeNames[index]))
                    context.Graphs.Nodes.Add(new PackageNodeRecord(slotId, context.TypeNames[index], passData));
                else if (context.Graphs.Wanted && passData != null)
                    context.Graphs.RecordUnattached(resolution.SimpleName, passData);
                continue;
            }

            var data = passData;

            if (resolution.Fate == PackageTypeFate.ForeignIK && resolution.SimpleName == "VRIKAvatar" && data != null)
                TakePoseProxySwitches(slot, data, context);

            if (resolution.Target == null || data == null)
            {
                context.Result.ComponentsSkipped++;
                if (context.Graphs.Wanted && data != null)
                    context.Graphs.RecordUnattached(resolution.SimpleName, data);
                continue;
            }

            if (TryAttach(slot, resolution, data, context))
                attached++;
            else
            {
                context.Result.ComponentsSkipped++;
                if (context.Graphs.Wanted)
                    context.Graphs.RecordUnattached(resolution.SimpleName, data);
            }
        }
        return attached;
    }

    // the component list is a sync list, entries sit under a nested member, not on the "Components" node
    // finds the first list of worker-shaped dictionaries
    private static DataTreeList? FindWorkerList(DataTreeNode node)
    {
        switch (node)
        {
            case DataTreeList list:
                foreach (var child in list.Children)
                {
                    if (child is DataTreeDictionary d && d.ContainsKey("Type") && d.ContainsKey("Data"))
                        return list;
                }
                return null;

            case DataTreeDictionary dict:
                foreach (var child in dict.Children.Values)
                {
                    var found = FindWorkerList(child);
                    if (found != null)
                        return found;
                }
                return null;
        }
        return null;
    }

    private static bool TryAttach(Slot slot, PackageTypeMap.Resolution resolution,
        DataTreeDictionary data, BuildContext context)
    {
        var target = resolution.Target!;
        if (context.PlainColours.Count > 0 && (data.TryGetNode("ID") as DataTreeValue)?.Value is string plainId
            && context.PlainColours.TryGetValue(plainId, out var plain))
            target = plain;
        if (target == typeof(Components.Grabbable) && resolution.SimpleName == "Slider" && PackageMemberMapper.SlideAxis(data) >= 0)
            target = typeof(Components.Interaction.GrabSlider);
        Component? component = null;

        // a second avatar root on the same slot is never worn, each socket takes the first part that fits
        // it keeps scale one so wearing it puts the avatar on at raw model size, up to 200x too fucking big. refs to
        // it go to the first -xlinka
        if (target == typeof(AvatarForm) && slot.GetComponent<AvatarForm>() is { } firstForm)
        {
            if ((data.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() is { Length: > 0 } secondId)
                context.ById[secondId] = firstForm;
            return false;
        }

        try
        {
            // one-per-slot component already on the slot, like a UI graphics rect, IS the packages one
            // a second is refused and destroyed, taking the packages values and every reference into it -xlinka
            component = target.IsDefined(typeof(SingleInstancePerSlotAttribute), inherit: true)
                && slot.GetComponent(target) is { } existing && existing.GetType() == target
                ? existing
                : slot.AttachComponent(target);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Package import: could not attach {resolution.SimpleName}: {ex.Message}");
            return false;
        }

        if (component == null)
            return false;

        // component ID is a bare string, not a wrapped member
        if ((data.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() is string id && id.Length > 0)
            context.ById[id] = component;
        context.Graphs.RecordMembers(component, data);
        WorldUi.RecordUnsaved(context.Graphs, component, data);

        if (component is Components.ParticleSystem particles)
            context.ParticleSystems.Add((particles, data));
        if (component is Components.Assets.FontProvider chain && resolution.SimpleName == "FontChain")
            context.FontChains.Add((chain, data));
        if (component is Helio.UI.Canvas canvas)
            context.Canvases.Add((canvas, data));
        if (component is Light light)
            context.Lights.Add(light);
        if (component is LodGroup lods && resolution.SimpleName == "LODGroup")
            context.LodGroups.Add((lods, data));
        if (component is VisemeWeightDriver visemes)
            context.Visemes.Add((visemes, data));
        if (component is MouthExpressionDriver expressions)
            context.Expressions.Add((expressions, data));
        if (component is Components.Touch.FingertipProbe tip && resolution.SimpleName == "TipTouchSource")
            context.TouchTips.Add(tip);

        CopyMembers(component, data, context);
        PackageMemberMapper.ToolKindK11(component, resolution.SimpleName, data);
        if (component is Components.UI.ContextMenuEntry entry)
        {
            KeepEmptyLabel(entry, data);
            entry.Tint.Value = OnCanvas(entry.Tint.Value);
            context.MenuEntries.Add((entry, data));
        }
        RememberVolumeTwin(component, resolution.SimpleName, context.AssetUrls);
        WorldUi.RecordListEntries(context.ById, component, data);
        ApplyOldSaveDefaults(component, resolution.SimpleName, context);
        context.Result.ComponentsAttached++;
        return true;
    }

    // ---- assets ----

    private static async Task<Dictionary<string, Uri>> ConvertAssetsAsync(
        PackageArchive archive, DataTreeDictionary graph, PackageImportResult result,
        Dictionary<string, Dictionary<string, float4x4>> bindPoses,
        Dictionary<string, float4x4[]> bindOrder,
        Dictionary<string, BoundingBox> meshBounds,
        Dictionary<string, string[]> shapeNames)
    {
        await WorldContext.ToBackground();

        var map = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        var localDb = Engine.Current?.LocalDB;
        if (localDb == null)
            return map;

        // only convert what the graph references, packages can carry assets nothing points at
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in graph.EnumerateTree())
        {
            if (node is DataTreeValue { IsUrl: true } value)
            {
                var signature = PackageArchive.ContentSignatureOf(value.ExtractUrl());
                if (signature != null && archive.HasAsset(signature))
                    wanted.Add(signature);
            }
        }

        var unreadable = new Dictionary<string, int>(StringComparer.Ordinal);

        // archive is one stream so read in order, convert on several threads
        // queue holds a few payloads ahead of the converters to keep bytes in flight small -xlinka
        int converters = Engine.UseConstrainedResources ? 2 : System.Math.Clamp(Environment.ProcessorCount - 2, 2, 8);
        var queue = System.Threading.Channels.Channel.CreateBounded<(string Signature, byte[] Bytes)>(converters * 2);
        var workers = new Task[converters];
        for (int i = 0; i < converters; i++)
        {
            workers[i] = Task.Run(async () =>
            {
                await foreach (var (signature, bytes) in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                    await ConvertAssetAsync(signature, bytes).ConfigureAwait(false);
            });
        }
        try
        {
            foreach (var signature in wanted)
            {
                byte[] bytes;
                try
                {
                    lock (archive)
                        bytes = archive.ReadAsset(signature);
                }
                catch (Exception ex)
                {
                    lock (map)
                        result.AssetsFailed++;
                    Logger.Warn($"Package import: asset {signature[..System.Math.Min(12, signature.Length)]} failed: {ex.Message}");
                    continue;
                }
                await queue.Writer.WriteAsync((signature, bytes)).ConfigureAwait(false);
            }
        }
        finally
        {
            queue.Writer.Complete();
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        await localDb.SaveRecordsAsync().ConfigureAwait(false);

        foreach (var (what, count) in unreadable)
        {
            result.AssetsFailed += count;
            Logger.Warn($"Package import: {count} asset(s) are {what}; whatever uses them comes in without them");
        }
        return map;

        async Task ConvertAssetAsync(string signature, byte[] bytes)
        {
            try
            {
                var kind = SniffKind(bytes, archive.MetadataKind(signature));
                // baked cubemaps and procedural textures use the package's raw format
                if (kind == null && PackageRawBitmap.IsRawBitmap(bytes))
                {
                    await KeepVolumeFileAsync(bytes, signature, localDb, map).ConfigureAwait(false);
                    if (PackageRawBitmap.TryConvert(bytes, out var converted, out var extension, out var problem))
                    {
                        bytes = converted;
                        kind = extension;
                    }
                    else
                    {
                        var what = "raw bitmaps that do not convert (" + problem + ")";
                        lock (map)
                            unreadable[what] = unreadable.GetValueOrDefault(what) + 1;
                    }
                }
                switch (kind)
                {
                    case ".lmesh":
                        {
                            // re-encode to our mesh format so it goes through the normal asset pipeline, cache, peer
                            // transfer, standard decode
                            var mesh = PackageMeshReader.Read(bytes);
                            var encoded = PhosMeshSerializer.Serialize(mesh);
                            var url = new Uri(await localDb.SaveAssetAsync(encoded, ".lmesh", writeIndex: false).ConfigureAwait(false));
                            var bounds = mesh.CalculateBoundingBox();

                            float4x4[]? order = null;
                            Dictionary<string, float4x4>? binds = null;
                            if (mesh.BoneCount > 0)
                            {
                                // by index first, name as fallback, renderer Bones list parallels the mesh bone array and
                                // slot names get decorated
                                // slot "Bone (Col)" vs mesh "Bone", a miss uses its slot transform beside bind-derived
                                // rests and the model tears to shit -xlinka
                                order = new float4x4[mesh.BoneCount];
                                binds = new Dictionary<string, float4x4>(StringComparer.Ordinal);
                                for (int i = 0; i < mesh.BoneCount; i++)
                                {
                                    order[i] = mesh.GetBoneBindPose(i);
                                    binds[mesh.GetBoneName(i)] = order[i];
                                }
                            }
                            string[]? shapes = null;
                            if (mesh.BlendShapeCount > 0)
                            {
                                shapes = new string[mesh.BlendShapeCount];
                                for (int i = 0; i < shapes.Length; i++)
                                    shapes[i] = mesh.BlendShapes[i].Name;
                            }
                            lock (map)
                            {
                                map[signature] = url;
                                meshBounds[url.OriginalString] = bounds;
                                if (shapes != null)
                                    shapeNames[url.OriginalString] = shapes;
                                if (order != null)
                                {
                                    bindPoses[url.OriginalString] = binds!;
                                    bindOrder[url.OriginalString] = order;
                                }
                                result.MeshesConverted++;
                            }
                            break;
                        }
                    case null:
                        break;
                    default:
                        {
                            // textures and audio are the original files, stored untouched
                            var url = new Uri(await localDb.SaveAssetAsync(bytes, kind, writeIndex: false).ConfigureAwait(false));
                            bool picture = kind is ".png" or ".jpg" or ".webp" or ".gif" or ".bmp" or ".exr" or ".tga" or ".dds" or ".psd" or ".tif" or ".hdr";
                            bool chained = picture && await PackageTextureChains.TryFileAsync(archive, signature, bytes, url.OriginalString, localDb)
                                .ConfigureAwait(false);
                            lock (map)
                            {
                                map[signature] = url;
                                if (picture)
                                    result.TexturesImported++;
                                else if (kind is ".wav" or ".ogg" or ".mp3" or ".flac" or ".m4a" or ".aac" or ".opus" or ".aiff")
                                    result.AudioImported++;
                                if (chained)
                                    result.TexturesPrecompressed++;
                            }
                            break;
                        }
                }
            }
            catch (Exception ex)
            {
                lock (map)
                    result.AssetsFailed++;
                Logger.Warn($"Package import: asset {signature[..System.Math.Min(12, signature.Length)]} failed: {ex.Message}");
            }
        }
    }

    // metadata kind marks a payload as a picture when the bytes cant, TGA has no bloody signature at the front
    private static string? SniffKind(byte[] b, string? metadataKind)
    {
        if (SniffKind(b) is { } kind)
            return kind;
        if (b.Length >= 4 && ((b[0] == 0 && b[1] == 1 && b[2] == 0 && b[3] == 0) || (b[0] == 't' && b[1] == 'r' && b[2] == 'u' && b[3] == 'e')
            || (b[0] == 't' && b[1] == 't' && b[2] == 'c' && b[3] == 'f')))
            return ".ttf";
        if (b.Length >= 4 && b[0] == 'O' && b[1] == 'T' && b[2] == 'T' && b[3] == 'O')
            return ".otf";
        if (b.Length >= 4 && b[0] == 'w' && b[1] == 'O' && b[2] == 'F' && (b[3] == 'F' || b[3] == '2'))
            return b[3] == 'F' ? ".woff" : ".woff2";
        if (b.Length >= 4 && b[0] == 'D' && b[1] == 'D' && b[2] == 'S' && b[3] == ' ')
            return ".dds";
        if (b.Length >= 4 && b[0] == '8' && b[1] == 'B' && b[2] == 'P' && b[3] == 'S')
            return ".psd";
        if (TiffDecoder.IsTiff(b))
            return ".tif";
        if (metadataKind == "bitmap" && b.Length > 18 && b[1] <= 1 && (b[2] is 1 or 2 or 3 or 9 or 10 or 11)
            && (b[16] is 8 or 15 or 16 or 24 or 32) && (b[12] | b[13] << 8) > 0 && (b[14] | b[15] << 8) > 0)
            return ".tga";
        return null;
    }

    private static string? SniffKind(byte[] b)
    {
        if (b.Length >= 7 && b[0] == 5 && b[1] == 'M' && b[2] == 'e' && b[3] == 's' && b[4] == 'h' && b[5] == 'X')
            return ".lmesh";
        if (b.Length >= 4 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
            return ".png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return ".jpg";
        // RIFF is a CONTAINER, audio and WebP both start with it, four bytes at offset 8 mark which -xlinka
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F')
            return b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P' ? ".webp" : ".wav";
        if (b.Length >= 4 && b[0] == 'O' && b[1] == 'g' && b[2] == 'g' && b[3] == 'S')
            return ".ogg";
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8')
            return ".gif";
        if (b.Length >= 2 && b[0] == 'B' && b[1] == 'M')
            return ".bmp";
        if (b.Length >= 4 && b[0] == 0x76 && b[1] == 0x2F && b[2] == 0x31 && b[3] == 0x01)
            return ".exr";
        return null;
    }

    // ---- graph helpers ----

    private static List<string> ReadTypeNames(DataTreeDictionary graph)
    {
        var names = new List<string>();
        if (graph.TryGetNode("Types") is DataTreeList types)
        {
            foreach (var node in types)
                names.Add((node as DataTreeValue)?.Value?.ToString() ?? string.Empty);
        }
        return names;
    }

    private static List<PackageTypeMap.Resolution> ReadTypeTable(DataTreeDictionary graph)
    {
        var list = new List<PackageTypeMap.Resolution>();
        if (graph.TryGetNode("Types") is not DataTreeList types)
            return list;
        foreach (var node in types)
            list.Add(PackageTypeMap.Resolve((node as DataTreeValue)?.Value?.ToString() ?? string.Empty));
        return list;
    }

    // a package system simulates in the world unless its space names a slot or its parents space. those ride a slot,
    // which is our System space, exact when that slot is the systems own -xlinka
    private static bool PinnedToSlot(DataTreeDictionary system)
    {
        if (system.TryGetNode("SimulationSpace") is not DataTreeDictionary space)
            return false;
        if (space.TryGetNode("Data") is DataTreeDictionary inner)
            space = inner;
        if (ReadValue(space, "LocalSpace") is string slotId && slotId.Length > 0 && slotId != "0")
            return true;
        return ReadValue(space, "UseParentSpace") is bool parent && parent;
    }

    // every member is stored as { ID, Data }, the value is under "Data", never at the top
    private static object? ReadValue(DataTreeDictionary node, string member)
    {
        if (node.TryGetNode(member) is not DataTreeDictionary holder)
            return (node.TryGetNode(member) as DataTreeValue)?.Value;
        return (holder.TryGetNode("Data") as DataTreeValue)?.Value;
    }

    // transforms are stored as ARRAYS of numbers, not text -xlinka
    private static float3? ReadFloat3(DataTreeDictionary node, string member)
    {
        var parts = PackageMemberMapper.ReadNumberArray(node, member);
        return parts is { Length: >= 3 } ? new float3(parts[0], parts[1], parts[2]) : null;
    }

    private static floatQ? ReadFloatQ(DataTreeDictionary node, string member)
    {
        var parts = PackageMemberMapper.ReadNumberArray(node, member);
        return parts is { Length: >= 4 } ? new floatQ(parts[0], parts[1], parts[2], parts[3]) : null;
    }

    private static int SafeInt(DataTreeValue value)
    {
        try { return Convert.ToInt32(value.Value); }
        catch { return -1; }
    }

    private static Uri? TryUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null;

    private static string CleanName(string? name)
    {
        var cleaned = StripMarkup(name);
        return cleaned.Length > 0 ? cleaned : "Imported Package";
    }

    // closed list of rich-text tags since brackets arent always markup, "<NOIK> Hips" marks a bone IK must leave
    // alone
    // stripped to "Hips" it collides with the real Hips, skeleton refuses it and bind bones collapse to bone 0, a
    // right mess -xlinka
    private static readonly HashSet<string> RichTextTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "b", "i", "u", "s", "sub", "sup", "br", "nobr", "noparse",
        "color", "size", "alpha", "mark", "align", "font", "gradient", "style",
        "cspace", "indent", "line-height", "lowercase", "uppercase", "smallcaps",
        "margin", "mspace", "pos", "rotate", "space", "sprite", "voffset", "width", "link",
    };

    private static string StripMarkup(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var sb = new System.Text.StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] != '<')
            {
                sb.Append(name[i]);
                continue;
            }

            int close = name.IndexOf('>', i + 1);
            if (close < 0)
            {
                // unterminated so text not a tag
                sb.Append(name[i]);
                continue;
            }

            if (IsRichTextTag(name.AsSpan(i + 1, close - i - 1)))
            {
                i = close;      // drop the whole tag
                continue;
            }

            sb.Append(name[i]);
        }
        return sb.ToString().Trim();
    }

    // body between the angle brackets. tag forms are "</name>", "<name>", "<name=value>"
    private static bool IsRichTextTag(ReadOnlySpan<char> body)
    {
        if (body.IsEmpty)
            return false;
        if (body[0] == '/')
            body = body[1..];

        int stop = body.IndexOfAny('=', ' ');
        if (stop >= 0)
            body = body[..stop];

        return !body.IsEmpty && RichTextTags.Contains(body.ToString());
    }
}
