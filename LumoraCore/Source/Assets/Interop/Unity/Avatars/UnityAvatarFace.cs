// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a named lid setup replaces name guessing, naming no blink means no blink
// shape numbers follow the files own order, not the model readers
// lid and jaw poses = bone rotation in parent, mirrored -xlinka
public static partial class UnityAvatarBuilder
{
    private enum LipSyncMode { Default = 0, JawBone = 1, JawShape = 2, Visemes = 3, VisemeValue = 4 }

    private enum EyelidKind { None = 0, Bones = 1, Shapes = 2 }

    private const string NoLidsNote = "The descriptor gives the eyes no lids, so the avatar does not blink.";
    private const string NoBlinkShapeNote = "The descriptor names no blink shape, so the avatar does not blink.";

    private static void ApplyFace(UnityImportCandidate candidate, Slot model, NodeIndex nodes, Assembly? assembly, UnityImportResult result,
        UnityVrcPlan? vrc = null)
    {
        var descriptor = candidate.Descriptor;
        if (descriptor == null)
            return;
        try
        {
            ApplyMouth(candidate, descriptor, model, nodes, assembly, result, vrc);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityPackage: the descriptor's lip sync could not be set: {ex.Message}");
        }
        try
        {
            ApplyEyes(candidate, descriptor, model, nodes, assembly, result);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityPackage: the descriptor's eyes could not be set: {ex.Message}");
        }
    }

    // ---- mouth ----

    private static void ApplyMouth(UnityImportCandidate candidate, UnityDocument descriptor, Slot model, NodeIndex nodes, Assembly? assembly,
        UnityImportResult result, UnityVrcPlan? vrc)
    {
        var mode = (LipSyncMode)Number(descriptor["lipSync"]);
        var voice = model.GetComponent<LipSyncAnalyzer>() ?? model.AttachComponent<LipSyncAnalyzer>();
        var visemes = model.GetComponent<VisemeWeightDriver>() ?? model.AttachComponent<VisemeWeightDriver>();
        visemes.Source.Target = voice;
        var named = (descriptor["VisemeBlendShapes"] ?? descriptor["visemeBlendshapes"]) as UnitySeq;
        if ((mode == LipSyncMode.Visemes || mode > LipSyncMode.VisemeValue) && !result.VisemesMapped && named is { Items.Count: > 0 }
            && !AnimatorReadsVoice(vrc))
        {
            // the shapes named with the mesh left empty go on the one mesh carrying every one of them - xlinka
            var shapes = named.Items.ConvertAll(item => item.Text ?? "");
            if (((descriptor["VisemeSkinnedMesh"] ?? descriptor["bodyMesh"])?.Ref.FileId ?? 0) == 0
                && VisemeMeshByShapes(candidate, nodes, assembly, shapes) is { } found)
            {
                visemes.ShapeMesh.Target = found;
                visemes.ShapeNames.Clear();
                foreach (var shape in shapes)
                    visemes.ShapeNames.Add(shape);
                result.VisemesMapped = true;
                result.Notes.Add(Lumora.Core.Components.Import.UnityImportLocale.VisemesFoundByShapes(found.Slot.SlotName.Value ?? "").Resolve());
            }
            else
                result.Notes.Add(Lumora.Core.Components.Import.UnityImportLocale.VisemesWithoutMesh.Resolve());
        }
        if (mode is LipSyncMode.Default or LipSyncMode.Visemes)
            return;
        // a mode newer than the ones read here keeps the viseme shapes the descriptor names. a body saved with one
        // lost its whole mouth before, the shapes were cleared as if it asked for none - xlinka
        if (mode > LipSyncMode.VisemeValue && result.VisemesMapped)
        {
            result.Notes.Add($"The descriptor's lip sync mode {(int)mode} is not one this import knows, its viseme shapes move the mouth.");
            return;
        }

        // other modes drive no shape per sound, the driver stays as the voice value the animator reads
        visemes.ShapeNames.Clear();
        visemes.ShapeMesh.Target = null!;
        visemes.ExactShapes.Value = true;
        result.VisemesMapped = false;

        if (mode == LipSyncMode.JawBone)
        {
            var jaw = Bone(candidate, nodes, descriptor["lipSyncJawBone"]);
            if (jaw == null)
            {
                result.Notes.Add("The descriptor opens the mouth with a jaw bone this import does not have; the mouth stays still.");
                return;
            }
            var driver = model.GetComponent<VoiceJawDriver>() ?? model.AttachComponent<VoiceJawDriver>();
            driver.Source.Target = voice;
            driver.Jaw.Target = jaw;
            driver.ShutRotation.Value = ProjectRotation(jaw, Rotation(descriptor["lipSyncJawClosed"]) ?? floatQ.Identity);
            driver.OpenRotation.Value = ProjectRotation(jaw, Rotation(descriptor["lipSyncJawOpen"]) ?? floatQ.Identity);
            result.Notes.Add($"The mouth opens the jaw bone '{jaw.SlotName.Value}' as the wearer talks.");
        }
        else if (mode == LipSyncMode.JawShape)
        {
            var mesh = Renderer(candidate, nodes, descriptor["VisemeSkinnedMesh"]);
            var shape = descriptor["MouthOpenBlendShapeName"]?.Text;
            if (mesh == null || string.IsNullOrEmpty(shape) || shape == "-none-")
            {
                result.Notes.Add("The descriptor opens the mouth with a shape this import does not have; the mouth stays still.");
                return;
            }
            var driver = model.GetComponent<VoiceJawDriver>() ?? model.AttachComponent<VoiceJawDriver>();
            driver.Source.Target = voice;
            driver.ShapeMesh.Target = mesh;
            driver.OpenShape.Value = shape;
            result.Notes.Add($"The mouth opens with the shape '{shape}' as the wearer talks.");
        }
        else if (mode == LipSyncMode.VisemeValue)
        {
            result.Notes.Add("Lip sync moves no shapes itself; the avatar's animator reads the viseme value.");
        }
    }

