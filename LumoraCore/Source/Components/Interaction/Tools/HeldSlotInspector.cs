// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// a card held with the dev tool opens what it names on a press. a slot gets a new inspector, a component its own
// small window unless its card already has a press of its own (material, texture, mesh) - xlinka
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
                || Opens(card) is not { } target
                || !ReferenceEquals(card.World, hand.World) || !ReferenceEquals(target.World, hand.World))
                continue;
            return card;
        }
        return null;
    }

    public static void Open(HandTool hand, ReferenceGrip card)
    {
        if (!ReferenceEquals(Find(hand), card))
            return;
        switch (Opens(card))
        {
            case Slot target:
                SceneInspectorPanel.SpawnAt(hand.World, target, card.Slot.GlobalPosition);
                break;
            case Component component:
                ComponentWindow.Spawn(hand.World, component, card.Slot.GlobalPosition);
                break;
        }
    }

    // a card for a field or list entry, or one with its own press, still takes the old way
    private static IWorldElement? Opens(ReferenceGrip card)
        => card.Target.Target switch
        {
            Slot { IsDestroyed: false } slot => slot,
            Component { IsDestroyed: false, Slot: { IsDestroyed: false } } component
                when !ReferenceGrip.HasOwnActivation(component) => component,
            _ => null,
        };
}
