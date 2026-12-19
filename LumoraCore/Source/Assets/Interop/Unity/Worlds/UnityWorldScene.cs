// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop.Unity;

internal sealed class UnityWorldRenderer
{
    public ModelImporter.PieceMesh? Piece;
    public UnityMeshRef? Added;
    public PhosMesh? Loaded;
    // metres per mesh vertex unit, from the project's import scale
    public float Unit = 1f;
    public readonly List<string?> Materials = new();
    // the mesh's surfaces when read, slots past them are passes over the last. -1 = not known
    public int Surfaces = -1;
    public bool Enabled = true;
    public bool CastShadows = true;
    public long FileId;
    public int LightmapIndex = -1;
    public float4 LightmapScaleOffset = new(1f, 1f, 0f, 0f);
    // ReceiveGI 1 = lightmaps, 2 = probes - xlinka
    public int ReceiveGI = 1;
    public float LightmapScale = 1f;
    public bool OwnUv2;
    // the author's probes get sampled where the anchor stands, usage 0 means no probes at all - xlinka
    public long ProbeAnchorId;
    public UnityWorldNode? ProbeAnchor;
    public int ProbeUsage = 1;

    public PhosMesh? Mesh => Piece?.Mesh ?? Loaded;
}

// positions are project metres with X mirrored and mesh dimensions use renderer Unit - xlinka
internal sealed class UnityWorldNode
{
    public string Name = "";
    public bool Active = true;
    public float3 Position;
    public floatQ Rotation = floatQ.Identity;
    public float3 Scale = float3.One;
    public UnityWorldNode? Parent;
    public readonly List<UnityWorldNode> Children = new();
    public List<UnityDocument>? Components;
    public UnityWorldRenderer? Renderer;
    public LodSet? Lod;
    public int LodLevel = -1;
    public int Layer;
    public int StaticFlags;
    public float4x4 Global = float4x4.Identity;
    public bool ActiveInTree = true;
    public Dictionary<UnityDocument, (Uri Uri, float Unit)>? ColliderMeshes;
    // an animator or a rigidbody would have moved it, nothing here does
    public bool Moved;
    public bool Keep;
    // a converted script stands on it or points at it, so it is built even with nothing else on it
    public bool Scripted;
    // a converted script listens to its colliders, so a trigger stays a trigger instead of being dropped
    public bool KeepTriggers;
    // some renderer samples its probes here, so it is built even when it is an empty object - xlinka
    public bool HoldsProbes;
    public Slot? Slot;
    // a canvas and everything laid out under it: the rect it is laid out by, the canvas on its root, the scaler a screen
    // canvas sizes its view with, and the objects a toggle or slider names by id
    public UnityDocument? Rect;
    public UnityDocument? Canvas;
    public UnityDocument? Scaler;
    public bool InUi;
    public Dictionary<long, UnityWorldNode>? UiLinks;

    public override string ToString() => Name;
}

internal sealed class LodSet
{
    public UnityWorldNode Owner = null!;
    public float Size = 1f;
    public readonly List<(float Height, List<UnityWorldNode> Nodes)> Levels = new();
}

internal sealed class UnityWorldModel
{
    public UnityPackageAsset Asset = null!;
    public UnityModelMeta Meta = null!;
    public ModelImporter.ScenePieces Pieces = null!;
    // metres per file unit, from the project's import scale
    public float Unit = 1f;
    public readonly Dictionary<long, (ModelImporter.PieceNode Node, ModelImporter.PieceMesh Mesh)> MeshById = new();
    public readonly Dictionary<string, (ModelImporter.PieceNode Node, ModelImporter.PieceMesh Mesh)> MeshByName = new(StringComparer.Ordinal);

    public (ModelImporter.PieceNode Node, ModelImporter.PieceMesh Mesh)? FindMesh(long fileId)
    {
        if (MeshById.TryGetValue(fileId, out var found))
            return found;
        if (Meta.NamedIds.TryGetValue(fileId, out var named) && named.ClassId == 43)
        {
            if (MeshByName.TryGetValue(named.Name, out found) || MeshByName.TryGetValue(named.Name.Replace('_', ' '), out found))
                return found;
            // the project numbers same-named meshes on the end, "Bush_LOD10" for the first "Bush_LOD1", genius
            for (int cut = 1; cut <= 2 && cut < named.Name.Length; cut++)
                if (char.IsDigit(named.Name[^cut]) && MeshByName.TryGetValue(named.Name[..^cut], out found))
                    return found;
        }
        // oldest ids count the file's meshes in order, two apart
        if (fileId >= OldMeshIds && fileId < OldMeshIds + 2L * MeshesInOrder.Count && (fileId - OldMeshIds) % 2 == 0)
            return MeshesInOrder[(int)((fileId - OldMeshIds) / 2)];
        return null;
    }

    private const long OldMeshIds = 4300000;
    private readonly List<(ModelImporter.PieceNode Node, ModelImporter.PieceMesh Mesh)> MeshesInOrder = new();

    public static string PathOf(ModelImporter.PieceNode node, ModelImporter.PieceNode root)
    {
        var names = new List<string>();
        for (var n = node; n != null && !ReferenceEquals(n, root); n = n.Parent)
            if (!n.Name.Contains("$AssimpFbx$", StringComparison.Ordinal))
                names.Add(n.Name);
        names.Reverse();
        return string.Join('/', names);
    }