    // an animator that reads the voice or viseme value moves the mouth itself - xlinka
    private static bool AnimatorReadsVoice(UnityVrcPlan? vrc)
    {
        if (vrc?.Program is not { } program)
            return false;
        var read = program.Controller.ReferencedParameters();
        var graph = program.Graph;
        void Add(int parameter)
        {
            if (parameter >= 0 && parameter < graph.ParameterNames.Count)
                read.Add(graph.ParameterNames[parameter]);
        }
        foreach (var tree in graph.Trees)
        {
            Add(tree.Parameter);
            if (tree.Type is 1 or 2 or 3)
                Add(tree.ParameterY);
            if (tree.Type == 4)
                foreach (var direct in tree.Direct)
                    Add(direct);
        }
        return read.Contains("Viseme") || read.Contains("Voice");
    }

    // every distinct shape the descriptor names, blanks left out, has to be on the mesh, and only one mesh may qualify - xlinka
    private static SkinnedMeshRenderer? VisemeMeshByShapes(UnityImportCandidate candidate, NodeIndex nodes, Assembly? assembly, List<string> named)
    {
        var need = new HashSet<string>(StringComparer.Ordinal);
        foreach (var shape in named)
            if (!string.IsNullOrWhiteSpace(shape) && shape != "-none-")
                need.Add(shape);
        if (need.Count == 0)
            return null;
        var found = new HashSet<SkinnedMeshRenderer>();
        void Consider(Slot? slot, IEnumerable<string> shapes)
        {
            if (slot?.GetComponent<SkinnedMeshRenderer>() is not { } renderer)
                return;
            var have = new HashSet<string>(shapes, StringComparer.Ordinal);
            if (need.IsSubsetOf(have))
                found.Add(renderer);
        }
        foreach (var mesh in candidate.Meshes)
            if (mesh.ShapeNames != null)
                Consider(nodes.Resolve(mesh.Node), mesh.ShapeNames);
        if (assembly != null)
            foreach (var (_, file, _, names) in assembly.Models)
            {
                if (file.File == null || names.Count == 0)
                    continue;
                var shapes = UnityFbxShapes.Read(file.File);
                foreach (var (slot, nodeName) in names)
                    if (shapes.TryGetValue(nodeName, out var list))
                        Consider(slot, list.ConvertAll(s => s.Name).Concat(list.ConvertAll(s => s.ShapeName)));
            }
        return found.Count == 1 ? found.First() : null;
    }

    // ---- eyes ----

