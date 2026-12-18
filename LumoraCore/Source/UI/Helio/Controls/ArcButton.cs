// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class ArcButton : Button, IUIScrollHandler
{
    // angles like on ArcSegment, radii from the middle of the rect
    public readonly record struct Area(float Start, float Length, float Inner, float Outer);

    // for a button that presses wider than its arc is drawn. null = the arc. not synced, only whoever set it presses by it
    public Area? PressArea { get; set; }

    // wheel over it, up is positive, true when its been used. not synced either
    public Func<float, bool>? Scrolled { get; set; }

    public bool HandleScroll(in UIInteractionContext context, in float2 axis)
        => Scrolled != null && CanInteract && float.IsFinite(axis.y) && axis.y != 0f && Scrolled(axis.y);

    public override bool HitsPoint(in float2 point)
    {
        if (PressArea is { } area && RectTransform is { } rectTransform)
        {
            var rect = rectTransform.ArrangedRect;
            float dx = point.x - (rect.xMin + rect.width * 0.5f);
            float dy = point.y - (rect.yMin + rect.height * 0.5f);
            return ArcSegment.Covers(dx, dy, area.Start, area.Length, area.Inner, area.Outer);
        }
        var arc = Slot?.GetComponent<ArcSegment>();
        return arc != null ? arc.HitsPoint(point) : base.HitsPoint(point);
    }
}
