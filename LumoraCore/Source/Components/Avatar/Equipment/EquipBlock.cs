// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// Check before copying or configuring the avatar. Any enabled block in its tree prevents equip.
[ComponentCategory("Users/Avatar")]
public class EquipBlock : Component
{
    public static bool Blocks(Slot? avatar)
        => avatar is { IsDestroyed: false } && OwnParts.Component<EquipBlock>(avatar, static b => b.Enabled.Value) != null;
}
