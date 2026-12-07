// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

internal static class HeldSlotInspector
{
    public static ReferenceGrip? Find(HandTool hand)
    {
        if (hand.ActiveToolItem.Target is not DevToolItem tool || !tool.IsEquippedInHand(hand)
            || hand.Grabber is not { } grabber)
            return null;

        var held = grabber.GrabbedObjects;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component { IsDestroyed: false, Slot: { IsDestroyed: false, IsActive: true } slot })
                continue;
            if (slot.GetComponent<ReferenceGrip>() is not
                { IsDestroyed: false, Enabled.Value: true, Temporary.Value: true, SpawnInstanceOnActivate.Value: true } card
                || !string.IsNullOrEmpty(card.Method.Value)
                || card.Target.Target is not Slot { IsDestroyed: false } target
                || !ReferenceEquals(card.World, hand.World) || !ReferenceEquals(target.World, hand.World))
                continue;
            return card;
        }
        return null;
    }

    public static void Open(HandTool hand, ReferenceGrip card)
    {
        if (!ReferenceEquals(Find(hand), card) || card.Target.Target is not Slot target)
            return;
        SceneInspectorPanel.SpawnAt(hand.World, target, card.Slot.GlobalPosition);
    }
}
