// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Scripting;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

// the kind the publish page starts on, the creator can still pick another. run on the thing's own world
public static class MarketKindGuess
{
    public static string Of(Slot root)
    {
        if (root == null || root.IsDestroyed)
            return MarketKinds.Object;
        // the same test the inventory uses for an avatar item, the service only lets an avatar item go up as an avatar
        if (Inventory.ItemKindOf(root) == Inventory.AvatarKind)
            return MarketKinds.Avatar;
        if (root.GetComponent<MaterialOrb>() is { } orb)
            return orb.Material is CustomShaderMaterial ? MarketKinds.Shader : MarketKinds.Material;
        if (root.GetComponent<ToolItem>() != null)
            return MarketKinds.Tool;
        if (root.GetComponent<AudioClipOrb>() != null)
            return MarketKinds.Audio;
        return ScriptGraphEditing.GraphsUnder(root).Packed.Count > 0 ? MarketKinds.Script : MarketKinds.Object;
    }
}
