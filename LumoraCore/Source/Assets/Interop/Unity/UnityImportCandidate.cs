// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public sealed class UnityNodeRef
{
    public long ModelId;
    // same node under the other id a nested placement can give it, top bit lost on the way in, cheers
    public long ModelIdAlt;
    // null for the candidate's main model
    public UnityModelPart? Part;
    public bool IsImportRoot;
    public string? Path;
    public UnityNodeRef? Parent;
    public string Name = "";
    public float3 Position;
    public floatQ Rotation = floatQ.Identity;
    public float3 Scale = float3.One;
    public bool Active = true;
}

public sealed class UnityComponentRef
{
    public enum Kind { PhysBone, PhysBoneCollider, DynamicBone, DynamicBoneCollider, ArmatureLink, Toggle, Gestures, Constraint, Contact, Station, Rig }

    public Kind Type;
    public long FileId;
    public UnityNodeRef Node = null!;
    public UnityDocument Doc = null!;
    // feature settings live in a reference block, not on the document
    public UnityNode? Data;
    // feature name, or the constraint kind for a constraint
    public string Feature = "";
    // disabled in the project, built disabled for a menu or clip to turn on
    public bool Enabled = true;
}

public sealed class UnityMeshRef
{
    public UnityNodeRef Node = null!;
    public string? MeshGuid;
    public long MeshFileId;
    public readonly List<string?> Materials = new();
    public bool Enabled = true;
    // skinned only, bones by the meshs bone index, null for one the project lost, saved shape weights by channel, 0..100
    public List<UnityNodeRef?>? Bones;
    public List<float>? ShapeWeights;
    // filled when the mesh is baked = skeleton bone names, channel names by index, surface count
    public List<string>? BoneNames;
    public List<string>? ShapeNames;
    public int Surfaces = 1;
    // first bone's bind pose scale, to line the mesh up with a skeleton in another unit
    public float BindScale = 1f;
    // every bone's bind pose by its skeleton name, to size the mesh by how far apart its bones sit - xlinka
    public Dictionary<string, float4x4>? BindPoses;

    public bool Skinned => Bones != null;
}

public sealed class UnityImportCandidate
{
    public enum Shape { Instance, Hierarchy }

    public enum Listing { World, Scene, OlderScene, Prefab, ModelFile }

    public string Name = "";
    public string SourcePath = "";
    public Shape Kind;
    public Listing Section;
    public UnityPackageAsset Model = null!;
    public bool IsAvatar;
    // clothing going on this avatar, its links and switches land on that avatar instead of staying in the package
    public Slot? WearOn;
    // active in the scene, the one the project shows, so it sorts first
    public bool StartsOn = true;
    // whole scene, imported by the world importer, not as one model
    public bool IsWorld;
    public UnityPackageAsset? WorldFile;
    public int WorldWeight;
    public int WorldObjects;
    // has somewhere to stand like a spawn point or terrain. anything else gets one of our floors
    public bool WorldHasGround;
    public float3? ViewPosition;
    // descriptor object scale. the viewpoint is measured with it applied, the import leaves it off
    public float ViewRootScale = 1f;
    public int Renderers;
    // avatar root scale in the project, applied to the model once everything is built
    public float3 RootScale = float3.One;
    // avatar root is a project object with the model under it, not the model itself
    public bool AuthoredRoot;
    public string ModelName = "";
    // no model file, every object, bone and mesh is the projects own and Model is the file listing them
    public bool OwnObjects;
    // humanoid table from the animator's avatar asset, when there are no model settings to hold one
    public UnityModelMeta? AvatarTable;
    // unpacked body, the paths its objects keep and the file meshes they draw, a file renderer with neither was deleted - xlinka
    public HashSet<string>? UnpackedPaths;
    public HashSet<long>? UnpackedMeshes;

    // Instance = renderer id inside the model -> material slot -> material GUID
    public readonly Dictionary<long, SortedDictionary<int, string>> MaterialsById = new();
    // Hierarchy = renderer game object name -> material GUIDs by slot
    public readonly Dictionary<string, List<string?>> MaterialsByName = new(StringComparer.Ordinal);
    // Instance = game object or renderer id -> switched on
    public readonly Dictionary<long, bool> ActiveById = new();
    public readonly Dictionary<long, bool> EnabledById = new();
    // Instance = transform id -> the pose fields the placement changed, "m_LocalScale.x" -> 1
    public readonly Dictionary<long, Dictionary<string, float>> TransformOverrides = new();
    // Instance = game object id -> the name the placement gave it, renderer id -> shape index -> weight 0..100
    public readonly Dictionary<long, string> NamesById = new();
    public readonly Dictionary<long, SortedDictionary<int, float>> ShapeWeights = new();
    // Hierarchy = game object name -> switched on, renderers game object name -> shape index -> weight 0..100
    public readonly Dictionary<string, bool> ActiveByName = new(StringComparer.Ordinal);
    public readonly Dictionary<string, SortedDictionary<int, float>> ShapeWeightsByName = new(StringComparer.Ordinal);
    // other model files placed inside it like outfits, eyes, props, each with its own overrides
    public readonly List<UnityModelPart> Parts = new();
    // made even when unreferenced, parents first
    public readonly List<UnityNodeRef> AddedObjects = new();
    public readonly List<UnityMeshRef> Meshes = new();