    private static void ApplyEyes(UnityImportCandidate candidate, UnityDocument descriptor, Slot model, NodeIndex nodes, Assembly? assembly, UnityImportResult result)
    {
        var gaze = model.GetComponent<EyeGazeDriver>() ?? model.AttachComponent<EyeGazeDriver>();
        var blink = model.GetComponent<BlinkDriver>() ?? model.AttachComponent<BlinkDriver>();
        if (descriptor["enableEyeLook"] is { } eyeLook && Number(eyeLook) == 0)
        {
            gaze.Enabled.Value = false;
            result.Notes.Add("Eye look is off in the descriptor, so the eyes stay still.");
            return;
        }

        var settings = descriptor["customEyeLookSettings"];
        if (settings == null)
            return;

        gaze.LeftEye.Target = Bone(candidate, nodes, settings["leftEye"])!;
        gaze.RightEye.Target = Bone(candidate, nodes, settings["rightEye"])!;
        gaze.LeftEyeLimits.Value = Limits(settings, "left");
        gaze.RightEyeLimits.Value = Limits(settings, "right");
        // gaze turns the eye bones only, look shapes on these faces belong to face tracking
        gaze.ExactEyes.Value = true;

        switch ((EyelidKind)Number(settings["eyelidType"]))
        {
            case EyelidKind.None:
                blink.ExactLids.Value = true;
                result.Notes.Add(NoLidsNote);
                break;
            case EyelidKind.Bones:
                LidBones(candidate, nodes, settings, blink);
                break;
            case EyelidKind.Shapes:
                LidShapes(candidate, nodes, assembly, settings, blink, result);
                break;
        }
    }

    // degrees per eye = up, down, left, right, each the angle from straight to that look
    // a blank one stays 0 so the gaze's own cone applies, one set to no turn gets a sliver above 0 so it still reads as set
    private static float4 Limits(UnityNode settings, string eye)
    {
        var straight = Rotation(settings["eyesLookingStraight"]?[eye]) ?? floatQ.Identity;
        float Way(string key)
        {
            var to = Rotation(settings[key]?[eye]);
            if (to == null)
                return 0f;
            float dot = MathF.Min(1f, MathF.Abs(floatQ.Dot(straight.Normalized, to.Value.Normalized)));
            return MathF.Max(2f * MathF.Acos(dot) * (180f / MathF.PI), 0.01f);
        }
        return new float4(Way("eyesLookingUp"), Way("eyesLookingDown"), Way("eyesLookingLeft"), Way("eyesLookingRight"));
    }

    private static void LidShapes(UnityImportCandidate candidate, NodeIndex nodes, Assembly? assembly, UnityNode settings,
        BlinkDriver blink, UnityImportResult result)
    {
        long id = settings["eyelidsSkinnedMesh"]?.Ref.FileId ?? 0;
        var node = id != 0 ? candidate.ResolveComponent(id) : null;
        var slot = node != null ? nodes.Resolve(node) : null;
        var mesh = slot?.GetComponent<SkinnedMeshRenderer>() ?? slot?.GetComponentInChildren<SkinnedMeshRenderer>();
        var numbers = Numbers(settings["eyelidsBlendshapes"]);
        if (mesh == null || slot == null)
        {
            result.Notes.Add("The descriptor's eyelid mesh is not in this import; blinks are found by name.");
            return;
        }
        var order = ShapeOrder(candidate, assembly, slot);
        if (order == null)
        {
            result.Notes.Add("The eyelid shapes could not be read from the model file; blinks are found by name.");
            return;
        }

        string Name(int at)
        {
            if (at < 0 || at >= numbers.Count || numbers[at] < 0 || numbers[at] >= order.Count)
                return "";
            var shape = order[numbers[at]];
            // the mesh's own shape name, when its shapes are already loaded
            var asset = mesh.MeshAsset.Asset;
            foreach (var candidateName in new[] { shape.Name, shape.ShapeName, shape.Name + "." + shape.ShapeName })
                if (mesh.GetBlendShapeIndex(candidateName) >= 0 || (asset?.MeshData != null && asset.BlendShapeIndex(candidateName) >= 0))
                    return candidateName;
            return shape.Name;
        }

        blink.ExactLids.Value = true;
        blink.LidMesh.Target = mesh;
        blink.BlinkShape.Value = Name(0);
        blink.LookUpShape.Value = Name(1);
        blink.LookDownShape.Value = Name(2);
        if (string.IsNullOrEmpty(blink.BlinkShape.Value))
            result.Notes.Add(NoBlinkShapeNote);
        Logger.Debug($"UnityPackage: lids on '{slot.SlotName.Value}': blink '{blink.BlinkShape.Value}', up '{blink.LookUpShape.Value}', down '{blink.LookDownShape.Value}'");
    }

    // renderer shapes in project numbering, the model file's own order for its node
    private static List<UnityFbxShapes.Shape>? ShapeOrder(UnityImportCandidate candidate, Assembly? assembly, Slot slot)
    {
        if (assembly != null)
        {
            // a mesh asset's channels are the numbering
            foreach (var mesh in candidate.Meshes)
                if (mesh.ShapeNames != null && ReferenceEquals(assembly.Nodes.Resolve(mesh.Node), slot))
                    return mesh.ShapeNames.ConvertAll(name => new UnityFbxShapes.Shape(name, name, 0f));
            foreach (var (_, file, _, names) in assembly.Models)
            {
                if (!names.TryGetValue(slot, out var fileName) || file.File == null)
                    continue;
                return UnityFbxShapes.Read(file.File).TryGetValue(fileName, out var shapes) ? shapes : null;
            }
            return null;
        }
        if (candidate.Model?.File == null)
            return null;
        return UnityFbxShapes.Read(candidate.Model.File).TryGetValue(slot.SlotName.Value ?? "", out var own) ? own : null;
    }

