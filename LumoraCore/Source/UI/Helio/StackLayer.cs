// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

// a chunk root layer whose first graphic writes depth makes it the sheets wall. walls draw first, highest first
// a lift step has to clear the walls depth push, 4 mm in view space, at the canvas scale. Scale doesnt move the hit
// area, motion only -xlinka
[ComponentCategory("UI/Helio/Layout")]
public sealed class StackLayer : UIComponent
{
    // canvas units, same space as the rects under it
    public readonly Sync<float2> Offset;
    // canvas units toward the viewing side
    public readonly Sync<float> Lift;
    public readonly Sync<float> Scale;
    // scale pivot, canvas units, before Offset
    public readonly Sync<float2> Pivot;

    public StackLayer()
    {
        Offset = new Sync<float2>(this, float2.Zero);
        Lift = new Sync<float>(this, 0f);
        Scale = new Sync<float>(this, 1f);
        Pivot = new Sync<float2>(this, float2.Zero);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Offset.OnChanged += _ => Notify();
        Lift.OnChanged += _ => Notify();
        Scale.OnChanged += _ => Notify();
        Pivot.OnChanged += _ => Notify();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        Notify();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Notify();
    }

    public override void OnDestroy()
    {
        Notify();
        base.OnDestroy();
    }

    private void Notify() => Slot?.GetComponentInParents<Canvas>()?.MarkPlacementDirty();
}
