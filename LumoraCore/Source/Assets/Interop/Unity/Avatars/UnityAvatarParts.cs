// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    public sealed class Assembly
    {
        internal NodeIndex Nodes = null!;
        public float Unit = 1f;
        public UnityImportCandidate Candidate = null!;
        public Slot Model = null!;
        internal readonly List<(UnityModelPart? Part, UnityPackageAsset File, UnityModelMeta Meta, Dictionary<Slot, string> Names)> Models = new();
    }

    // world thread. applies the projects pose before anything reads the bones, rest, markers, colliders and the body
    // test all measure this, and a placement can move a body metres or take a 100x scale off its armature, lovely
    public static void PoseNodes(UnityImportCandidate candidate, Slot model, Slot? nodeRoot, UnityModelMeta meta)
    {
        if (candidate.TransformOverrides.Count == 0)
            return;
        float unit = MathF.Abs(model.LocalScale.Value.x);
        if (unit < 1e-6f)
            unit = 1f;
        var nodes = new NodeIndex(nodeRoot, meta, 1f / unit, candidate.NodesByPath);
        ApplyPoseOverrides(candidate.TransformOverrides, nodes.ById, unit, meta.BakeAxisConversion ? null : nodeRoot);
    }

    // world thread. indexes the main model once it's in
    public static Assembly Assemble(UnityImportCandidate candidate, Slot model, Slot? nodeRoot, UnityModelMeta meta)
    {
        float unit = MathF.Abs(model.LocalScale.Value.x);
        if (unit < 1e-6f)
            unit = 1f;
        var assembly = new Assembly
        {
            Nodes = new NodeIndex(nodeRoot, meta, 1f / unit, candidate.NodesByPath),
            Unit = unit,
            Candidate = candidate,
            Model = model,
        };
        assembly.Nodes.SetMain(model, unit, candidate.AuthoredRoot);
        if (candidate.AuthoredRoot && nodeRoot != null)
            nodeRoot.SlotName.Value = candidate.ModelName;
        assembly.Models.Add((null, candidate.Model, meta, Names(nodeRoot)));
        Rename(candidate.NamesById, assembly.Nodes.ById);
        return assembly;
    }

    // world thread. parent slot for another placed model
    public static Slot? PlaceFor(Assembly assembly, UnityModelPart part)
    {
        var parent = part.Root.Node?.Parent;
        return parent != null && assembly.Nodes.Resolve(parent) is { } slot ? assembly.Nodes.Inside(slot) : null;
    }

    // world thread. runs after another placed model is in under the PlaceFor slot
    public static void AddPart(Assembly assembly, UnityModelPart part, Slot model, Slot? nodeRoot)
    {
        float unit = MathF.Abs(model.LocalScale.Value.x);
        if (unit < 1e-6f)
            unit = 1f;
        var root = part.Root;
        model.SlotName.Value = string.IsNullOrEmpty(root.Name) ? model.SlotName.Value : root.Name;
        var scale = new float3(MathF.Abs(root.Scale.x), MathF.Abs(root.Scale.y), MathF.Abs(root.Scale.z));
        if (model.Parent is { } parent)
        {
            var ratio = scale * (unit / assembly.Nodes.UnitOf(parent));
            // a file with one top node has it folded into the model root in the project, so the placement's pose
            // replaces that node's own
            if (nodeRoot is { ChildCount: 1 } && nodeRoot.Children.First() is { } lone)
                assembly.Nodes.Pose(lone, parent, root.Position, root.Rotation, ratio);
            else
                assembly.Nodes.Pose(model, parent, root.Position, root.Rotation, ratio);
        }
        model.ActiveSelf.Value = root.Active;
        assembly.Nodes.AddPart(part, model, nodeRoot, unit);
        ApplyPoseOverrides(part.TransformOverrides, id => assembly.Nodes.PartById(part, id), unit, part.Meta.BakeAxisConversion ? null : nodeRoot);
        assembly.Models.Add((part, part.Model, part.Meta, Names(nodeRoot)));
        Rename(part.NamesById, id => assembly.Nodes.PartById(part, id));
    }

    public static void Complete(Assembly assembly)
    {
        int missed = 0;
        foreach (var node in assembly.Candidate.AddedObjects)
            if (assembly.Nodes.Resolve(node) == null)
                missed++;
        if (missed > 0)
            Logger.Debug($"UnityPackage: {missed} added objects found nowhere to hang");
        assembly.Nodes.SnapshotPaths();
    }

    private static Dictionary<Slot, string> Names(Slot? nodeRoot)
    {
        var names = new Dictionary<Slot, string>();
        if (nodeRoot == null)
            return names;
        var stack = new Stack<Slot>();
        stack.Push(nodeRoot);
        while (stack.Count > 0)
        {
            var slot = stack.Pop();
            names[slot] = slot.SlotName.Value ?? "";
            foreach (var child in slot.Children)
                stack.Push(child);
        }
        return names;
    }

    private static void Rename(Dictionary<long, string> names, Func<long, Slot?> byId)
    {
        foreach (var (id, name) in names)
        {
            if (UnityModelPart.IsRootId(id) || string.IsNullOrEmpty(name))
                continue;
            if (byId(id) is { } slot && slot.SlotName.Value != name)
                slot.SlotName.Value = name;
        }
    }

    // ---- shape weights ----

    public static List<(SkinnedMeshRenderer Renderer, List<(string Name, string Shape, float Weight)> Shapes)> ShapeWeights(Assembly assembly)
    {
        var result = new List<(SkinnedMeshRenderer, List<(string, string, float)>)>();
        foreach (var (part, file, meta, names) in assembly.Models)
        {
            var saved = part?.ShapeWeights ?? assembly.Candidate.ShapeWeights;
            var byName = part == null ? assembly.Candidate.ShapeWeightsByName : null;
            if (saved.Count == 0 && byName is not { Count: > 0 } && !meta.ShapeDefaults)
                continue;
            if (file.File == null || (part == null && assembly.Candidate.OwnObjects))
                continue;
            var order = UnityFbxShapes.Read(file.File);
            if (order.Count == 0)
                continue;
            Func<long, Slot?> byId = part == null ? assembly.Nodes.ById : id => assembly.Nodes.PartById(part, id);

            var byRenderer = new Dictionary<Slot, Dictionary<int, float>>();
            foreach (var (id, weights) in saved)
            {
                if (byId(id) is not { } slot)
                    continue;
                if (!byRenderer.TryGetValue(slot, out var map))
                    byRenderer[slot] = map = new Dictionary<int, float>();
                foreach (var (index, weight) in weights)
                    map[index] = weight;
            }
            if (byName != null)
                foreach (var (name, weights) in byName)
                {
                    if (assembly.Nodes.ByName(name) is not { } slot || byRenderer.ContainsKey(slot))
                        continue;
                    byRenderer[slot] = new Dictionary<int, float>(weights);
                }
            if (meta.ShapeDefaults)
                foreach (var slot in names.Keys)
                    if (names.TryGetValue(slot, out var n) && order.ContainsKey(n))
                        byRenderer.TryAdd(slot, new Dictionary<int, float>());

            foreach (var (slot, overrides) in byRenderer)
            {
                if (!names.TryGetValue(slot, out var fileName) || !order.TryGetValue(fileName, out var shapes))
                    continue;
                var renderer = slot.GetComponent<SkinnedMeshRenderer>() ?? slot.GetComponentInChildren<SkinnedMeshRenderer>();
                if (renderer == null)
                    continue;
                var wanted = new List<(string, string, float)>();
                for (int i = 0; i < shapes.Count; i++)
                {
                    float weight = meta.ShapeDefaults ? shapes[i].Weight : 0f;
                    if (overrides.TryGetValue(i, out var set))
                        weight = set;
                    // a saved weight past 0..100 is an overdriven shape, kept as it was set
                    if (MathF.Abs(weight) > 1e-4f)
                        wanted.Add((shapes[i].Name, shapes[i].ShapeName, weight / 100f));
                }
                if (wanted.Count > 0)
                    result.Add((renderer, wanted));
            }
        }
        // body under clothing the package cuts away at upload where its hide shapes move it. the hide shapes go fully
        // on instead, the same parts tucked out of sight with nothing deleted - xlinka
        foreach (var cut in UnityBuildTools.Of(assembly.Candidate).ShapeCuts)
        {
            if (cut.Doc["shapeKeysSet"]?["mainSet"] is not UnitySeq set || assembly.Nodes.Resolve(cut.Node) is not { } owner
                || owner.GetComponent<SkinnedMeshRenderer>() is not { } renderer)
                continue;
            var hides = set.Items.Select(i => i.Text).Where(n => !string.IsNullOrEmpty(n)).Select(n => (n!, n!, 1f)).ToList();
            if (hides.Count == 0)
                continue;
            int at = result.FindIndex(r => ReferenceEquals(r.Item1, renderer));
            if (at >= 0)
                result[at].Item2.AddRange(hides);
            else
                result.Add((renderer, hides));
        }
        return result;
    }

    // world thread. only writes once the mesh has loaded and the shapes have indices
    public static bool TryWriteShapeWeights(SkinnedMeshRenderer renderer, List<(string Name, string Shape, float Weight)> shapes)
    {
        if (renderer.IsDestroyed)
            return true;
        var asset = renderer.MeshAsset.Asset;
        if (asset?.MeshData == null)
            return false;
        foreach (var (name, shape, weight) in shapes)
        {
            int index = asset.BlendShapeIndex(name);
            if (index < 0)
                index = asset.BlendShapeIndex(shape);
            if (index < 0)
                index = asset.BlendShapeIndex(name + "." + shape);
            if (index < 0)
                continue;
            while (renderer.BlendShapeWeights.Count <= index)
                renderer.BlendShapeWeights.Add(0f);
            renderer.SetBlendShapeWeight(index, weight);
        }
        return true;
    }
}