    public IEnumerable<string> Paths(ModelImporter.PieceNode node)
    {
        var root = Pieces.Root;
        string path = PathOf(node, root);
        yield return path;
        if (VisibleTop(root) is { } lone)
        {
            string prefix = lone.Name + "/";
            if (path == lone.Name)
                yield return "";
            else if (path.StartsWith(prefix, StringComparison.Ordinal))
                yield return path[prefix.Length..];
        }
    }

    // the single node under the file root past any helper nodes, only when there's just one
    public static ModelImporter.PieceNode? VisibleTop(ModelImporter.PieceNode root)
    {
        var top = root;
        while (top.Children.Count == 1 && top.Children[0].Name.Contains("$AssimpFbx$", StringComparison.Ordinal))
            top = top.Children[0];
        return top.Children.Count == 1 && top.Meshes.Count == 0 ? top.Children[0] : null;
    }

    // the project keeps a mesh relative to its node's pivot, the file needs helper nodes a lone mesh filter lacks
    // the node keeps the difference so the file's own hierarchy still draws where it did -xlinka
    public void BakePivots()
    {
        const string marker = "_$AssimpFbx$_";
        var moved = new Dictionary<PhosMesh, float3>();
        var stack = new Stack<ModelImporter.PieceNode>();
        stack.Push(Pieces.Root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            foreach (var child in node.Children)
                stack.Push(child);
            if (node.Meshes.Count == 0 || node.Name.Contains(marker, StringComparison.Ordinal))
                continue;
            float3? pivot = null;
            string pivotName = node.Name + marker + "RotationPivot";
            for (var helper = node.Parent; helper != null && helper.Name.StartsWith(node.Name + marker, StringComparison.Ordinal); helper = helper.Parent)
                if (helper.Name == pivotName)
                    pivot = helper.Position;
            if (pivot is not { } offset || offset.LengthSquared < 1e-8f)
                continue;
            bool fits = true;
            foreach (var piece in node.Meshes)
                if (piece.Skinned || (moved.TryGetValue(piece.Mesh, out var earlier) && (earlier - offset).LengthSquared > 1e-8f))
                    fits = false;
            if (!fits)
                continue;
            foreach (var piece in node.Meshes)
            {
                if (!moved.TryAdd(piece.Mesh, offset))
                    continue;
                var positions = piece.Mesh.RawPositions;
                for (int i = 0; i < piece.Mesh.VertexCount; i++)
                    positions[i] = positions[i] - offset;
            }
            node.Position = node.Position + offset;
        }
    }

    public void Index()
    {
        var stack = new Stack<ModelImporter.PieceNode>();
        stack.Push(Pieces.Root);
        // the old named ids count meshes sharing a name in file order, a door model with five "Door" meshes asks for
        // the fourth by "Door3"
        var repeats = new Dictionary<string, int>(StringComparer.Ordinal);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            for (int i = node.Children.Count - 1; i >= 0; i--)
                stack.Push(node.Children[i]);
            if (node.Meshes.Count == 0)
                continue;
            MeshesInOrder.Add((node, node.Meshes[0]));
            var mesh = node.Meshes[0];
            string name = node.Name;
            int helper = name.IndexOf("_$AssimpFbx$", StringComparison.Ordinal);
            if (helper > 0)
                name = name[..helper];
            MeshByName.TryAdd(name, (node, mesh));
            int repeat = repeats.GetValueOrDefault(name);
            repeats[name] = repeat + 1;
            MeshById.TryAdd(UnityModelMeta.NamedObjectId("Mesh", name, repeat), (node, mesh));
            foreach (var path in Paths(node))
                foreach (bool withRoot in new[] { true, false })
                    MeshById.TryAdd(UnityModelMeta.ObjectId("Mesh", path, withRoot), (node, mesh));
        }
    }
}

// touches nothing in the world, runs off its thread -xlinka
internal sealed class UnityWorldScene
{
    private const int MeshFilterClass = 33;
    private const int MeshRendererClass = 23;
    private const int SkinnedRendererClass = 137;
    private const int CanvasClass = 223;
    private const int LodGroupClass = 205;
    private const int MeshColliderClass = 64;
    private const int TerrainClass = 218;
    public const string BuiltinMeshes = "0000000000000000e000000000000000";

    public readonly UnityPackageArchive Archive;
    public readonly UnityPackageAsset File;
    public readonly List<string> Notes;
    public readonly List<UnityWorldNode> Roots = new();
    public readonly Dictionary<string, UnityWorldModel?> Models = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Materials = new(StringComparer.OrdinalIgnoreCase);
    public int ScreenCanvases, Objects;

    private UnityDocumentCache _cache;
    private UnityPrefabGraph _graph = null!;
    private readonly Dictionary<UnitySceneObject, UnityWorldNode> _byObject = new();
    private readonly List<(UnitySceneObject Owner, UnityDocument Doc, UnityPrefabGraph Graph, Dictionary<UnitySceneObject, UnityWorldNode> ByObject)> _lodGroups = new();
    private readonly Dictionary<string, UnityPrefabGraph?> _treeGraphs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _materialByName = new(StringComparer.Ordinal);
    private PhosMesh? _plane, _quad;

