// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// only the outline follows the drag, the board is laid out once on release
[ComponentCategory("Hidden")]
public sealed class BoardResizeHandle : PointerElement
{
    internal WritingSurface? Surface;

    private readonly PanelResizeFrame _outline = new();
    private static readonly float2 Sides = new(1f, -1f);
    private float2 _size;
    private float3 _from;
    private bool _pulling;

    protected override void OnPress(in UIInteractionContext context)
    {
        _outline.Clear();
        _pulling = Surface is { IsDestroyed: false, MayWrite: true };
        if (!_pulling)
            return;
        _size = Surface!.Metres / WritingSurface.PanelScale;
        _from = Surface.Slot.GlobalPointToLocal(context.WorldPoint);
    }

    private float2 SizeAt(in UIInteractionContext context)
    {
        var by = (Surface!.Slot.GlobalPointToLocal(context.WorldPoint) - _from) / WritingSurface.PanelScale;
        var least = Surface.LeastSize;
        var size = new float2(_size.x + by.x, _size.y - by.y);
        return float.IsFinite(size.x) && float.IsFinite(size.y)
            ? new float2(System.MathF.Max(size.x, least.x), System.MathF.Max(size.y, least.y)) : _size;
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        if (_pulling && Surface is { IsDestroyed: false })
            _outline.Show(Surface.Slot, _size, SizeAt(in context), Sides, WritingSurface.PanelScale);
    }

    protected override void OnRelease(in UIInteractionContext context)
    {
        _outline.Clear();
        if (!_pulling || Surface is not { IsDestroyed: false } surface)
            return;
        _pulling = false;
        var size = SizeAt(in context);
        if (size != _size)
            surface.Resize(size);
    }

    public override void OnDestroy()
    {
        _outline.Clear();
        base.OnDestroy();
    }
}
