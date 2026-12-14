// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

// hand-added UI uses parent-fill and per-metric layout defaults
// retain stock defaults for engine panels and saved canvas rules - xlinka
public static class BuilderDefaults
{
    public static Component AttachByHand(Slot slot, Type type)
    {
        bool hadRect = slot.GetComponent<RectTransform>() != null;
        var attached = slot.AttachComponent(type);
        Apply(attached, hadRect);
        return attached;
    }

    public static T AttachByHand<T>(Slot slot) where T : Component, new() => (T)AttachByHand(slot, typeof(T));

    // slotHadRect = the slot had a rect before this attach. only a rect the attach itself brought gets touched and
    // only while it still sits at the stock box, so a component that places its own rect keeps it
    public static void Apply(Component? attached, bool slotHadRect)
    {
        var slot = attached?.Slot;
        if (slot == null || attached!.IsDestroyed || slot.IsDestroyed)
            return;
        // a body put on by hand starts off, switched on it falls or flies off the moment it lands before its even set up -xlinka
        if (attached is Lumora.Core.Components.RigidBody body)
        {
            body.Enabled.Value = false;
            return;
        }
        if (attached is Canvas canvas)
        {
            canvas.PerMetricPriority.Value = true;
            // a root has no parent to fill, one put on by hand before the canvas would leave the canvas with no size
            if (slot.GetComponent<RectTransform>() is { } root && IsFilled(root))
                Box(root);
            return;
        }
        if (slotHadRect || slot.GetComponent<Canvas>() != null)
            return;
        if (slot.GetComponent<RectTransform>() is { } rect && IsStockBox(rect))
            Fill(rect);
    }

    public static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }

    private static void Box(RectTransform rect)
    {
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-50f, -50f);
        rect.OffsetMax.Value = new float2(50f, 50f);
    }

    public static bool IsStockBox(RectTransform rect)
        => rect.AnchorMin.Value == new float2(0.5f, 0.5f) && rect.AnchorMax.Value == new float2(0.5f, 0.5f)
           && rect.OffsetMin.Value == new float2(-50f, -50f) && rect.OffsetMax.Value == new float2(50f, 50f);

    private static bool IsFilled(RectTransform rect)
        => rect.AnchorMin.Value == float2.Zero && rect.AnchorMax.Value == float2.One
           && rect.OffsetMin.Value == float2.Zero && rect.OffsetMax.Value == float2.Zero;
}
