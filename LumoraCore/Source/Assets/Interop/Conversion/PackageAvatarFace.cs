// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Logging;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// viseme Source and StrengthMultiplier map by name and shape bindings resolve in FinishVisemes - xlinka
public static partial class PackageTypeMap
{
    static partial void AliasesFace(Dictionary<string, string> aliases)
    {
        aliases["VisemeAnalyzer"] = "LipSyncAnalyzer";
        aliases["DirectVisemeDriver"] = "VisemeWeightDriver";
        // face tracking onto named mouth shapes, same list kept per mesh in FinishExpressions
        aliases["AvatarExpressionDriver"] = "MouthExpressionDriver";
        // eye timing and glances, the lid, widen, squeeze and pupil shapes and the eye pivots from the package all go
        // into the avatars blink, gaze and eye expression drivers in FinishEyes
        Carried.Add("EyeManager");
        Carried.Add("EyeLinearDriver");
        Carried.Add("EyeRotationDriver");
    }
}

public static partial class PackageObjectImporter
{
    // until set weights draw zero and a face driver on an avatar worn right after import finds no shapes and just
    // gives up -xlinka
    private static void FinishShapeNames(BuildContext context)
    {
        foreach (var element in context.ById.Values)
        {
            if (element is not SkinnedMeshRenderer renderer || renderer.IsDestroyed || renderer.BlendShapeNames.Count > 0
                || MeshUrlOf(renderer) is not { } url || !context.MeshShapeNames.TryGetValue(url, out var shapes))
                continue;
            foreach (var shape in shapes)
                renderer.BlendShapeNames.Add(shape);
            while (renderer.BlendShapeWeights.Count > shapes.Length)
                renderer.BlendShapeWeights.RemoveAt(renderer.BlendShapeWeights.Count - 1);
            while (renderer.BlendShapeWeights.Count < shapes.Length)
                renderer.BlendShapeWeights.Add(0f);
        }
    }

    // package viseme members in our shape name order, silence, PP to ou, then laughter
    private static readonly string[] PackageVisemes =
        { "Silence", "PP", "FF", "TH", "DD", "kk", "CH", "SS", "nn", "RR", "aa", "E", "ih", "oh", "ou", "Laugh" };

    // package mouth drives renderer weights by bloody index and bare viseme codes like "AA" or "PP" carry no name for
    // ours
    // index resolves through the meshs shape list. one driver per mesh so drives across renderers get one each -xlinka
    private static void FinishVisemes(BuildContext context)
    {
        if (context.Visemes.Count == 0)
            return;
        var named = NamedShapeEntries(context);
        foreach (var (driver, data) in context.Visemes)
        {
            if (driver.IsDestroyed)
                continue;

            var byMesh = new List<(SkinnedMeshRenderer Mesh, string[] Names)>();
            for (int v = 0; v < PackageVisemes.Length; v++)
            {
                if (ReadId(data, PackageVisemes[v]) is not { } id || ShapeOf(context, named, id) is not var (renderer, shape))
                    continue;

                int at = byMesh.FindIndex(entry => ReferenceEquals(entry.Mesh, renderer));
                if (at < 0)
                {
                    byMesh.Add((renderer, new string[PackageVisemes.Length]));
                    at = byMesh.Count - 1;
                }
                byMesh[at].Names[v] = shape;
            }

            for (int m = 0; m < byMesh.Count; m++)
            {
                var (mesh, names) = byMesh[m];
                var target = driver;
                if (m > 0)
                {
                    target = driver.Slot.AttachComponent<VisemeWeightDriver>();
                    target.Source.Target = driver.Source.Target;
                    target.StrengthMultiplier.Value = driver.StrengthMultiplier.Value;
                }
                target.ShapeMesh.Target = mesh;
                target.ShapeNames.Clear();
                var landed = new List<string>();
                for (int v = 0; v < names.Length; v++)
                {
                    target.ShapeNames.Add(names[v] ?? string.Empty);
                    if (names[v] != null)
                        landed.Add($"{PackageVisemes[v]}={names[v]}");
                }
                target.ExactShapes.Value = true;
                Logger.Log($"Package import: visemes on '{mesh.Slot?.SlotName.Value}' named from the package, {landed.Count} shape(s): {string.Join(" ", landed)}");
            }
        }
    }

    // renderer + shape a drive targets, a renderer weight entry read through its mesh or a named-shape driver entrys value
    private static (SkinnedMeshRenderer Renderer, string Shape)? ShapeOf(BuildContext context,
        Dictionary<string, (string Renderer, string Shape)> named, string id)
    {
        if (context.Graphs.Members.TryGetValue(id, out var record))
        {
            if (record.Owner is SkinnedMeshRenderer renderer && !renderer.IsDestroyed && record.Member == "BlendShapeWeights"
                && record.Index >= 0 && MeshUrlOf(renderer) is { } url && context.MeshShapeNames.TryGetValue(url, out var shapes)
                && record.Index < shapes.Length)
                return (renderer, shapes[record.Index]);
            return null;
        }
        if (named.TryGetValue(id, out var entry) && entry.Shape.Length > 0
            && context.ById.TryGetValue(entry.Renderer, out var element) && element is SkinnedMeshRenderer target && !target.IsDestroyed)
            return (target, entry.Shape);
        return null;
    }

    // named-shape driver entries keyed by value id, with renderer and shape
    private static Dictionary<string, (string Renderer, string Shape)> NamedShapeEntries(BuildContext context)
    {
        var entries = new Dictionary<string, (string Renderer, string Shape)>(StringComparer.OrdinalIgnoreCase);
        foreach (var data in context.NamedShapeDrivers)
        {
            if (ReadId(data, "Renderer") is not { } renderer
                || (data.TryGetNode("BlendShapes") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList list)
                continue;
            foreach (var node in list)
            {
                if (node is DataTreeDictionary entry
                    && (entry.TryGetNode("Value") as DataTreeDictionary)?.TryGetNode("ID") is DataTreeValue { Value: string valueId }
                    && (entry.TryGetNode("BlendShapeName") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string shape })
                    entries[valueId] = (renderer, shape);
            }
        }
        return entries;
    }
}