    private static void LidBones(UnityImportCandidate candidate, NodeIndex nodes, UnityNode settings, BlinkDriver blink)
    {
        // order = upper left, upper right, lower left, lower right, same as the blink driver
        var lids = new (string Field, string Row, string Eye)[]
        {
            ("upperLeftEyelid", "upper", "left"), ("upperRightEyelid", "upper", "right"),
            ("lowerLeftEyelid", "lower", "left"), ("lowerRightEyelid", "lower", "right"),
        };
        blink.ExactLids.Value = true;
        blink.LidBones.Clear();
        blink.LidOpen.Clear();
        blink.LidShut.Clear();
        blink.LidUp.Clear();
        blink.LidDown.Clear();
        foreach (var (field, row, eye) in lids)
        {
            var bone = Bone(candidate, nodes, settings[field]);
            blink.LidBones.Add(bone);
            floatQ Pose(string state)
                => bone != null && Rotation(settings[state]?[row]?[eye]) is { } q ? ProjectRotation(bone, q) : new floatQ(0f, 0f, 0f, 0f);
            blink.LidOpen.Add(Pose("eyelidsDefault"));
            blink.LidShut.Add(Pose("eyelidsClosed"));
            blink.LidUp.Add(Pose("eyelidsLookingUp"));
            blink.LidDown.Add(Pose("eyelidsLookingDown"));
        }
    }

    // ---- reading ----

    private static Slot? Bone(UnityImportCandidate candidate, NodeIndex nodes, UnityNode? reference)
    {
        long id = reference?.Ref.FileId ?? 0;
        var node = id != 0 ? candidate.ResolveTransform(id) ?? candidate.ResolveObject(id) : null;
        return node != null ? nodes.Resolve(node) : null;
    }

    private static SkinnedMeshRenderer? Renderer(UnityImportCandidate candidate, NodeIndex nodes, UnityNode? reference)
    {
        long id = reference?.Ref.FileId ?? 0;
        var node = id != 0 ? candidate.ResolveComponent(id) : null;
        var slot = node != null ? nodes.Resolve(node) : null;
        return slot?.GetComponent<SkinnedMeshRenderer>() ?? slot?.GetComponentInChildren<SkinnedMeshRenderer>();
    }

    // int, quoted or not
    private static int Number(UnityNode? node)
        => int.TryParse(node?.Text?.Trim().Trim('\'', '"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // int list, written as items or packed little-endian hex, how the project stores a plain int array, ffs
    private static List<int> Numbers(UnityNode? node)
    {
        var list = new List<int>();
        if (node is UnitySeq seq)
        {
            foreach (var item in seq.Items)
                list.Add(Number(item));
            return list;
        }
        var hex = node?.Text?.Trim() ?? "";
        for (int i = 0; i + 8 <= hex.Length; i += 8)
        {
            if (uint.TryParse(hex.AsSpan(i, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw))
                list.Add((int)System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(raw));
        }
        return list;
    }

    // null when all zeros, never set
    private static floatQ? Rotation(UnityNode? node)
    {
        if (node == null)
            return null;
        var q = new floatQ(node["x"]?.Float() ?? 0f, node["y"]?.Float() ?? 0f, node["z"]?.Float() ?? 0f, node["w"]?.Float() ?? 0f);
        return MathF.Abs(q.x) + MathF.Abs(q.y) + MathF.Abs(q.z) + MathF.Abs(q.w) < 1e-6f ? null : q.Normalized;
    }

    // project rotation of a bone in its parent, as our local rotation
    // the model reader can slip pivot helpers above a bone, so the parent is the nearest real one, not the helper
    private static floatQ ProjectRotation(Slot bone, floatQ local)
    {
        var ours = MirrorRotation(local);
        var parent = bone.Parent;
        if (parent == null)
            return ours;
        var frame = parent;
        while (frame.Parent != null && (frame.SlotName.Value ?? "").Contains("$AssimpFbx$", StringComparison.Ordinal))
            frame = frame.Parent;
        return ReferenceEquals(frame, parent) ? ours : parent.GlobalRotationToLocal(frame.GlobalRotation * ours);
    }
}
