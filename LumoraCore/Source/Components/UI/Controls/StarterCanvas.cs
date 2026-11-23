// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.UI;

// One canvas unit is one millimeter. Layout uses BuilderDefaults.
public static class StarterCanvas
{
    public static readonly float2 Size = new(800f, 600f);
    public const float UnitScale = 0.001f;
    public const float Padding = 16f;
    public const float Spacing = 8f;

    public static void Build(Slot slot)
    {
        slot.SlotName.Value = "Canvas";
        slot.LocalScale.Value = float3.One * UnitScale;
        FaceMaker(slot);

        var canvas = slot.AttachComponent<Canvas>();
        canvas.PerMetricPriority.Value = true;
        canvas.Size.Value = Size;

        // hand grabs use this volume, the beam grabs through the canvas. ApplySize keeps it at canvas size
        var volume = slot.AttachComponent<BoxCollider>();
        volume.Type.Value = ColliderType.Trigger;
        volume.IgnoreRaycasts.Value = true;
        volume.CharacterCollider.Value = false;
        volume.Size.Value = new float3(Size.x, Size.y, 20f);

        var grab = slot.AttachComponent<Grabbable>();
        grab.Scalable.Value = true;

        var panel = slot.AddSlot("Panel");
        BuilderDefaults.Fill(panel.AttachComponent<RectTransform>());
        panel.AttachComponent<Image>().Tint.Value = DashTheme.Panel;
        var column = panel.AttachComponent<VerticalLayout>();
        column.Spacing.Value = Spacing;
        column.PaddingLeft.Value = Padding;
        column.PaddingRight.Value = Padding;
        column.PaddingTop.Value = Padding;
        column.PaddingBottom.Value = Padding;
    }

    // canvases read from their +Z side, so +Z goes toward the head
    private static void FaceMaker(Slot slot)
    {
        var head = slot.World?.LocalUser?.Root?.HeadPosition;
        var toViewer = head.HasValue ? head.Value - slot.GlobalPosition : float3.Zero;
        toViewer.y = 0f;
        if (toViewer.LengthSquared > 1e-6f)
            slot.GlobalRotation = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toViewer.x, toViewer.z));
    }
}
