// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static class UnitySceneCandidates
{
    // ---- finding ----

    public static void Find(UnityPrefabGraph graph, List<UnityImportCandidate> found)
    {
        var file = graph.File;
        bool prefab = file.Extension == ".prefab";
        var listing = ListingOf(file.Path);
        var avatars = new List<UnitySceneObject>();
        foreach (var obj in graph.Objects)
        {
            if (obj.IsModelNode || obj.InEditorOnly || !obj.Components.Any(UnityCandidateFinder.IsDescriptor))
                continue;
            // a descriptor nested under another avatar is that avatar's leftover, not a second avatar
            if (avatars.Any(a => obj.IsUnder(a)))
                continue;
            avatars.RemoveAll(a => a.IsUnder(obj));
            avatars.Add(obj);
        }
        foreach (var root in avatars)
        {
            var main = MainPart(graph, root);
            var body = UnpackedModel(graph, root, main);
            bool own = main == null && body == null && UnityCandidateFinder.OwnDrawing(root, graph.Archive).Own;
            if (main == null && body == null && !own)
                continue;
            // one model placed many times has the same name each time, the parent of each placement tells the skins apart
            bool twin = !string.IsNullOrWhiteSpace(root.Name) && avatars.Count(a => a.Name == root.Name) > 1;
            string name = twin && !string.IsNullOrWhiteSpace(root.Parent?.Name) ? root.Parent!.Name : root.Name;
            var candidate = new UnityImportCandidate
            {
                Name = string.IsNullOrWhiteSpace(name) ? (body ?? main?.Model)?.Name ?? file.Name : name,
                SourcePath = file.Path,
                Kind = UnityImportCandidate.Shape.Instance,
                Section = listing,
                Model = body ?? main?.Model ?? file,
                OwnObjects = own,
                IsAvatar = true,
                StartsOn = root.ActiveInHierarchy,
                Renderers = graph.Parts.Count(p => p.Root.IsUnder(root)),
            };
            candidate.AwaitPrepare(file, root.Id);
            found.Add(candidate);
        }
        if (avatars.Count > 0)
            return;
        foreach (var root in graph.Roots)
        {
            if (root.EditorOnly)
                continue;
            var main = prefab ? MainPart(graph, root) : null;
            var drawing = main == null ? UnityCandidateFinder.OwnDrawing(root, graph.Archive) : default;
            // in a scene only things with bones or a humanoid body stand apart as candidates, the rest is world
            var table = drawing.Own ? UnityHumanoidTable.Of(root, graph.Archive) : null;
            if (main == null && !(drawing.Own && (prefab || drawing.Skinned || table != null)))
                continue;
            var candidate = new UnityImportCandidate
            {
                Name = string.IsNullOrWhiteSpace(root.Name) ? file.Name : root.Name,
                SourcePath = file.Path,
                Kind = UnityImportCandidate.Shape.Instance,
                Section = listing,
                Model = main?.Model ?? file,
                OwnObjects = main == null,
                IsAvatar = table != null,
                Renderers = graph.Parts.Count(p => p.Root.IsUnder(root)),
            };
            candidate.AwaitPrepare(file, root.Id);
            found.Add(candidate);
        }
    }

    // main part, the avatar root itself if its a placed model, else the largest model file under it, the body
    private static UnityModelPart? MainPart(UnityPrefabGraph graph, UnitySceneObject root)
    {
        if (root.IsPartRoot && root.Part != null)
            return root.Part;
        UnityModelPart? best = null;
        foreach (var part in graph.Parts)
            if (part.Root.IsUnder(root) && !part.Root.InEditorOnly && (best == null || part.Model.Size > best.Model.Size))
                best = part;
        return best;
    }

    private const int SkinnedRendererClass = 137;
    private const int MeshRendererClass = 23;
    private const int MeshFilterClass = 33;

    // a body unpacked in the project keeps its model files meshes on the avatars own objects, with no placement of
    // that file at all. the file most of those skins draw from is the body, ahead of a smaller prop placed beside it
    // an unpacked cat with placed glasses came in as just the glasses otherwise -xlinka
    private static UnityPackageAsset? UnpackedModel(UnityPrefabGraph graph, UnitySceneObject root, UnityModelPart? placed)
    {
        if (root.IsPartRoot || root.Part != null)
            return null;
        var votes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var obj in OwnObjects(root))
            foreach (var d in obj.Components)
                if (!d.Stripped && d.ClassId == SkinnedRendererClass && d["m_Mesh"]?.Ref.Guid is { Length: > 0 } guid
                    && graph.Archive.Find(guid) is { File: not null } asset && UnityCandidateFinder.IsModelFile(asset))
                    votes[guid] = votes.GetValueOrDefault(guid) + 1;
        if (votes.Count == 0)
            return null;
        var model = graph.Archive.Find(votes.OrderByDescending(v => v.Value).First().Key)!;
        return placed != null && placed.Model.Size >= model.Size ? null : model;
    }

    // the avatars own objects below its root, placed models and editor only branches left out
    private static IEnumerable<UnitySceneObject> OwnObjects(UnitySceneObject root)
    {
        var stack = new Stack<UnitySceneObject>();
        foreach (var child in root.Children)
            stack.Push(child);
        while (stack.Count > 0)
        {
            var obj = stack.Pop();
            if (obj.EditorOnly || obj.Part != null)
                continue;
            yield return obj;
            foreach (var child in obj.Children)
                stack.Push(child);
        }
    }

    // the unpacked body as the main model, rooted at the avatar root. each object below writes its own pose, state,
    // materials and shape weights, keyed by the models ids for its path like a placements overrides
    private static UnityModelPart UnpackedPart(UnitySceneObject root, UnityPackageAsset model, Dictionary<UnitySceneObject, long> renamed,
        Dictionary<UnitySceneObject, long> owners)
    {
        var part = new UnityModelPart { Model = model, Root = root };
        foreach (var obj in OwnObjects(root))
        {
            var path = PathBelow(obj, root);
            if (path == null)
                continue;
            long mesh = renamed.GetValueOrDefault(obj);
            long drawn = mesh != 0 ? mesh : owners.GetValueOrDefault(obj);
            if (!obj.Active)
            {
                foreach (bool withRoot in new[] { true, false })
                    part.ActiveById[UnityModelMeta.GameObjectId(path, withRoot)] = false;
                if (mesh != 0)
                    part.EnabledById[mesh] = false;
            }
            var pose = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["m_LocalPosition.x"] = obj.Position.x,
                ["m_LocalPosition.y"] = obj.Position.y,
                ["m_LocalPosition.z"] = obj.Position.z,
                ["m_LocalRotation.x"] = obj.Rotation.x,
                ["m_LocalRotation.y"] = obj.Rotation.y,
                ["m_LocalRotation.z"] = obj.Rotation.z,
                ["m_LocalRotation.w"] = obj.Rotation.w,
                ["m_LocalScale.x"] = obj.Scale.x,
                ["m_LocalScale.y"] = obj.Scale.y,
                ["m_LocalScale.z"] = obj.Scale.z,
            };
            part.TransformOverrides[UnityModelMeta.ObjectId("Transform", path, withRootLevel: true)] = pose;
            if (mesh != 0)
            {
                part.TransformOverrides[mesh] = pose;
                part.NamesById[mesh] = obj.Name;
            }
            foreach (var d in obj.Components)
            {
                if (d.Stripped || (d.ClassId != SkinnedRendererClass && d.ClassId != MeshRendererClass))
                    continue;
                string type = d.ClassId == SkinnedRendererClass ? "SkinnedMeshRenderer" : "MeshRenderer";
                var slots = new SortedDictionary<int, string>();
                if (d["m_Materials"] is UnitySeq materials)
                    for (int i = 0; i < materials.Items.Count; i++)
                        if (materials.Items[i].Ref.Guid is { Length: > 0 } guid)
                            slots[i] = guid;
                SortedDictionary<int, float>? weights = null;
                if (d["m_BlendShapeWeights"] is UnitySeq saved && saved.Items.Count > 0)
                {
                    weights = new SortedDictionary<int, float>();
                    for (int i = 0; i < saved.Items.Count; i++)
                        weights[i] = saved.Items[i].Float();
                }
                bool enabled = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
                var ids = new List<long> { UnityModelMeta.ObjectId(type, path, true), UnityModelMeta.ObjectId(type, path, false) };
                if (drawn != 0)
                    ids.Add(drawn);
                foreach (long id in ids)
                {
                    if (slots.Count > 0)
                        part.MaterialsById[id] = slots;
                    if (!enabled)
                        part.EnabledById[id] = false;
                    if (weights != null)
                        part.ShapeWeights[id] = weights;
                }
            }
        }
        return part;
    }

    // the body file's mesh each unpacked object draws, by that mesh's id in the file - xlinka
    private static IEnumerable<(UnitySceneObject Obj, long Mesh)> Drawers(UnitySceneObject root, UnityPackageAsset model)
    {
        foreach (var obj in OwnObjects(root))
            foreach (var d in obj.Components)
                if (!d.Stripped && (d.ClassId == SkinnedRendererClass || d.ClassId == MeshFilterClass) && d["m_Mesh"]?.Ref is { FileId: not 0 } mesh
                    && string.Equals(mesh.Guid, model.Guid, StringComparison.OrdinalIgnoreCase))
                    yield return (obj, mesh.FileId);
    }

    // a file mesh drawn under another name is its node renamed, one keeping the name owns it and is found by it even when moved - xlinka
    private static Dictionary<UnitySceneObject, long> RenamedDrawers(UnitySceneObject root, UnityPackageAsset model,
        out Dictionary<UnitySceneObject, long> owners)
    {
        var meta = UnityModelMeta.Parse(model.Meta);
        var renamed = new Dictionary<UnitySceneObject, long>();
        owners = new Dictionary<UnitySceneObject, long>();
        foreach (var group in Drawers(root, model).GroupBy(d => d.Mesh))
        {
            var owner = group.FirstOrDefault(d => UnityModelMeta.NamedObjectId("Mesh", d.Obj.Name) == group.Key
                || meta.NamedIds.TryGetValue(group.Key, out var named) && named.Name == d.Obj.Name).Obj;
            if (owner != null)
                owners.TryAdd(owner, group.Key);
            else
                renamed.TryAdd(group.First().Obj, group.Key);
        }
        return renamed;
    }

    // names from below the root down to the object, the path the model file gives the same node
    private static string? PathBelow(UnitySceneObject obj, UnitySceneObject root)
    {
        var names = new List<string>();
        var at = obj;
        for (; at != null && !ReferenceEquals(at, root); at = at.Parent)
            names.Add(at.Name);
        if (at == null || names.Count == 0)
            return null;
        names.Reverse();
        return string.Join('/', names);
    }

    // a mesh the unpacked bodys model file draws itself, nothing to build for it on the projects side
    private static bool DrawsFrom(UnitySceneObject obj, UnityPackageAsset model)
        => obj.Components.Any(d => !d.Stripped && (d.ClassId == SkinnedRendererClass || d.ClassId == MeshFilterClass)
            && string.Equals(d["m_Mesh"]?.Ref.Guid, model.Guid, StringComparison.OrdinalIgnoreCase));

    // ---- listing ----

    private static readonly string[] OlderWords = { "wip", "old", "backup", "archive", "trial", "deprecated", "unused", "test", "copy" };

    public static UnityImportCandidate.Listing ListingOf(string path)
    {
        var parts = path.Split('/');
        var name = System.IO.Path.GetFileNameWithoutExtension(parts[^1]);
        bool older = false;
        for (int i = 0; i < parts.Length - 1 && !older; i++)
            older = HasWord(parts[i]);
        older |= HasWord(name);
        if (older)
            return UnityImportCandidate.Listing.OlderScene;
        return path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ? UnityImportCandidate.Listing.Prefab : UnityImportCandidate.Listing.Scene;
    }

    // a word at the start, after a separator or after a case change, "WIP_Versions", "Older_Versions", "_Trial1",
    // "Backups_Prefabs" match, "Golden" and "Ferret" dont
    private static bool HasWord(string segment)
    {
        foreach (var word in OlderWords)
        {
            int at = 0;
            while ((at = segment.IndexOf(word, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                bool start = at == 0 || !char.IsLetter(segment[at - 1]) || (char.IsLower(segment[at - 1]) && char.IsUpper(segment[at]));
                if (start)
                    return true;
                at += word.Length;
            }
        }
        return false;
    }

    public static int Rank(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        foreach (var word in new[] { "final", "ready", "upload", "public", "release", "main" })
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase))
                return 0;
        return 1;
    }

    // highest version number in the file name, "_V110_" -> 110, so the newest of a run sorts first
    public static int Version(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        int best = 0;
        for (int i = 0; i + 1 < name.Length; i++)
        {
            if ((name[i] != 'V' && name[i] != 'v') || !char.IsDigit(name[i + 1]) || (i > 0 && char.IsLetter(name[i - 1])))
                continue;
            int j = i + 1, value = 0;
            while (j < name.Length && char.IsDigit(name[j]) && value < 100_000)
                value = value * 10 + (name[j++] - '0');
            best = System.Math.Max(best, value);
        }
        return best;
    }

    // ---- reading one in full ----

    public static void Fill(UnityImportCandidate candidate, UnityDocumentCache cache, UnityPackageAsset file, long rootId)
    {
        var graph = UnityPrefabGraph.Build(cache, file, full: true);
        var root = graph?.Objects.FirstOrDefault(o => o.Id == rootId);
        if (graph == null || root == null)
        {
            candidate.Notes.Add($"{file.Path}: the setup could not be read again.");
            return;
        }
        var main = MainPart(graph, root);
        bool unpacked = false;
        Dictionary<UnitySceneObject, long>? renamed = null;
        if (UnpackedModel(graph, root, main) is { } body)
        {
            renamed = RenamedDrawers(root, body, out var owners);
            main = UnpackedPart(root, body, renamed, owners);
            unpacked = true;
            candidate.UnpackedPaths = OwnObjects(root).Where(o => !renamed.ContainsKey(o)).Select(o => PathBelow(o, root))
                .OfType<string>().ToHashSet(StringComparer.Ordinal);
            candidate.UnpackedMeshes = Drawers(root, body).Select(d => d.Mesh).ToHashSet();
        }
        if (main == null && !candidate.OwnObjects)
            return;
        candidate.RootScale = root.Scale;
        candidate.AuthoredRoot = !root.IsPartRoot && !unpacked;
        if (main != null)
        {
            candidate.Model = main.Model;
            candidate.ModelName = main.Root.Name;
            foreach (var (id, slots) in main.MaterialsById)
                candidate.MaterialsById[id] = slots;
            foreach (var (id, on) in main.ActiveById)
                candidate.ActiveById[id] = on;
            foreach (var (id, on) in main.EnabledById)
                candidate.EnabledById[id] = on;
            foreach (var (id, fields) in main.TransformOverrides)
                candidate.TransformOverrides[id] = fields;
            foreach (var (id, name) in main.NamesById)
                candidate.NamesById[id] = name;
            foreach (var (id, weights) in main.ShapeWeights)
                candidate.ShapeWeights[id] = weights;
        }
        else
        {
            candidate.AvatarTable = UnityHumanoidTable.Of(root, graph.Archive);
        }

        // everything under the avatar root, parents first
        var under = new List<UnitySceneObject>();
        var seen = new HashSet<UnitySceneObject>();
        var stack = new Stack<UnitySceneObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var obj = stack.Pop();
            if (!seen.Add(obj) || obj.EditorOnly)
                continue;
            under.Add(obj);
            for (int i = obj.Children.Count - 1; i >= 0; i--)
                stack.Push(obj.Children[i]);
        }
        foreach (var obj in under)
            obj.Node = NodeFor(obj, root, main, unpacked, renamed);
        foreach (var obj in under)
        {
            if (obj.Part != null || ReferenceEquals(obj, root) || obj.Node == null)
                continue;
            candidate.AddedObjects.Add(obj.Node);
            if (obj.Node.Path != null)
                candidate.NodesByPath.TryAdd(obj.Node.Path, obj.Node);
        }
        foreach (var part in graph.Parts)
            if (!ReferenceEquals(part, main) && part.Root.IsUnder(root) && !part.Root.InEditorOnly)
                candidate.Parts.Add(part);

        UnityNodeRef? Node(UnitySceneObject? obj) => obj != null && (obj.IsUnder(root) || (obj.Part != null && obj.Part.Root.IsUnder(root))) ? obj.Node : null;
        candidate.ResolveTransform = id => Node(graph.Lookup(id));
        candidate.ResolveObject = id => Node(graph.Lookup(id));
        candidate.ResolveComponent = id => Node(graph.OwnerOfComponent(id) ?? graph.Lookup(id));

        var descriptor = root.Components.FirstOrDefault(UnityCandidateFinder.IsDescriptor);
        if (descriptor != null)
        {
            UnityCandidateFinder.MarkAvatar(candidate, descriptor, root.Scale.y);
            UnityCandidateFinder.ReadVisemes(candidate);
        }
        foreach (var obj in under)
        {
            if (obj.Node == null)
                continue;
            foreach (var doc in obj.Components)
                if (!ReferenceEquals(doc, descriptor))
                    UnityCandidateFinder.Classify(candidate, doc, obj.Node);
            if (obj.Part == null && !(unpacked && DrawsFrom(obj, main!.Model)))
                UnityCandidateFinder.CollectMesh(candidate, obj.Components, obj.Node, graph.Archive);
        }
        candidate.Renderers = (candidate.OwnObjects ? candidate.Meshes.Count : 1) + candidate.Parts.Count;
        // one line naming every part, a body built on a second package left most of them unnamed past the eighth - xlinka
        var lost = graph.Missing.Where(m => m.Parent != null && m.Parent.IsUnder(root)).Select(m => m.Name).Distinct().ToList();
        if (lost.Count > 0)
            candidate.Notes.Add($"Placed in the setup but not in the package ({lost.Count}): {string.Join(", ", lost)}");
    }

    // an unpacked bodys objects carry their path below the root, so each finds the models own node of that path
    // a renamed one finds the node of the file mesh it draws - xlinka
    private static UnityNodeRef? NodeFor(UnitySceneObject obj, UnitySceneObject root, UnityModelPart? main, bool unpacked = false,
        Dictionary<UnitySceneObject, long>? renamed = null)
    {
        if (obj.Node != null)
            return obj.Node;
        if (obj.Part != null)
        {
            var part = ReferenceEquals(obj.Part, main) ? null : obj.Part;
            obj.Node = obj.IsPartRoot
                ? new UnityNodeRef { ModelId = UnityModelPart.RootTransform, Part = part, Name = obj.Name, Active = obj.Active, Position = obj.Position, Rotation = obj.Rotation, Scale = obj.Scale }
                : new UnityNodeRef { ModelId = obj.ModelId, ModelIdAlt = obj.ModelIdAlt, Part = part, Name = obj.Name };
            if (obj.IsPartRoot && part != null && obj.Parent != null)
                obj.Node.Parent = NodeFor(obj.Parent, root, main, unpacked, renamed);
            return obj.Node;
        }
        if (ReferenceEquals(obj, root))
            return obj.Node = new UnityNodeRef { IsImportRoot = true, Name = obj.Name };
        var parent = obj.Parent != null ? NodeFor(obj.Parent, root, main, unpacked, renamed) : null;
        if (parent == null)
            return null;
        return obj.Node = new UnityNodeRef
        {
            ModelId = renamed?.GetValueOrDefault(obj) ?? 0,
            Path = unpacked ? PathBelow(obj, root) : null,
            Parent = parent,
            Name = obj.Name,
            Active = obj.Active,
            Position = obj.Position,
            Rotation = obj.Rotation,
            Scale = obj.Scale,
        };
    }
}