    // avatar parts, descriptor viseme mesh and shape names, every bone chain and collider
    public UnityDocument? Descriptor;
    public UnityNodeRef? VisemeMesh;
    public readonly List<string> VisemeShapes = new();
    public readonly List<UnityComponentRef> Chains = new();
    public readonly Dictionary<long, UnityComponentRef> Colliders = new();
    public readonly List<UnityComponentRef> Links = new();
    public readonly List<UnityComponentRef> Toggles = new();
    public readonly List<UnityComponentRef> Gestures = new();
    public readonly List<UnityComponentRef> Constraints = new();
    // chain solvers, joint limits and solve orders of a creature rig, Feature is the kind
    public readonly List<UnityComponentRef> RigParts = new();
    // contact receivers, zones that set a parameter while touched
    public readonly List<UnityComponentRef> Contacts = new();
    // seats on the avatar for other users to sit in
    public readonly List<UnityComponentRef> Stations = new();
    public readonly Dictionary<string, UnityNodeRef> NodesByPath = new(StringComparer.Ordinal);
    public readonly HashSet<string> SwappedMaterials = new(StringComparer.OrdinalIgnoreCase);
    // features with no equivalent here, by feature name
    public readonly SortedDictionary<string, int> LeftBehind = new(StringComparer.Ordinal);
    // setup read warnings, e.g. placements of files the package doesn't have
    public readonly List<string> Notes = new();
    // transform ref from the project file to a node, for fields inside the parts
    public Func<long, UnityNodeRef?> ResolveTransform = _ => null;
    // same for a game object ref
    public Func<long, UnityNodeRef?> ResolveObject = _ => null;
    // and a component ref like a renderer to the object its on
    public Func<long, UnityNodeRef?> ResolveComponent = _ => null;

    // scene or prefab avatars are found from a light read, the full setup is only read when picked
    internal UnityPackageAsset? SetupFile;
    internal long SetupRoot;
    private bool _prepared = true;

    public bool IsPrepared => _prepared;

    public string Label => (IsAvatar ? "Avatar: " : "Model: ") + Name;

    public string SourceName => System.IO.Path.GetFileNameWithoutExtension(SourcePath);

    internal void AwaitPrepare(UnityPackageAsset file, long root)
    {
        SetupFile = file;
        SetupRoot = root;
        _prepared = false;
    }

    // reads the full setup once. safe off the world thread
    public void Prepare(UnityPackageArchive archive)
    {
        if (_prepared || SetupFile == null)
            return;
        lock (this)
        {
            if (_prepared)
                return;
            UnitySceneCandidates.Fill(this, new UnityDocumentCache(archive), SetupFile, SetupRoot);
            _prepared = true;
        }
    }

    public IEnumerable<string> MaterialGuids()
    {
        foreach (var slots in MaterialsById.Values)
            foreach (var guid in slots.Values)
                yield return guid;
        foreach (var list in MaterialsByName.Values)
            foreach (var guid in list)
                if (guid != null)
                    yield return guid;
        foreach (var part in Parts)
            foreach (var slots in part.MaterialsById.Values)
                foreach (var guid in slots.Values)
                    yield return guid;
        foreach (var guid in SwappedMaterials)
            yield return guid;
        foreach (var mesh in Meshes)
            foreach (var guid in mesh.Materials)
                if (guid != null)
                    yield return guid;
    }
}

public static class UnityCandidateFinder
{
    private const int TransformClass = 4;
    private const int RectTransformClass = 224;
    private const int MeshRendererClass = 23;
    private const int MeshFilterClass = 33;
    private const int SkinnedMeshRendererClass = 137;
    private const int MonoBehaviourClass = 114;

