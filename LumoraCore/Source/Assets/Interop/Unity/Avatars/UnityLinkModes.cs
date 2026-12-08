// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private readonly record struct LinkSettings(bool Recursive, bool Position, bool Rotation, bool Scale,
        bool AutoScale, bool PowersOfTen, float ScaleFactor, bool ForceOne);

    private static int LinkVersion(UnityNode data) => System.Math.Max(0, data["version"]?.Int() ?? 0);

    private static LinkSettings ReadLinkSettings(UnityNode data, bool externalSkinReference)
    {
        int version = LinkVersion(data);
        bool recursive = (data["recursive"]?.Int() ?? 0) != 0;
        bool position = (data["alignPosition"]?.Int() ?? 0) != 0;
        bool rotation = (data["alignRotation"]?.Int() ?? 0) != 0;
        bool scale = (data["alignScale"]?.Int() ?? 0) != 0;
        bool autoScale = (data["autoScaleFactor"]?.Int(1) ?? 1) != 0;
        bool powersOfTen = (data["scalingFactorPowersOf10Only"]?.Int(1) ?? 1) != 0;
        float factor = data["skinRewriteScalingFactor"]?.Float(1f) ?? 1f;
        if (version < 7)
        {
            int mode = version < 1 ? ((data["useBoneMerging"]?.Int() ?? 0) != 0 ? 0 : 1) : data["linkMode"]?.Int(4) ?? 4;
            int offsets = version < 3 ? ((data["keepBoneOffsets"]?.Int() ?? 0) != 0 ? 1 : 2) : data["keepBoneOffsets2"]?.Int() ?? 0;
            if (version < 2)
                factor = 1f;
            if (version < 4 && mode != 0)
                factor = 0f;
            if (version < 5 && mode == 1)
                powersOfTen = false;
            recursive = mode == 4 ? externalSkinReference : mode != 3;
            position = rotation = scale = offsets == 0 ? recursive : offsets == 2;
            autoScale = factor <= 0f && recursive;
            if (factor <= 0f)
                factor = 1f;
        }
        return new LinkSettings(recursive, position, rotation, scale, autoScale, powersOfTen,
            float.IsFinite(factor) ? factor : 1f, (data["forceOneWorldScale"]?.Int() ?? 0) != 0);
    }

    private static bool ExternalSkinReference(Slot prop, NodeIndex nodes)
    {
        var root = nodes.ImportRoot ?? nodes.PathTop ?? nodes.Top;
        if (root == null)
            return false;
        foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (ReferenceEquals(renderer.Slot, prop) || renderer.Slot.IsDescendantOf(prop))
                continue;
            if (renderer.BindsBoneUnder(prop))
                return true;
        }
        return false;
    }
}
