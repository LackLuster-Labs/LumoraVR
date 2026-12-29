// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;

namespace Lumora.Core.Assets.Interop.Unity;

// what a package that isn't an avatar wants from the avatar it goes on, read from its setup before anything is built
public sealed class UnityClothing
{
    public readonly List<string> LinksOnto = new();
    public readonly List<string> Follows = new();
    public readonly List<string> BodyShapes = new();
    public bool ByNames;

    // a prepared candidate that links onto an avatar, else one whose model file describes a humanoid body
    public static UnityClothing? Read(UnityImportCandidate candidate)
    {
        if (candidate.IsAvatar || candidate.IsWorld || !candidate.IsPrepared)
            return null;
        var info = new UnityClothing();
        foreach (var link in candidate.Links)
        {
            var data = link.Data;
            if (data == null)
                continue;
            if (data["linkTo"] is UnitySeq targets && targets.Items.FirstOrDefault() is { } first)
            {
                if ((first["useBone"]?.Int(1) ?? 1) != 0 && UnityModelMeta.HumanBoneLabel(first["bone"]?.Int() ?? 0) is { } bone)
                    info.Add(info.LinksOnto, bone);
                else if (first["offset"]?.Text is { Length: > 0 } offset)
                    info.Add(info.LinksOnto, offset);
            }
            else if (data["bonePathOnAvatar"]?.Text is { Length: > 0 } path)
                info.Add(info.LinksOnto, path);
            else
                info.Add(info.LinksOnto, UnityModelMeta.HumanBoneLabel(data["boneOnAvatar"]?.Int() ?? 0) ?? "Hips");
        }
        var tools = UnityBuildTools.Of(candidate);
        foreach (var (kind, part) in tools.ModularAvatar)
        {
            switch (kind)
            {
                case UnityBuildTools.Ma.MergeArmature:
                    info.Add(info.LinksOnto, part.Doc["mergeTarget"]?["referencePath"]?.Text ?? "");
                    break;
                case UnityBuildTools.Ma.BlendshapeSync when part.Doc["Bindings"] is UnitySeq bindings:
                    foreach (var binding in bindings.Items)
                        info.Add(info.Follows, binding["ReferenceMesh"]?["referencePath"]?.Text ?? "");
                    break;
                case UnityBuildTools.Ma.ShapeChanger when part.Doc["m_shapes"] is UnitySeq shapes:
                    foreach (var item in shapes.Items)
                        info.Add(info.BodyShapes, item["ShapeName"]?.Text ?? "");
                    break;
            }
        }
        foreach (var part in tools.ShapeLinks)
            info.Add(info.Follows, part.Data?["baseObj"]?.Text ?? "");
        if (info.LinksOnto.Count > 0)
            return info;
        if (candidate.Model?.Meta is { } meta && Humanoid(UnityModelMeta.Parse(meta)))
        {
            info.ByNames = true;
            return info;
        }
        return null;
    }

    private void Add(List<string> into, string name)
    {
        name = name.Trim();
        if (name.Length > 0 && !into.Contains(name))
            into.Add(name);
    }

    private static bool Humanoid(UnityModelMeta meta)
    {
        var map = meta.HumanoidMap();
        return map.ContainsKey(BodyNode.Hips) && map.ContainsKey(BodyNode.Spine) && map.ContainsKey(BodyNode.LeftUpperLeg)
            && map.ContainsKey(BodyNode.RightUpperLeg) && map.ContainsKey(BodyNode.LeftUpperArm) && map.ContainsKey(BodyNode.RightUpperArm);
    }

    public static (int Found, int Total) Fit(UnityImportCandidate candidate, Slot avatar)
    {
        var skeleton = OwnParts.Component<SkeletonBuilder>(avatar) ?? avatar.GetComponentInChildren<SkeletonBuilder>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (skeleton != null)
            foreach (var bone in skeleton.BoneSlots)
                if (bone != null && ArmatureLinkNames.Key(bone.SlotName.Value) is { Length: > 0 } key)
                    keys.Add(key);
        var names = candidate.Model?.Meta is { } meta ? UnityModelMeta.Parse(meta).HumanBones.Values : Enumerable.Empty<string>();
        int found = 0, total = 0;
        foreach (var name in names.Distinct())
        {
            var key = ArmatureLinkNames.Key(name);
            if (key.Length == 0 || ArmatureLinkNames.IsContainer(key))
                continue;
            total++;
            if (keys.Contains(key))
                found++;
        }
        return (found, total);
    }
}
