// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// Depth counts descendant levels, 0 covers this slot only. Released objects move to world root.
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class ReleaseReturnBlock : Component, IReleaseReturnBlock
{
    public readonly Sync<bool> Blocks;
    public readonly Sync<int> Depth;

    public ReleaseReturnBlock()
    {
        Blocks = new Sync<bool>(this, true);
        Depth = new Sync<int>(this, int.MaxValue);
    }

    bool IReleaseReturnBlock.BlocksReturn => Enabled.Value && Blocks.Value;

    int IReleaseReturnBlock.ReturnBlockDepth => Depth.Value;
}
