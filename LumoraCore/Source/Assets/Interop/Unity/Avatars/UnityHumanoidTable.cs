// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// the animator avatar asset can supply humanoid settings without a model file - xlinka
internal static class UnityHumanoidTable
{
    private const int AnimatorClass = 95;
    private const int AvatarClass = 90;

    // nearest animator on or under the root with a humanoid avatar asset, null if none
    public static UnityModelMeta? Of(UnitySceneObject root, UnityPackageArchive archive)
    {
        var queue = new Queue<UnitySceneObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var obj = queue.Dequeue();
            if (obj.EditorOnly)
                continue;
            foreach (var d in obj.Components)
            {
                if (d.ClassId != AnimatorClass || d["m_Avatar"]?.Ref is not { Guid: { Length: > 0 } guid } avatar)
                    continue;
                var table = Read(archive.ReadText(archive.Find(guid)), avatar.FileId);
                if (table != null)
                    return table;
            }
            foreach (var child in obj.Children)
                queue.Enqueue(child);
        }
        return null;
    }

    private static UnityModelMeta? Read(string? text, long fileId)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("%YAML", StringComparison.Ordinal))
            return null;
        UnityDocument? doc = null;
        foreach (var d in UnityYaml.Parse(text))
        {
            if (d.ClassId != AvatarClass)
                continue;
            if (doc == null || d.FileId == fileId)
                doc = d;
        }
        if (doc?["m_HumanDescription"]?["m_Human"] is not UnitySeq human || human.Items.Count == 0)
            return null;
        var table = new UnityModelMeta();
        foreach (var item in human.Items)
        {
            var bone = item["m_BoneName"]?.Text;
            var name = item["m_HumanName"]?.Text;
            if (!string.IsNullOrEmpty(bone) && !string.IsNullOrEmpty(name))
                table.HumanBones[name] = bone;
        }
        return table.HumanBones.ContainsKey("Hips") ? table : null;
    }
}
