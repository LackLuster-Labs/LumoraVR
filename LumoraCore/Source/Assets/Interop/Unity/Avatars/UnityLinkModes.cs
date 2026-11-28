// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Linq;
using Lumora.Core.Components;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private const int LinkReparentRoot = 3;
    private const int LinkAuto = 4;

    // a link that only moves its root under the target, no bone matching by name. auto picks that unless a skinned
    // mesh of the links own object is drawn with bones inside the prop, a rig helper named Head or Spine would get
    // merged into the creatures own Head or Spine otherwise and drag the whole skeleton about -xlinka
    private static bool ReparentsRoot(UnityComponentRef link, UnityNode data, Slot prop, NodeIndex nodes)
    {
        int mode = data["linkMode"]?.Int(LinkAuto) ?? LinkAuto;
        if (mode == LinkReparentRoot)
            return true;
        if (mode != LinkAuto)
            return false;
        var owner = nodes.Resolve(link.Node) ?? prop;
        foreach (var renderer in owner.GetComponentsInChildren<SkinnedMeshRenderer>())
            if (renderer.Bones.Any(b => b != null && (ReferenceEquals(b, prop) || b.IsDescendantOf(prop))))
                return false;
        return true;
    }

    private static void Reparent(Slot prop, Slot target, NodeIndex nodes)
    {
        var before = prop.Parent;
        prop.SetParent(target, preserveGlobalTransform: true);
        if (before != null && ReferenceEquals(prop.Parent, target))
            nodes.LeftBehind.Add(before);
    }
}