    public UnityWorldScene(UnityPackageArchive archive, UnityPackageAsset file, List<string> notes)
    {
        Archive = archive;
        File = file;
        Notes = notes;
        _cache = new UnityDocumentCache(archive);
    }

    public async Task ReadAsync(CancellationToken cancel = default)
    {
        _graph = await Task.Run(() => UnityPrefabGraph.Build(_cache, File, full: true), cancel).ConfigureAwait(false)
            ?? throw new InvalidDataException($"{File.Path} could not be read.");
        foreach (var missing in _graph.Missing.Where(m => !string.IsNullOrEmpty(m.Name)).Select(m => m.Name).Distinct().Take(8))
            Notes.Add($"Placed in the scene but not in the package: {missing}");

        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in _graph.Parts)
            wanted.Add(part.Model.Guid);
        foreach (var obj in _graph.Objects)
            CollectModels(obj, wanted);
        foreach (var guid in wanted)
            await ParseModelAsync(guid, cancel).ConfigureAwait(false);

        await Task.Run(() =>
        {
            foreach (var root in _graph.Roots)
                if (Build(root, null, _graph, _byObject) is { } node)
                    Roots.Add(node);
            ResolveLods();
            foreach (var root in Roots)
                Finish(root, float4x4.Identity, true);
            ResolveUiLinks();
            ResolveProbeAnchors();
        }, cancel).ConfigureAwait(false);
    }

    private void CollectModels(UnitySceneObject obj, HashSet<string> wanted)
    {
        foreach (var d in obj.Components)
        {
            var mesh = d.ClassId switch
            {
                MeshFilterClass or MeshColliderClass => d["m_Mesh"]?.Ref,
                SkinnedRendererClass => d["m_Mesh"]?.Ref,
                _ => null,
            };
            if (mesh is { Guid: { Length: > 0 } guid } && Archive.Find(guid) is { File: not null } asset && UnityCandidateFinder.IsModelFile(asset))
                wanted.Add(guid);
        }
    }

    private async Task ParseModelAsync(string guid, CancellationToken cancel)
    {
        if (Models.ContainsKey(guid))
            return;
        var asset = Archive.Find(guid);
        if (asset?.File == null || !ModelImporter.IsSupportedFormat(asset.File))
        {
            Models[guid] = null;
            return;
        }
        ModelImporter.ScenePieces? pieces = null;
        try
        {
            pieces = await ModelImporter.ReadPiecesAsync(asset.File, cancel).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Notes.Add($"{asset.Path}: could not be read ({ex.Message}).");
        }
        if (pieces == null)
        {
            Models[guid] = null;
            return;
        }
        var meta = UnityModelMeta.Parse(asset.Meta);
        var model = new UnityWorldModel
        {
            Asset = asset,
            Meta = meta,
            Pieces = pieces,
            Unit = (meta.UseFileScale ? pieces.Unit ?? 1f : 1f) * meta.GlobalScale,
        };
        model.BakePivots();
        model.Index();
        Models[guid] = model;
    }

    private UnityWorldModel? ModelOf(string? guid) => guid != null && Models.TryGetValue(guid, out var model) ? model : null;

    private void ResolveProbeAnchors()
    {
        foreach (var node in All(Roots))
            if (node.Renderer is { ProbeAnchorId: not 0 } renderer && NodeOfReference(renderer.ProbeAnchorId) is { } anchor)
            {
                renderer.ProbeAnchor = anchor;
                anchor.HoldsProbes = true;
            }
    }

    // the objects a toggle's check and a slider's handle and fill are, kept by the ids the controls name them by
    private void ResolveUiLinks()
    {
        var lists = new List<(UnityWorldNode Node, UnityDocument Doc)>();
        foreach (var node in All(Roots))
        {
            if (!node.InUi || node.Components == null)
                continue;
            foreach (var d in node.Components)
            {
                if (UnityWorldUi.IsToggle(d))
                    Link(node, d["graphic"]?.Ref.FileId ?? 0);
                else if (UnityWorldUi.IsSlider(d))
                {
                    Link(node, d["m_HandleRect"]?.Ref.FileId ?? 0);
                    Link(node, d["m_FillRect"]?.Ref.FileId ?? 0);
                }
                else
                {
                    foreach (long id in UnityWorldUiControls.Links(d))
                        Link(node, id);
                    if (UnityWorldUiControls.IsDropdown(d))
                        lists.Add((node, d));
                }
            }
        }
        foreach (var (node, d) in lists)
            UnityWorldDropdowns.Cut(node, d);
    }

    private void Link(UnityWorldNode node, long fileId)
    {
        if (fileId != 0 && NodeOfReference(fileId) is { } target)
            (node.UiLinks ??= new Dictionary<long, UnityWorldNode>())[fileId] = target;
    }

    // a model only a script field names, read like the scene's own
    internal async Task<UnityWorldModel?> EnsureModelAsync(string guid, CancellationToken cancel)
    {
        await ParseModelAsync(guid, cancel).ConfigureAwait(false);
        return ModelOf(guid);
    }

    // ---- the tree ----

    private static float3 Mirror(float3 p) => new float3(-p.x, p.y, p.z);

    private static floatQ MirrorRotation(floatQ q) => new floatQ(q.x, -q.y, -q.z, q.w);

    private UnityWorldNode? Build(UnitySceneObject obj, UnityWorldNode? parent, UnityPrefabGraph graph, Dictionary<UnitySceneObject, UnityWorldNode> byObject)
    {
        if (obj.EditorOnly)
            return null;
        Objects++;
        var canvas = parent?.InUi == true ? null : obj.Components.FirstOrDefault(c => c.ClassId == CanvasClass && !c.Stripped);
        UnityDocument? scaler = null;
        if (canvas != null && UnityWorldUi.IsScreenCanvas(canvas))
        {
            ScreenCanvases++;
            scaler = obj.Components.FirstOrDefault(c => !c.Stripped && UnityWorldUi.IsScaler(c));
        }
        // a rect under a plain transform keeps its place in the anchored position, the file's local x and y are left
        // over and often zero, so every table menu sat on the floor inside the table
        var position = obj.Position;
        if (obj.Rect?["m_AnchoredPosition"] is { } anchored && parent?.Rect == null)
            position = new float3(anchored["x"]?.Float(position.x) ?? position.x, anchored["y"]?.Float(position.y) ?? position.y, position.z);
        var node = new UnityWorldNode
        {
            Name = string.IsNullOrEmpty(obj.Name) ? "Object" : obj.Name,
            Active = obj.Active,
            Position = Mirror(position),
            Rotation = MirrorRotation(obj.Rotation),
            Scale = obj.Scale,
            Layer = obj.Layer,
            StaticFlags = obj.StaticFlags,
            Parent = parent,
            Rect = obj.Rect,
            Canvas = canvas,
            Scaler = scaler,
            InUi = canvas != null || parent?.InUi == true,
        };
        byObject[obj] = node;
        parent?.Children.Add(node);

        if (obj.IsPartRoot && obj.Part != null)
            ExpandModel(obj, node, byObject);
        else
            ReadComponents(obj, node, graph, byObject);

        foreach (var child in obj.Children)
        {
            if (child.IsModelNode)
                AttachToModelNode(child, node, graph, byObject);
            else
                Build(child, node, graph, byObject);
        }
        return node;
    }

    private void ReadComponents(UnitySceneObject obj, UnityWorldNode node, UnityPrefabGraph graph, Dictionary<UnitySceneObject, UnityWorldNode> byObject)
    {
        if (obj.Components.Count == 0)
            return;
        node.Components = obj.Components;
        UnityDocument? filter = null, renderer = null;
        foreach (var d in obj.Components)
        {
            if (d.Stripped)
                continue;
            switch (d.ClassId)
            {
                case MeshFilterClass:
                    filter = d;
                    break;
                case MeshRendererClass:
                    renderer = d;
                    break;
                case SkinnedRendererClass:
                    filter = d;
                    renderer = d;
                    break;
                case LodGroupClass:
                    _lodGroups.Add((obj, d, graph, byObject));
                    break;
            }
        }
        if (renderer != null && filter != null)
            node.Renderer = RendererOf(filter, renderer, node.Name);
    }

    private UnityWorldRenderer? RendererOf(UnityDocument filter, UnityDocument renderer, string objectName)
    {
        var mesh = filter["m_Mesh"]?.Ref ?? default;
        if (mesh.IsNull)
            return null;
        var made = new UnityWorldRenderer
        {
            Enabled = (renderer["m_Enabled"]?.Int(1) ?? 1) != 0,
            CastShadows = (renderer["m_CastShadows"]?.Int(1) ?? 1) != 0,
            FileId = renderer.FileId,
            LightmapIndex = renderer["m_LightmapIndex"]?.Int(-1) ?? -1,
            LightmapScaleOffset = UnityWorldLightmaps.ScaleOffset(renderer["m_LightmapTilingOffset"] ?? renderer["m_LightmapScaleOffset"]),
            ReceiveGI = renderer["m_ReceiveGI"]?.Int(1) ?? 1,
            LightmapScale = renderer["m_ScaleInLightmap"]?.Float(1f) ?? 1f,
            ProbeUsage = renderer["m_LightProbeUsage"]?.Int(1) ?? 1,
            ProbeAnchorId = renderer["m_ProbeAnchor"]?.Ref.FileId ?? 0,
        };
        if (renderer["m_Materials"] is UnitySeq materials)
            foreach (var m in materials.Items)
            {
                var guid = BuiltinMaterial(m.Ref) ? null : m.Ref.Guid;
                made.Materials.Add(guid);
                if (guid != null)
                    Materials.Add(guid);
            }

        var asset = mesh.Guid != null ? Archive.Find(mesh.Guid) : null;
        if (asset is { File: not null } && UnityCandidateFinder.IsModelFile(asset))
        {
            if (ModelOf(asset.Guid) is not { } model || model.FindMesh(mesh.FileId) is not { } found)
            {
                Notes.Add($"{asset.Path}: '{objectName}' asks for a mesh that is not in the file ({mesh.FileId}).");
                return null;
            }
            made.Piece = found.Mesh;
            made.Unit = model.Unit;
            made.OwnUv2 = !model.Meta.GenerateLightmapUv && OwnUvUsable(found.Mesh.Mesh);
            made.Surfaces = found.Mesh.Mesh.Submeshes.Count;
            return made;
        }
        made.Added = new UnityMeshRef { MeshGuid = mesh.Guid, MeshFileId = mesh.FileId, Enabled = made.Enabled };
        made.Surfaces = 1;
        if (mesh.Guid == BuiltinMeshes)
        {
            if (mesh.FileId == 10209)
                made.Loaded = _plane ??= UnityAddedMeshes.Plane();
            else if (mesh.FileId == 10210)
                made.Loaded = _quad ??= UnityAddedMeshes.Quad();
        }
        else
        {
            if (asset?.File == null)
            {
                Notes.Add($"'{objectName}' asks for a mesh that is not in the package ({mesh.Guid}).");
                return null;
            }
            try
            {
                made.Loaded = UnityMeshAsset.ReadFile(Archive, asset, mesh.FileId);
            }
            catch (Exception ex)
            {
                Notes.Add($"{asset.Path}: the mesh could not be read ({ex.Message}).");
            }
            if (made.Loaded == null)
                return null;
        }
        if (made.Loaded != null)
            made.Surfaces = made.Loaded.Submeshes.Count;
        made.OwnUv2 = made.Loaded != null && OwnUvUsable(made.Loaded);
        return made;
    }

    private static bool OwnUvUsable(PhosMesh mesh) => mesh.HasUV1s && Lumora.Core.Components.BakedLighting.UvDensity(mesh, default) > 0;

    private static bool BuiltinMaterial(UnityRef r) => r.Guid is "0000000000000000f000000000000000" or BuiltinMeshes;

    // ---- placed model files ----

    private readonly Dictionary<UnityWorldNode, Dictionary<long, UnityWorldNode>> _expanded = new();

    private void ExpandModel(UnitySceneObject obj, UnityWorldNode node, Dictionary<UnitySceneObject, UnityWorldNode> byObject)
    {
        var part = obj.Part!;
        var model = ModelOf(part.Model.Guid);
        if (model == null)
        {
            Notes.Add($"{part.Model.Path}: could not be placed.");
            return;
        }
        var root = model.Pieces.Root;
        var lone = UnityWorldModel.VisibleTop(root);
        // a lone top node is folded into the model root in the project, so the placement pose replaces the node's
        // the node's scale stays unless the placement changed scale too
        var ids = new Dictionary<long, UnityWorldNode>();
        _expanded[node] = ids;
        if (lone != null)
        {
            if (!part.ScaleChanged)
                node.Scale = lone.Scale;
            FillModelNode(lone, node, part, model, ids);
            foreach (var child in lone.Children)
                ExpandNode(child, node, part, model, ids);
        }
        else
        {
            FillModelNode(root, node, part, model, ids);
            foreach (var child in root.Children)
                ExpandNode(child, node, part, model, ids);
        }
    }

    private void ExpandNode(ModelImporter.PieceNode piece, UnityWorldNode parent, UnityModelPart part, UnityWorldModel model, Dictionary<long, UnityWorldNode> ids)
    {
        var node = new UnityWorldNode
        {
            Name = piece.Name,
            Position = piece.Position * model.Unit,
            Rotation = piece.Rotation,
            Scale = piece.Scale,
            Parent = parent,
        };
        parent.Children.Add(node);
        FillModelNode(piece, node, part, model, ids);
        ApplyPose(node, part, model, piece);
        foreach (var child in piece.Children)
            ExpandNode(child, node, part, model, ids);
    }

    private void FillModelNode(ModelImporter.PieceNode piece, UnityWorldNode node, UnityModelPart part, UnityWorldModel model, Dictionary<long, UnityWorldNode> ids)
    {
        foreach (var path in model.Paths(piece))
            foreach (bool withRoot in new[] { true, false })
            {
                ids.TryAdd(UnityModelMeta.ObjectId("Transform", path, withRoot), node);
                ids.TryAdd(UnityModelMeta.GameObjectId(path, withRoot), node);
                ids.TryAdd(UnityModelMeta.ObjectId("MeshRenderer", path, withRoot), node);
                ids.TryAdd(UnityModelMeta.ObjectId("MeshFilter", path, withRoot), node);
                ids.TryAdd(UnityModelMeta.ObjectId("SkinnedMeshRenderer", path, withRoot), node);
                if (path.Length == 0)
                    continue;
                if (part.ActiveById.TryGetValue(UnityModelMeta.GameObjectId(path, withRoot), out bool active) && !active)
                    node.Active = false;
                if (part.StaticById.TryGetValue(UnityModelMeta.GameObjectId(path, withRoot), out int flags))
                    node.StaticFlags = flags;
            }
        foreach (var (id, named) in model.Meta.NamedIds)
        {
            if (named.Name == piece.Name)
                ids.TryAdd(id, node);
        }
        foreach (var type in new[] { "Transform", "GameObject", "MeshRenderer", "MeshFilter", "SkinnedMeshRenderer" })
            ids.TryAdd(UnityModelMeta.NamedObjectId(type, piece.Name), node);
        if (part.NamesById.Count > 0)
            foreach (var (id, name) in part.NamesById)
                if (!UnityModelPart.IsRootId(id) && ids.TryGetValue(id, out var owner) && ReferenceEquals(owner, node))
                    node.Name = name;

        if (piece.Meshes.Count == 0)
            return;
        var mesh = piece.Meshes[0];
        var renderer = new UnityWorldRenderer { Piece = mesh, Unit = model.Unit, OwnUv2 = !model.Meta.GenerateLightmapUv && OwnUvUsable(mesh.Mesh) };
        for (int surface = 0; surface < mesh.MaterialNames.Length; surface++)
        {
            var guid = MaterialOfSurface(piece, surface, mesh.MaterialNames[surface], part, model);
            renderer.Materials.Add(guid);
            if (guid != null)
                Materials.Add(guid);
        }
        renderer.Surfaces = mesh.MaterialNames.Length;
        // slots the placement keeps past the last surface draw it again, one pass each, the way an avatar's do
        foreach (var guid in ExtraSlots(piece, mesh.MaterialNames.Length, part, model))
        {
            renderer.Materials.Add(guid);
            Materials.Add(guid);
        }
        foreach (var path in model.Paths(piece))
            foreach (bool withRoot in new[] { true, false })
                foreach (var type in new[] { "MeshRenderer", "SkinnedMeshRenderer" })
                {
                    long id = UnityModelMeta.ObjectId(type, path, withRoot);
                    if (part.EnabledById.TryGetValue(id, out bool enabled) && !enabled)
                        renderer.Enabled = false;
                    if (part.ReceiveById.TryGetValue(id, out int receive))
                        renderer.ReceiveGI = receive;
                    if (part.LightmapScaleById.TryGetValue(id, out float scale))
                        renderer.LightmapScale = scale;
                }
        node.Renderer = renderer;
    }

    // the renderer's own slot table, looked up like a surface's, every set slot from the first past the surfaces in order
    private static IEnumerable<string> ExtraSlots(ModelImporter.PieceNode piece, int surfaces, UnityModelPart part, UnityWorldModel model)
    {
        if (part.MaterialsById.Count == 0)
            return Array.Empty<string>();
        var ids = new List<long>();
        foreach (var path in model.Paths(piece))
            foreach (bool withRoot in new[] { true, false })
                foreach (var type in new[] { "MeshRenderer", "SkinnedMeshRenderer" })
                    ids.Add(UnityModelMeta.ObjectId(type, path, withRoot));
        foreach (var (id, named) in model.Meta.NamedIds)
            if ((named.ClassId == 23 || named.ClassId == 137) && named.Name == piece.Name)
                ids.Add(id);
        foreach (var type in new[] { "MeshRenderer", "SkinnedMeshRenderer" })
            ids.Add(UnityModelMeta.NamedObjectId(type, piece.Name));
        foreach (long id in ids)
        {
            if (!part.MaterialsById.TryGetValue(id, out var slots))
                continue;
            int count = part.MaterialCountById.TryGetValue(id, out int set) ? set : int.MaxValue;
            return slots.Where(s => s.Key >= surfaces && s.Key < count).Select(s => s.Value).ToList();
        }
        return Array.Empty<string>();
    }

    private string? MaterialOfSurface(ModelImporter.PieceNode piece, int surface, string name, UnityModelPart part, UnityWorldModel model)
    {
        foreach (var path in model.Paths(piece))
            foreach (bool withRoot in new[] { true, false })
                foreach (var type in new[] { "MeshRenderer", "SkinnedMeshRenderer" })
                    if (part.MaterialsById.TryGetValue(UnityModelMeta.ObjectId(type, path, withRoot), out var slots) && slots.TryGetValue(surface, out var guid))
                        return guid;
        foreach (var (id, named) in model.Meta.NamedIds)
            if ((named.ClassId == 23 || named.ClassId == 137) && named.Name == piece.Name
                && part.MaterialsById.TryGetValue(id, out var slots) && slots.TryGetValue(surface, out var guid))
                return guid;
        foreach (var type in new[] { "MeshRenderer", "SkinnedMeshRenderer" })
            if (part.MaterialsById.TryGetValue(UnityModelMeta.NamedObjectId(type, piece.Name), out var slots) && slots.TryGetValue(surface, out var guid))
                return guid;
        if (model.Meta.MaterialRemap.TryGetValue(name, out var remapped))
            return remapped;
        // a mesh the file left with no material at all is remapped under "No Name"
        return MaterialByName(name, model.Asset.Path)
            ?? (model.Meta.MaterialRemap.TryGetValue("No Name", out var unnamed) ? unnamed : null);
    }

    // material found by name, beside the model first then anywhere in the package
    private string? MaterialByName(string name, string modelPath)
    {
        if (name.Length == 0)
            return null;
        string key = modelPath + "|" + name;
        if (_materialByName.TryGetValue(key, out var known))
            return known.Length == 0 ? null : known;
        string folder = Path.GetDirectoryName(modelPath)?.Replace('\\', '/') ?? "";
        UnityPackageAsset? best = null;
        int bestRank = int.MaxValue;
        foreach (var asset in Archive.OfExtension(".mat"))
        {
            if (!string.Equals(asset.Name, name, StringComparison.Ordinal))
                continue;
            var dir = Path.GetDirectoryName(asset.Path)?.Replace('\\', '/') ?? "";
            int rank = dir == folder ? 0 : dir == folder + "/Materials" ? 1 : dir.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase) ? 2 : 3;
            if (rank < bestRank)
            {
                best = asset;
                bestRank = rank;
            }
        }
        _materialByName[key] = best?.Guid ?? "";
        return best?.Guid;
    }

    private static void ApplyPose(UnityWorldNode node, UnityModelPart part, UnityWorldModel model, ModelImporter.PieceNode piece)
    {
        if (part.TransformOverrides.Count == 0)
            return;
        Dictionary<string, float>? fields = null;
        foreach (var path in model.Paths(piece))
            foreach (bool withRoot in new[] { true, false })
                if (part.TransformOverrides.TryGetValue(UnityModelMeta.ObjectId("Transform", path, withRoot), out fields))
                    goto found;
        foreach (var (id, named) in model.Meta.NamedIds)
            if (named.ClassId == 4 && named.Name == piece.Name && part.TransformOverrides.TryGetValue(id, out fields))
                goto found;
        if (part.TransformOverrides.TryGetValue(UnityModelMeta.NamedObjectId("Transform", piece.Name), out fields))
            goto found;
        return;
    found:
        var p = Mirror(node.Position);
        var q = MirrorRotation(node.Rotation);
        var s = node.Scale;
        foreach (var (field, value) in fields!)
        {
            switch (field)
            {
                case "m_LocalPosition.x": p.x = value; break;
                case "m_LocalPosition.y": p.y = value; break;
                case "m_LocalPosition.z": p.z = value; break;
                case "m_LocalScale.x": s.x = value; break;
                case "m_LocalScale.y": s.y = value; break;
                case "m_LocalScale.z": s.z = value; break;
                case "m_LocalRotation.x": q = new floatQ(value, q.y, q.z, q.w); break;
                case "m_LocalRotation.y": q = new floatQ(q.x, value, q.z, q.w); break;
                case "m_LocalRotation.z": q = new floatQ(q.x, q.y, value, q.w); break;
                case "m_LocalRotation.w": q = new floatQ(q.x, q.y, q.z, value); break;
            }
        }
        node.Position = Mirror(p);
        node.Rotation = MirrorRotation(q);
        node.Scale = s;
    }

    // scene additions on a node inside a placed model, its scripts go on that node and its children under it
    private void AttachToModelNode(UnitySceneObject obj, UnityWorldNode modelRoot, UnityPrefabGraph graph, Dictionary<UnitySceneObject, UnityWorldNode> byObject)
    {
        if (!_expanded.TryGetValue(modelRoot, out var ids))
            return;
        if (!ids.TryGetValue(obj.ModelId, out var node) && !ids.TryGetValue(obj.ModelIdAlt, out node))
            node = modelRoot;
        byObject[obj] = node;
        if (obj.Components.Count > 0)
        {
            (node.Components ??= new List<UnityDocument>()).AddRange(obj.Components);
            foreach (var d in obj.Components)
                if (d.ClassId == LodGroupClass)
                    _lodGroups.Add((obj, d, graph, byObject));
        }
        foreach (var child in obj.Children)
        {
            if (child.IsModelNode)
                AttachToModelNode(child, modelRoot, graph, byObject);
            else
                Build(child, node, graph, byObject);
        }
    }

    // ---- level of detail ----

    private void ResolveLods()
    {
        foreach (var (owner, doc, graph, byObject) in _lodGroups)
            ResolveLod(owner, doc, graph, byObject);
        _lodGroups.Clear();
    }

    private static void ResolveLod(UnitySceneObject owner, UnityDocument group, UnityPrefabGraph graph, Dictionary<UnitySceneObject, UnityWorldNode> byObject)
    {
        if (!byObject.TryGetValue(owner, out var node) || group["m_LODs"] is not UnitySeq levels || levels.Items.Count == 0)
            return;
        var set = new LodSet { Owner = node, Size = group["m_Size"]?.Float(1f) ?? 1f };
        foreach (var level in levels.Items)
        {
            var nodes = new List<UnityWorldNode>();
            if (level["renderers"] is UnitySeq renderers)
                foreach (var item in renderers.Items)
                {
                    long id = item["renderer"]?.Ref.FileId ?? 0;
                    var target = graph.OwnerOfComponent(id) ?? graph.Lookup(id);
                    if (target != null && byObject.TryGetValue(target, out var rendererNode))
                        nodes.Add(rendererNode);
                }
            set.Levels.Add((level["screenRelativeHeight"]?.Float() ?? 0f, nodes));
        }
        node.Lod = set;
        for (int i = 0; i < set.Levels.Count; i++)
            foreach (var n in set.Levels[i].Nodes)
            {
                n.LodLevel = i;
                n.Lod = set;
            }
    }

    private void Finish(UnityWorldNode node, in float4x4 parent, bool parentActive)
    {
        node.Global = parent * float4x4.TRS(node.Position, node.Rotation, node.Scale);
        node.ActiveInTree = parentActive && node.Active;
        foreach (var child in node.Children)
            Finish(child, node.Global, node.ActiveInTree);
    }

    public void ReleaseSource(UnityWorldStats stats, ISet<UnityDocument>? carried = null)
    {
        foreach (var node in All(Roots))
        {
            if (node.Components == null)
                continue;
            var kept = new List<UnityDocument>();
            foreach (var d in node.Components)
            {
                if (UnityWorldObjects.Kept(d))
                    kept.Add(d);
                else if (carried != null && carried.Contains(d))
                    continue;
                else if (UnityWorldObjects.InertName(d) is { } name)
                    stats.Inert[name] = stats.Inert.GetValueOrDefault(name) + 1;
            }
            node.Components = kept.Count > 0 ? kept : null;
            if (node.Lod != null && node.LodLevel < 0 && !ReferenceEquals(node.Lod.Owner, node))
                node.Lod = null;
        }
        _graph = null!;
        _byObject.Clear();
        _treeGraphs.Clear();
        _expanded.Clear();
        _cache = new UnityDocumentCache(Archive);
    }

    internal UnityPrefabGraph? Graph => _graph;

    internal UnityWorldNode? NodeOf(UnitySceneObject obj) => _byObject.TryGetValue(obj, out var node) ? node : null;

    // the object a file id points at, a game object, its transform or a component on it
    internal UnityWorldNode? NodeOfReference(long fileId)
    {
        if (_graph == null || fileId == 0)
            return null;
        var obj = _graph.OwnerOfComponent(fileId) ?? _graph.Lookup(fileId);
        return obj == null ? null : NodeOf(obj);
    }

    public static IEnumerable<UnityWorldNode> All(IEnumerable<UnityWorldNode> roots)
    {
        var stack = new Stack<UnityWorldNode>(roots);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            foreach (var child in node.Children)
                stack.Push(child);
        }
    }

    // ---- trees a terrain paints ----

    // opens a painted tree's prefab or model under the terrain at the tree's own pose
    public async Task PlaceTreesAsync(UnityWorldNode terrain, UnityTerrainData data, CancellationToken cancel = default)
    {
        if (data.Trees.Count == 0 || data.TreePrototypes.Count == 0)
            return;
        foreach (var prototype in data.TreePrototypes)
        {
            if (prototype.PrefabGuid == null)
                continue;
            var asset = Archive.Find(prototype.PrefabGuid);
            if (asset?.File == null)
                continue;
            if (UnityCandidateFinder.IsModelFile(asset))
                await ParseModelAsync(asset.Guid, cancel).ConfigureAwait(false);
            else if (asset.Extension == ".prefab" && !_treeGraphs.ContainsKey(asset.Guid))
            {
                var graph = UnityPrefabGraph.Build(_cache, asset, full: true);
                _treeGraphs[asset.Guid] = graph;
                if (graph != null)
                {
                    var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var part in graph.Parts)
                        wanted.Add(part.Model.Guid);
                    foreach (var obj in graph.Objects)
                        CollectModels(obj, wanted);
                    foreach (var guid in wanted)
                        await ParseModelAsync(guid, cancel).ConfigureAwait(false);
                }
            }
        }

        var size = data.Size;
        var holder = new UnityWorldNode { Name = "Trees", Parent = terrain };
        terrain.Children.Add(holder);
        int skipped = 0;
        foreach (var tree in data.Trees)
        {
            if (tree.Prototype < 0 || tree.Prototype >= data.TreePrototypes.Count || data.TreePrototypes[tree.Prototype].PrefabGuid is not { } guid)
            {
                skipped++;
                continue;
            }
            var position = new float3(-tree.Position.x * size.x, tree.Position.y * size.y, tree.Position.z * size.z);
            var rotation = floatQ.AxisAngle(float3.Up, -tree.Rotation);
            var scale = new float3(tree.WidthScale, tree.HeightScale, tree.WidthScale);
            var asset = Archive.Find(guid);
            if (asset != null && UnityCandidateFinder.IsModelFile(asset) && ModelOf(guid) is { } model)
            {
                var part = new UnityModelPart { Model = asset };
                part.Root = new UnitySceneObject { Name = asset.Name, Part = part, IsPartRoot = true };
                var node = new UnityWorldNode { Name = asset.Name, Position = position, Rotation = rotation, Scale = scale, Parent = holder };
                holder.Children.Add(node);
                ExpandModel(part.Root, node, _byObject);
                continue;
            }
            if (!_treeGraphs.TryGetValue(guid, out var prefab) || prefab == null)
            {
                skipped++;
                continue;
            }
            foreach (var root in prefab.Roots)
            {
                var byObject = new Dictionary<UnitySceneObject, UnityWorldNode>();
                if (Build(root, holder, prefab, byObject) is { } node)
                {
                    node.Position = position;
                    node.Rotation = rotation;
                    node.Scale = new float3(scale.x * node.Scale.x, scale.y * node.Scale.y, scale.z * node.Scale.z);
                }
                ResolveLods();
            }
        }
        if (skipped > 0)
            Notes.Add($"Terrain '{data.Name}': {skipped} painted trees had no prefab to place.");
        Finish(holder, terrain.Global, terrain.ActiveInTree);
    }
}