    private static readonly HashSet<string> ModelExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".fbx", ".obj", ".dae", ".gltf", ".glb", ".3ds", ".blend",
    };

    internal static bool IsModelFile(UnityPackageAsset asset) => ModelExtensions.Contains(asset.Extension);

    public static List<UnityImportCandidate> Find(UnityPackageArchive archive, List<string>? notes = null)
    {
        var found = new List<UnityImportCandidate>();
        var cache = new UnityDocumentCache(archive);
        foreach (var asset in archive.ByGuid.Values.OrderBy(a => a.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (asset.File == null || (asset.Extension != ".unity" && asset.Extension != ".prefab"))
                continue;
            int before = found.Count;
            UnityPrefabGraph? graph = null;
            try
            {
                graph = UnityPrefabGraph.Build(cache, asset, full: false);
            }
            catch (Exception ex)
            {
                notes?.Add($"{asset.Path}: could not be read ({ex.Message})");
            }
            if (graph != null)
            {
                UnitySceneCandidates.Find(graph, found);
                UnityWorldCandidates.Find(graph, found);
            }

            var covered = new HashSet<long>();
            for (int i = before; i < found.Count; i++)
                if (!found[i].IsWorld)
                    covered.Add(found[i].SetupRoot);
            var docs = cache.Documents(asset);
            if (docs != null)
                new FileReader(archive, asset, docs, found, notes, covered).Read();
        }

        // every model file as itself
        foreach (var asset in archive.ByGuid.Values)
        {
            if (asset.File == null || !ModelExtensions.Contains(asset.Extension))
                continue;
            found.Add(new UnityImportCandidate
            {
                Name = asset.Name,
                SourcePath = asset.Path,
                Kind = UnityImportCandidate.Shape.Instance,
                Section = UnityImportCandidate.Listing.ModelFile,
                Model = asset,
            });
        }

        // the scene whose avatar wears the biggest model is the one the package is for, a bundled tools demo scenes
        // with their small sample bodies come after it. kept per file so one scenes avatars stay together -xlinka
        var body = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in found)
            if (c.IsAvatar && c.Model != null && IsModelFile(c.Model))
                body[c.SourcePath] = System.Math.Max(body.GetValueOrDefault(c.SourcePath), c.Model.Size);

        return found
            .OrderBy(c => c.Section)
            .ThenByDescending(c => c.WorldWeight)
            .ThenBy(c => UnitySceneCandidates.Rank(c.SourcePath))
            .ThenByDescending(c => UnitySceneCandidates.Version(c.SourcePath))
            .ThenByDescending(c => body.GetValueOrDefault(c.SourcePath))
            .ThenBy(c => c.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(c => c.IsAvatar)
            .ThenByDescending(c => c.StartsOn)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---- what a project's scripts become ----

    // descriptor detected by what it holds, a viewpoint, not by script id
    internal static bool IsDescriptor(UnityDocument d) => d.ClassId == MonoBehaviourClass && (d["ViewPosition"] != null || d["viewPosition"] != null);

    internal static float3? Vector(UnityNode? node)
        => node == null ? null : new float3(node["x"]?.Float() ?? 0f, node["y"]?.Float() ?? 0f, node["z"]?.Float() ?? 0f);

    // descriptor lip sync = a viseme mesh and 15 shape names in the usual order, both field spellings
    internal static void ReadVisemes(UnityImportCandidate candidate)
    {
        var descriptor = candidate.Descriptor;
        if (descriptor == null)
            return;
        long mesh = (descriptor["VisemeSkinnedMesh"] ?? descriptor["bodyMesh"])?.Ref.FileId ?? 0;
        var shapes = (descriptor["VisemeBlendShapes"] ?? descriptor["visemeBlendshapes"]) as UnitySeq;
        if (mesh == 0 || shapes == null || shapes.Items.Count == 0)
            return;
        candidate.VisemeMesh = candidate.ResolveComponent(mesh);
        if (candidate.VisemeMesh == null)
            return;
        foreach (var item in shapes.Items)
            candidate.VisemeShapes.Add(item.Text ?? "");
    }

    // a bone chain, collider, constraint, contact, seat or feature document becomes a candidate part, anything else is dropped
    internal static void Classify(UnityImportCandidate candidate, UnityDocument d, UnityNodeRef node)
    {
        if (d.Stripped)
            return;
        if (UnityAvatarBuilder.CollectAudio(candidate, d, node))
            return;
        if (UnityAvatarBuilder.CollectSockets(candidate, d, node))
            return;
        if (ConstraintClasses.TryGetValue(d.ClassId, out var constraintKind))
        {
            candidate.Constraints.Add(new UnityComponentRef { Type = UnityComponentRef.Kind.Constraint, FileId = d.FileId, Node = node, Doc = d, Feature = constraintKind });
            return;
        }
        if (d.ClassId != MonoBehaviourClass)
            return;
        if (UnityBuildTools.Collect(candidate, d, node))
            return;
        var features = VrcFuryFeatures(d);
        if (features.Count > 0)
        {
            foreach (var (name, data) in features)
                CollectFeature(candidate, d, name, data, node);
            return;
        }
        if (VrcConstraintKind(d) is { } vrcKind)
        {
            candidate.Constraints.Add(new UnityComponentRef { Type = UnityComponentRef.Kind.Constraint, FileId = d.FileId, Node = node, Doc = d, Feature = vrcKind });
            return;
        }
        if (UnityAvatarBuilder.RigPartKind(d, null) is { } rigKind)
        {
            candidate.RigParts.Add(new UnityComponentRef
            {
                Type = UnityComponentRef.Kind.Rig,
                FileId = d.FileId,
                Node = node,
                Doc = d,
                Feature = rigKind,
                Enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0
            });
            return;
        }
        if (d["stationEnterPlayerLocation"] != null && d["PlayerMobility"] != null)
        {
            candidate.Stations.Add(new UnityComponentRef
            {
                Type = UnityComponentRef.Kind.Station,
                FileId = d.FileId,
                Node = node,
                Doc = d,
                Enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0
            });
            return;
        }
        if (d["receiverType"] != null && d["collisionTags"] != null && d["parameter"] != null)
        {
            if (!string.IsNullOrEmpty(d["parameter"]?.Text))
                candidate.Contacts.Add(new UnityComponentRef
                {
                    Type = UnityComponentRef.Kind.Contact,
                    FileId = d.FileId,
                    Node = node,
                    Doc = d,
                    Feature = d["parameter"]!.Text!,
                    Enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0
                });
            return;
        }
        UnityComponentRef.Kind kind;
        if (d["pull"] != null && d["spring"] != null && d["rootTransform"] != null)
            kind = UnityComponentRef.Kind.PhysBone;
        else if (d["shapeType"] != null && d["radius"] != null && d["rootTransform"] != null)
            kind = UnityComponentRef.Kind.PhysBoneCollider;
        else if (d["m_Root"] != null && d["m_Elasticity"] != null)
            kind = UnityComponentRef.Kind.DynamicBone;
        else if (d["m_Direction"] != null && d["m_Radius"] != null && d["m_Bound"] != null)
            kind = UnityComponentRef.Kind.DynamicBoneCollider;
        else
            return;
        var part = new UnityComponentRef { Type = kind, FileId = d.FileId, Node = node, Doc = d, Enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0 };
        if (kind is UnityComponentRef.Kind.PhysBone or UnityComponentRef.Kind.DynamicBone)
            candidate.Chains.Add(part);
        else
            candidate.Colliders[d.FileId] = part;
    }

    private static readonly Dictionary<int, string> ConstraintClasses = new()
    {
        [1773428102] = "Parent",
        [1818360608] = "Position",
        [1818360609] = "Rotation",
        [1818360610] = "Scale",
        [895512359] = "Aim",
        [1183024399] = "LookAt",
    };

    // avatar constraint scripts share one field set, each kind adds its own
    private static string? VrcConstraintKind(UnityDocument d)
    {
        if (d["GlobalWeight"] == null || d["Sources"] == null || d["IsActive"] == null)
            return null;
        if (d["AimAxis"] != null)
            return "VrcAim";
        if (d["Roll"] != null && d["UseUpTransform"] != null)
            return "VrcLookAt";
        if (d["ScaleAtRest"] != null)
            return "VrcScale";
        if (d["PositionOffset"] != null)
            return "VrcPosition";
        if (d["RotationOffset"] != null && d["PositionAtRest"] == null)
            return "VrcRotation";
        return "VrcParent";
    }

    // feature component, name and settings, found by the contents reference id
    // older saves keep an empty content and list every feature of the component under config features instead, one
    // component can hold several. dropping those lost every link, switch and icon they carried -xlinka
    private static List<(string Name, UnityNode Data)> VrcFuryFeatures(UnityDocument d)
    {
        var found = new List<(string Name, UnityNode Data)>();
        if (d["references"]?["RefIds"] is not UnitySeq refs)
            return found;
        var rids = new List<string>();
        if (d["content"]?["rid"]?.Text is { } content)
            rids.Add(content);
        if (d["config"]?["features"] is UnitySeq listed)
            foreach (var item in listed.Items)
                if (item["rid"]?.Text is { } rid)
                    rids.Add(rid);
        foreach (var rid in rids.Distinct())
        {
            foreach (var item in refs.Items)
            {
                if (item["rid"]?.Text != rid)
                    continue;
                var type = item["type"];
                if (type?["class"]?.Text is { Length: > 0 } name && item["data"] is { } data && type["asm"]?.Text == "VRCFury")
                    found.Add((name, data));
                break;
            }
        }
        return found;
    }

    // build-time cleanup features, nothing to carry and nothing lost
    private static readonly HashSet<string> BuildOnlyFeatures = new(StringComparer.Ordinal)
    {
        "DirectTreeOptimizer", "BlendshapeOptimizer", "MmdCompatibility", "FixWriteDefaults", "AnimatorLayerControlOptimizer",
    };

    private static void CollectFeature(UnityImportCandidate candidate, UnityDocument d, string name, UnityNode data, UnityNodeRef node)
    {
        if ((d["m_Enabled"]?.Int(1) ?? 1) == 0)
            return;
        var part = new UnityComponentRef { FileId = d.FileId, Node = node, Doc = d, Data = data, Feature = name };
        switch (name)
        {
            case "ArmatureLink":
                part.Type = UnityComponentRef.Kind.ArmatureLink;
                candidate.Links.Add(part);
                return;
            case "Toggle":
            case "WorldConstraint":
                part.Type = UnityComponentRef.Kind.Toggle;
                candidate.Toggles.Add(part);
                NoteMaterials(candidate, d, data["state"]);
                return;
            case "GestureDriver":
                part.Type = UnityComponentRef.Kind.Gestures;
                candidate.Gestures.Add(part);
                if (data["gestures"] is UnitySeq gestures)
                    foreach (var gesture in gestures.Items)
                        NoteMaterials(candidate, d, gesture["state"]);
                return;
            // ours blinks on its own, only a blink that changes something else stays behind
            case "Blinking" when !(data["state"]?["actions"] is UnitySeq { Items.Count: > 0 }):
                return;
        }
        if (UnityBuildTools.Collect(candidate, part))
            return;
        if (!BuildOnlyFeatures.Contains(name))
            candidate.LeftBehind[name] = candidate.LeftBehind.GetValueOrDefault(name) + 1;
    }

    private static void NoteMaterials(UnityImportCandidate candidate, UnityDocument d, UnityNode? state)
    {
        var references = UnityVrcFury.References(d);
        foreach (var action in UnityVrcFury.AllActions(state, references))
        {
            if (action.Class == "MaterialAction" && UnityVrcFury.Guid(action.Data["mat"]) is { } guid)
                candidate.SwappedMaterials.Add(guid);
        }
    }

    // EditorOnly objects are stripped at build with everything under them
    internal static bool IsEditorOnly(UnityDocument gameObject) => gameObject["m_TagString"]?.Text == "EditorOnly";

    // plain or skinned mesh on a project-made object, kept to build where the object lands
    internal static void CollectMesh(UnityImportCandidate candidate, IEnumerable<UnityDocument> components, UnityNodeRef node, UnityPackageArchive archive)
    {
        UnityDocument? filter = null, renderer = null, skinned = null;
        foreach (var d in components)
        {
            if (d.Stripped)
                continue;
            if (d.ClassId == MeshFilterClass)
                filter = d;
            else if (d.ClassId == MeshRendererClass)
                renderer = d;
            else if (d.ClassId == SkinnedMeshRendererClass)
                skinned = d;
        }
        if (skinned != null)
        {
            CollectSkinned(candidate, skinned, node, archive);
            return;
        }
        var mesh = filter?["m_Mesh"]?.Ref ?? default;
        if (renderer == null || mesh.FileId == 0)
            return;
        var made = new UnityMeshRef { Node = node, MeshGuid = mesh.Guid, MeshFileId = mesh.FileId, Enabled = (renderer["m_Enabled"]?.Int(1) ?? 1) != 0 };
        if (renderer["m_Materials"] is UnitySeq materials)
            foreach (var m in materials.Items)
                made.Materials.Add(m.Ref.Guid);
        candidate.Meshes.Add(made);
    }

    // skinned renderer over a mesh asset. one over the body's own model file comes with that model, one over a second
    // model file is read out of that file. a plug mesh of its own on added bones vanished without a word before - xlinka
    // bones go by the renderer's own list, the asset's bone table only numbers them
    private static void CollectSkinned(UnityImportCandidate candidate, UnityDocument renderer, UnityNodeRef node, UnityPackageArchive archive)
    {
        var mesh = renderer["m_Mesh"]?.Ref ?? default;
        if (mesh.IsNull)
            return;
        var asset = archive.Find(mesh.Guid);
        if (asset?.File == null)
        {
            candidate.Notes.Add($"'{node.Name}' draws a mesh that is not in the package.");
            return;
        }
        if (IsModelFile(asset) && (candidate.Model == null || string.Equals(asset.Guid, candidate.Model.Guid, StringComparison.OrdinalIgnoreCase)))
            return;
        var made = new UnityMeshRef
        {
            Node = node,
            MeshGuid = mesh.Guid,
            MeshFileId = mesh.FileId,
            Enabled = (renderer["m_Enabled"]?.Int(1) ?? 1) != 0,
            Bones = new List<UnityNodeRef?>(),
        };
        if (renderer["m_Materials"] is UnitySeq materials)
            foreach (var m in materials.Items)
                made.Materials.Add(m.Ref.Guid);
        if (renderer["m_Bones"] is UnitySeq bones)
            foreach (var bone in bones.Items)
                made.Bones.Add(bone.Ref.FileId != 0 ? candidate.ResolveTransform(bone.Ref.FileId) : null);
        if (renderer["m_BlendShapeWeights"] is UnitySeq { Items.Count: > 0 } weights)
        {
            made.ShapeWeights = new List<float>(weights.Items.Count);
            foreach (var weight in weights.Items)
                made.ShapeWeights.Add(weight.Float());
        }
        candidate.Meshes.Add(made);
    }

    // model files take precedence over project mesh assets - xlinka
    internal static (bool Own, bool Skinned) OwnDrawing(UnitySceneObject root, UnityPackageArchive archive)
    {
        bool drawn = false, skinned = false;
        var stack = new Stack<UnitySceneObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var obj = stack.Pop();
            if (obj.EditorOnly)
                continue;
            if (obj.Part != null)
                return (false, false);
            foreach (var child in obj.Children)
                stack.Push(child);
            bool hasRenderer = obj.Components.Any(c => c.ClassId == MeshRendererClass);
            foreach (var d in obj.Components)
            {
                if (d.Stripped || !(d.ClassId == SkinnedMeshRendererClass || (d.ClassId == MeshFilterClass && hasRenderer)))
                    continue;
                var mesh = d["m_Mesh"]?.Ref ?? default;
                if (mesh.IsNull)
                    continue;
                var asset = archive.Find(mesh.Guid);
                if (asset?.File != null && IsModelFile(asset))
                    return (false, false);
                if (asset?.File == null && !UnityAddedMeshes.IsBuiltin(mesh.Guid))
                    continue;
                drawn = true;
                skinned |= d.ClassId == SkinnedMeshRendererClass;
            }
        }
        return (drawn, skinned);
    }

    internal static void MarkAvatar(UnityImportCandidate candidate, UnityDocument descriptor, float rootScale)
    {
        candidate.IsAvatar = true;
        candidate.Descriptor = descriptor;
        candidate.ViewPosition = Vector(descriptor["ViewPosition"] ?? descriptor["viewPosition"]);
        float scale = MathF.Abs(rootScale);
        candidate.ViewRootScale = scale > 1e-4f ? scale : 1f;
    }

    private sealed class FileReader
    {
        private readonly UnityPackageArchive _archive;
        private readonly UnityPackageAsset _file;
        private readonly List<UnityDocument> _docs;
        private readonly List<UnityImportCandidate> _found;
        private readonly List<string>? _notes;
        private readonly Dictionary<long, UnityDocument> _byId = new();
        // Transform id -> its game object id, game object id -> its transform id
        private readonly Dictionary<long, long> _transformObject = new();
        private readonly Dictionary<long, long> _objectTransform = new();
        // Game object id -> descriptor document on it
        private readonly Dictionary<long, UnityDocument> _descriptors = new();
        // Game object id -> its other components
        private readonly Dictionary<long, List<UnityDocument>> _components = new();
        // one node per transform, so every ref to the same added object gets the same node
        private readonly Dictionary<long, UnityNodeRef?> _nodes = new();
        // transform id -> extra model file rooted there
        private readonly Dictionary<long, UnityModelPart> _partRoots = new();

        private readonly HashSet<long> _covered;

        public FileReader(UnityPackageArchive archive, UnityPackageAsset file, List<UnityDocument> docs,
            List<UnityImportCandidate> found, List<string>? notes, HashSet<long> covered)
        {
            _archive = archive;
            _file = file;
            _docs = docs;
            _found = found;
            _notes = notes;
            _covered = covered;
        }

        public void Read()
        {
            foreach (var d in _docs)
                _byId[d.FileId] = d;
            foreach (var d in _docs)
            {
                if (d.ClassId is TransformClass or RectTransformClass)
                {
                    long go = d["m_GameObject"]?.Ref.FileId ?? 0;
                    _transformObject[d.FileId] = go;
                    if (go != 0)
                        _objectTransform[go] = d.FileId;
                }
                else
                {
                    if (IsDescriptor(d))
                    {
                        long go = d["m_GameObject"]?.Ref.FileId ?? 0;
                        if (go != 0)
                            _descriptors[go] = d;
                    }
                    if (!d.Stripped && d.ClassId != 1 && d["m_GameObject"]?.Ref.FileId is long owner and not 0)
                    {
                        if (!_components.TryGetValue(owner, out var list))
                            _components[owner] = list = new List<UnityDocument>();
                        list.Add(d);
                    }
                }
            }

            foreach (var d in _docs)
            {
                if (d.ClassId != TransformClass && d.ClassId != RectTransformClass)
                    continue;
                if (d.Stripped || (d["m_Father"]?.Ref.FileId ?? 0) != 0)
                    continue;
                long go = d["m_GameObject"]?.Ref.FileId ?? 0;
                if (_byId.TryGetValue(go, out var root) && !root.Stripped && !_covered.Contains(go) && !IsEditorOnly(root))
                    ReadHierarchy(root, d);
            }
        }

        private UnityNodeRef LocalPose(UnityDocument t)
        {
            long go = t["m_GameObject"]?.Ref.FileId ?? 0;
            var p = t["m_LocalPosition"];
            var r = t["m_LocalRotation"];
            var s = t["m_LocalScale"];
            return new UnityNodeRef
            {
                Name = _byId.TryGetValue(go, out var obj) ? obj["m_Name"]?.Text ?? "" : "",
                Active = (obj?["m_IsActive"]?.Int(1) ?? 1) != 0,
                Position = p == null ? float3.Zero : new float3(p["x"]?.Float() ?? 0f, p["y"]?.Float() ?? 0f, p["z"]?.Float() ?? 0f),
                Rotation = r == null ? floatQ.Identity : new floatQ(r["x"]?.Float() ?? 0f, r["y"]?.Float() ?? 0f, r["z"]?.Float() ?? 0f, r["w"]?.Float(1f) ?? 1f),
                Scale = s == null ? float3.One : new float3(s["x"]?.Float(1f) ?? 1f, s["y"]?.Float(1f) ?? 1f, s["z"]?.Float(1f) ?? 1f),
            };
        }

        private UnityNodeRef? ComponentNode(UnityImportCandidate candidate, long id)
        {
            if (id == 0 || !_byId.TryGetValue(id, out var component))
                return null;
            if (component.Stripped)
                return new UnityNodeRef { ModelId = component["m_CorrespondingSourceObject"]?.Ref.FileId ?? 0 };
            long go = component["m_GameObject"]?.Ref.FileId ?? 0;
            return go != 0 ? ObjectNode(candidate, go) : null;
        }

        private UnityNodeRef? ObjectNode(UnityImportCandidate candidate, long go)
        {
            if (_byId.TryGetValue(go, out var owner) && owner.Stripped)
                return new UnityNodeRef { ModelId = owner["m_CorrespondingSourceObject"]?.Ref.FileId ?? 0 };
            return _objectTransform.TryGetValue(go, out long transform) ? candidate.ResolveTransform(transform) : null;
        }

        private long Father(long transform) => _byId.TryGetValue(transform, out var t) ? t["m_Father"]?.Ref.FileId ?? 0 : 0;

        private string NameOf(long transform)
        {
            long go = _transformObject.GetValueOrDefault(transform);
            return _byId.TryGetValue(go, out var obj) ? obj["m_Name"]?.Text ?? "" : "";
        }

        // part a transform is in and its path under the part root, "" for the root
        private (UnityModelPart Part, string Path)? InPart(long transform)
        {
            var names = new List<string>();
            long t = transform;
            for (int guard = 0; t != 0 && guard < 512; guard++)
            {
                if (_partRoots.TryGetValue(t, out var part))
                {
                    names.Reverse();
                    return (part, string.Join('/', names));
                }
                names.Add(NameOf(t));
                t = Father(t);
            }
            return null;
        }

        // name path under the hierarchy root, matching how the model file names its nodes. inside a part it's that
        // model's node, by the id its path under the part root gives
        private UnityNodeRef? HierarchyNode(long transformId, long rootTransform)
        {
            if (_nodes.TryGetValue(transformId, out var known))
                return known;
            var names = new List<string>();
            long t = transformId;
            for (int guard = 0; t != 0 && t != rootTransform && guard < 512; guard++)
            {
                if (!_byId.TryGetValue(t, out var transform))
                    return null;
                long go = transform["m_GameObject"]?.Ref.FileId ?? 0;
                names.Add(_byId.TryGetValue(go, out var obj) ? obj["m_Name"]?.Text ?? "" : "");
                t = transform["m_Father"]?.Ref.FileId ?? 0;
            }
            if (t != rootTransform)
                return null;
            names.Reverse();
            if (InPart(transformId) is { } inside)
            {
                var partNode = inside.Path.Length == 0
                    ? inside.Part.Root.Node
                    : new UnityNodeRef
                    {
                        ModelId = UnityModelMeta.ObjectId("Transform", inside.Path, withRootLevel: true),
                        ModelIdAlt = UnityModelMeta.ObjectId("Transform", inside.Path, withRootLevel: false),
                        Part = inside.Part,
                        Name = names.Count > 0 ? names[^1] : "",
                    };
                _nodes[transformId] = partNode;
                return partNode;
            }
            var node = _byId.TryGetValue(transformId, out var self) ? LocalPose(self) : new UnityNodeRef();
            node.Path = string.Join('/', names);
            _nodes[transformId] = node;
            if (transformId != rootTransform && self != null)
                node.Parent = HierarchyNode(self["m_Father"]?.Ref.FileId ?? 0, rootTransform);
            return node;
        }

        private List<long> Ancestry(long transform)
        {
            var chain = new List<long>();
            for (long t = transform; t != 0 && chain.Count < 512; t = Father(t))
                chain.Add(t);
            chain.Reverse();
            return chain;
        }

        private bool IsUnder(long transform, long ancestor)
        {
            for (long t = transform; t != 0; t = Father(t))
                if (t == ancestor)
                    return true;
            return false;
        }

        private long CommonAncestor(List<long> transforms)
        {
            List<long>? common = null;
            foreach (var t in transforms)
            {
                var chain = Ancestry(t);
                if (common == null)
                {
                    common = chain;
                    continue;
                }
                int n = 0;
                while (n < common.Count && n < chain.Count && common[n] == chain[n])
                    n++;
                common.RemoveRange(n, common.Count - n);
            }
            return common is { Count: > 0 } ? common[^1] : 0;
        }

        private void ReadHierarchy(UnityDocument root, UnityDocument rootTransform)
        {
            var objects = new List<long>();
            var stack = new Stack<long>();
            stack.Push(rootTransform.FileId);
            while (stack.Count > 0)
            {
                long t = stack.Pop();
                if (!_byId.TryGetValue(t, out var transform))
                    continue;
                if (_transformObject.TryGetValue(t, out long go) && go != 0)
                {
                    // EditorOnly, stripped from every build with everything under it
                    if (_byId.TryGetValue(go, out var obj) && IsEditorOnly(obj))
                        continue;
                    objects.Add(go);
                }
                if (transform["m_Children"] is UnitySeq children)
                    foreach (var child in children.Items)
                        stack.Push(child.Ref.FileId);
            }
            var inTree = new HashSet<long>(objects);

            var candidate = new UnityImportCandidate
            {
                Name = root["m_Name"]?.Text ?? _file.Name,
                SourcePath = _file.Path,
                Kind = UnityImportCandidate.Shape.Hierarchy,
                Section = UnitySceneCandidates.ListingOf(_file.Path),
            };
            var meshFiles = new Dictionary<long, string>();
            foreach (var d in _docs)
                if (d.ClassId == MeshFilterClass && d["m_Mesh"]?.Ref.Guid is { } guid)
                    meshFiles[d["m_GameObject"]?.Ref.FileId ?? 0] = guid;

            var renderers = new List<(UnityDocument Doc, long Go, string? Mesh)>();
            var modelVotes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in _docs)
            {
                if (d.ClassId != SkinnedMeshRendererClass && d.ClassId != MeshRendererClass)
                    continue;
                long go = d["m_GameObject"]?.Ref.FileId ?? 0;
                if (!inTree.Contains(go) || !_byId.ContainsKey(go))
                    continue;
                string? meshGuid = d.ClassId == SkinnedMeshRendererClass ? d["m_Mesh"]?.Ref.Guid : meshFiles.GetValueOrDefault(go);
                renderers.Add((d, go, meshGuid));
                if (meshGuid != null)
                    modelVotes[meshGuid] = modelVotes.GetValueOrDefault(meshGuid) + 1;
            }
            if (renderers.Count == 0)
                return;

            var model = modelVotes.OrderByDescending(v => v.Value)
                .Select(v => _archive.Find(v.Key))
                .FirstOrDefault(a => a?.File != null && ModelExtensions.Contains(a.Extension));
            if (model == null)
            {
                // meshes the package carries and built-in shapes belong to the scene reader, this is for real
                // absences
                // a text label has a renderer and no mesh, that isnt a missing mesh
                if (modelVotes.Count > 0 && modelVotes.Keys.All(k => _archive.Find(k)?.File == null && !UnityAddedMeshes.IsBuiltin(k)))
                    _notes?.Add($"{_file.Path}: '{candidate.Name}' draws meshes that are not in the package.");
                return;
            }
            candidate.Model = model;

            var leftOut = new List<string>();
            var parts = new List<(long Root, UnityModelPart Part)>();
            foreach (var (guid, _) in modelVotes.OrderByDescending(v => v.Value))
            {
                var file = _archive.Find(guid);
                if (file?.File == null || !ModelExtensions.Contains(file.Extension) || string.Equals(guid, model.Guid, StringComparison.OrdinalIgnoreCase))
                    continue;
                var tops = new List<long>();
                foreach (var r in renderers)
                {
                    if (!string.Equals(r.Mesh, guid, StringComparison.OrdinalIgnoreCase) || !_objectTransform.TryGetValue(r.Go, out long at))
                        continue;
                    tops.Add(at);
                    if (r.Doc.ClassId == SkinnedMeshRendererClass && r.Doc["m_RootBone"]?.Ref.FileId is long bone and not 0)
                        tops.Add(bone);
                }
                long partRoot = tops.Count > 0 ? CommonAncestor(tops) : 0;
                bool shared = partRoot == 0 || partRoot == rootTransform.FileId || !IsUnder(partRoot, rootTransform.FileId)
                    || _partRoots.Keys.Any(other => IsUnder(other, partRoot) || IsUnder(partRoot, other))
                    || renderers.Any(r => string.Equals(r.Mesh, model.Guid, StringComparison.OrdinalIgnoreCase)
                        && _objectTransform.TryGetValue(r.Go, out long body) && IsUnder(body, partRoot));
                if (shared || !_byId.TryGetValue(partRoot, out var rootDoc))
                {
                    leftOut.Add(file.Path);
                    continue;
                }
                var pose = LocalPose(rootDoc);
                var part = new UnityModelPart { Model = file };
                part.Root = new UnitySceneObject
                {
                    Name = pose.Name,
                    Active = pose.Active,
                    Position = pose.Position,
                    Rotation = pose.Rotation,
                    Scale = pose.Scale,
                    Part = part,
                    IsPartRoot = true,
                };
                _partRoots[partRoot] = part;
                parts.Add((partRoot, part));
                candidate.Parts.Add(part);
            }
            if (leftOut.Count > 0)
                _notes?.Add($"{_file.Path}: '{candidate.Name}' also draws from {string.Join(", ", leftOut)} where the body's own objects are; that is left out.");

            var madeMeshes = new List<long>();
            foreach (var (d, go, mesh) in renderers)
            {
                var owner = _byId[go];
                var name = owner["m_Name"]?.Text ?? "";
                var list = new List<string?>();
                if (d["m_Materials"] is UnitySeq materials)
                    foreach (var m in materials.Items)
                        list.Add(m.Ref.Guid);
                bool enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
                // every saved renderer weight, zeros too, they override the files defaults. without them weapons
                // hidden behind shapes at 100 show up in every bloody hand
                SortedDictionary<int, float>? weights = null;
                if (d.ClassId == SkinnedMeshRendererClass && d["m_BlendShapeWeights"] is UnitySeq saved && saved.Items.Count > 0)
                {
                    weights = new SortedDictionary<int, float>();
                    for (int i = 0; i < saved.Items.Count; i++)
                        weights[i] = saved.Items[i].Float();
                }
                var file = mesh != null ? _archive.Find(mesh) : null;
                bool fromModel = file?.File != null && ModelExtensions.Contains(file.Extension);
                if (!fromModel && (d.ClassId == MeshRendererClass || file?.File != null))
                {
                    madeMeshes.Add(go);
                    continue;
                }
                if (_objectTransform.TryGetValue(go, out long at) && InPart(at) is { } inside)
                {
                    string type = d.ClassId == SkinnedMeshRendererClass ? "SkinnedMeshRenderer" : "MeshRenderer";
                    var slots = new SortedDictionary<int, string>();
                    for (int i = 0; i < list.Count; i++)
                        if (list[i] is { } g)
                            slots[i] = g;
                    foreach (bool withRoot in new[] { true, false })
                    {
                        long id = UnityModelMeta.ObjectId(type, inside.Path, withRoot);
                        inside.Part.MaterialsById[id] = slots;
                        if (!enabled)
                            inside.Part.EnabledById[id] = false;
                        if (weights != null)
                            inside.Part.ShapeWeights[id] = weights;
                    }
                    continue;
                }
                candidate.MaterialsByName[name] = list;
                if (weights != null)
                    candidate.ShapeWeightsByName[name] = weights;
                candidate.Renderers++;
                if (!enabled)
                    candidate.ActiveByName[name] = false;
            }

            // only unique names may disable model objects or a helper named Head can hide the real head - xlinka
            var named = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var go in objects)
                if (_byId.TryGetValue(go, out var each) && each["m_Name"]?.Text is { } eachName)
                    named[eachName] = named.GetValueOrDefault(eachName) + 1;
            foreach (var go in objects)
            {
                if (!_byId.TryGetValue(go, out var obj))
                    continue;
                if ((obj["m_IsActive"]?.Int(1) ?? 1) == 0)
                {
                    if (_objectTransform.TryGetValue(go, out long at) && InPart(at) is { } inside)
                    {
                        if (inside.Path.Length > 0)
                            foreach (bool withRoot in new[] { true, false })
                                inside.Part.ActiveById[UnityModelMeta.GameObjectId(inside.Path, withRoot)] = false;
                    }
                    else if (named.GetValueOrDefault(obj["m_Name"]?.Text ?? "") <= 1)
                    {
                        candidate.ActiveByName[obj["m_Name"]?.Text ?? ""] = false;
                    }
                }
                if (_descriptors.TryGetValue(go, out var descriptor) && !candidate.IsAvatar)
                {
                    float scale = _objectTransform.TryGetValue(go, out long t) && _byId.TryGetValue(t, out var transform) && !transform.Stripped
                        ? transform["m_LocalScale"]?["y"]?.Float(1f) ?? 1f
                        : 1f;
                    MarkAvatar(candidate, descriptor, scale);
                }
            }

            var rootTransformId = rootTransform.FileId;
            candidate.ResolveTransform = id => HierarchyNode(id, rootTransformId);
            candidate.ResolveObject = go => ObjectNode(candidate, go);
            candidate.ResolveComponent = id => ComponentNode(candidate, id);
            foreach (var (partRoot, part) in parts)
            {
                part.Root.Node = new UnityNodeRef
                {
                    ModelId = UnityModelPart.RootTransform,
                    Part = part,
                    Name = part.Root.Name,
                    Active = part.Root.Active,
                    Position = part.Root.Position,
                    Rotation = part.Root.Rotation,
                    Scale = part.Root.Scale,
                };
                _nodes[partRoot] = part.Root.Node;
                part.Root.Node.Parent = HierarchyNode(Father(partRoot), rootTransformId);
            }
            foreach (var go in objects)
            {
                if (!_objectTransform.TryGetValue(go, out long transform) || HierarchyNode(transform, rootTransformId) is not { } node)
                    continue;
                candidate.NodesByPath.TryAdd(node.Part == null && node.Path != null ? node.Path : PathOf(transform, rootTransformId), node);
                if (transform != rootTransformId)
                    KeepPose(candidate, transform, rootTransformId);
            }
            ReadVisemes(candidate);
            foreach (var d in _docs)
            {
                long go = d["m_GameObject"]?.Ref.FileId ?? 0;
                if (go == 0 || !inTree.Contains(go) || ObjectNode(candidate, go) is not { } node)
                    continue;
                Classify(candidate, d, node);
            }
            foreach (var go in madeMeshes)
                if (ObjectNode(candidate, go) is { } node && _components.TryGetValue(go, out var components))
                    CollectMesh(candidate, components, node, _archive);

            _found.Add(candidate);
        }

        // an unpacked tree writes every objects pose and the model node takes it from there, not from the file. a
        // project can move a whole armature this way with fuck all marking it as an override
        private void KeepPose(UnityImportCandidate candidate, long transform, long rootTransform)
        {
            if (!_byId.TryGetValue(transform, out var doc) || doc.Stripped)
                return;
            var pose = LocalPose(doc);
            var fields = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["m_LocalPosition.x"] = pose.Position.x,
                ["m_LocalPosition.y"] = pose.Position.y,
                ["m_LocalPosition.z"] = pose.Position.z,
                ["m_LocalRotation.x"] = pose.Rotation.x,
                ["m_LocalRotation.y"] = pose.Rotation.y,
                ["m_LocalRotation.z"] = pose.Rotation.z,
                ["m_LocalRotation.w"] = pose.Rotation.w,
                ["m_LocalScale.x"] = pose.Scale.x,
                ["m_LocalScale.y"] = pose.Scale.y,
                ["m_LocalScale.z"] = pose.Scale.z,
            };
            if (InPart(transform) is not { } inside)
                candidate.TransformOverrides[UnityModelMeta.ObjectId("Transform", PathOf(transform, rootTransform), withRootLevel: true)] = fields;
            else if (inside.Path.Length > 0)
                inside.Part.TransformOverrides[UnityModelMeta.ObjectId("Transform", inside.Path, withRootLevel: true)] = fields;
        }

        private string PathOf(long transform, long rootTransform)
        {
            var names = new List<string>();
            for (long t = transform; t != 0 && t != rootTransform && names.Count < 512; t = Father(t))
                names.Add(NameOf(t));
            names.Reverse();
            return string.Join('/', names);
        }
    }
}
