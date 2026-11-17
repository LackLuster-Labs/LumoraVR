// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI.Layout;

// Drives a scaled float2 rect size from the previous computed layout, so changes appear one frame later. Writes only when size changes.
[ComponentCategory("UI/Helio/Layout")]
[DefaultUpdateOrder(100)]
public class RectSizeOutput : Component
{
    public readonly FieldDrive<float2> Target;

    public readonly Sync<float2> Scale;

    private RectTransform? _rect;

    public RectSizeOutput()
    {
        Target = new FieldDrive<float2>(this) { LocalValueOnly = true };
        Scale = new Sync<float2>(this, float2.One);
    }

    public override void OnUpdate(float delta)
    {
        if (!Target.IsLinkValid)
            return;
        if (_rect == null || _rect.IsDestroyed)
        {
            _rect = Slot.GetComponent<RectTransform>();
            if (_rect == null)
                return;
        }
        var size = _rect.LocalComputeRect.Size;
        var scale = Scale.Value;
        Target.SetValue(new float2(size.x * scale.x, size.y * scale.y));
    }
}
