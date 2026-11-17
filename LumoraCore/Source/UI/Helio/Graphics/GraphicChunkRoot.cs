// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[HideInInspector]
[ComponentCategory("UI/Helio")]
public sealed class GraphicChunkRoot : UIComputeComponent
{
    // 0 = normal UI. > 0 reserves a render-priority band above normal chunks, higher level = higher band
    // godot caps per-surface render_priority at 127 cause of course it does
    public int OverlayLevel { get; set; }

    // render-space translation in canvas pixels applied to this chunks whole mesh via ChunkSlot.LocalPosition
    // ScrollRect sets this to scroll content by shifting the chunk not mutating the content rect. zero = no offset
    public float2 RenderOffset { get; set; }

    public bool ScrollContent { get; set; }

    protected override void FlagChanges(RectTransform rect)
    {
        rect.MarkChangeDirty();
    }

    public override void PrepareCompute()
    {
    }
}
