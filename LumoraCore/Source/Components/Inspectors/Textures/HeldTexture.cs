// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components;

public static class HeldTexture
{
    // first held thing that fits wins. take sets the texture and records undo, false moves on to the next held item
    public static bool Offer(IReadOnlyList<IGrabbable> held, Grabber? grabber, Func<IAssetProvider<TextureAsset>, bool> take)
    {
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component { IsDestroyed: false } component || component.Slot is not { IsDestroyed: false } slot)
                continue;
            // only look on the held object not its children a panel keeps its theme sprite underneath and dropping the panel mustnt hand that bloody sprite over - xlinka
            var card = slot.GetComponent<ReferenceProxy>();
            var texture = card != null ? In(card.Target.Target) : OnSlot(slot);
            if (texture == null || !take(texture))
                continue;
            card?.Consume(held[i], grabber);
            return true;
        }
        return false;
    }

    // press on a texture field offers what the presser holds, hand by hand, same as a drop
    // a hand holding on its beam never presses a field, this is for hands that grabbed another way
    public static bool OfferHeldBy(User? actor, IProxyReceiver receiver)
    {
        var root = actor?.Root?.Slot;
        if (root == null)
            return false;
        foreach (var grabber in OwnParts.Components<Grabber>(root))
        {
            // a taken card leaves the hand, copy the list first
            if (grabber.IsHoldingObjects && receiver.TryReceiveProxy(new List<IGrabbable>(grabber.GrabbedObjects), grabber))
                return true;
        }
        return false;
    }

    // card target as a texture, itself, a texture fields value, or one on the slot or just under it since pictures
    // built in parts keep theirs there
    public static IAssetProvider<TextureAsset>? In(IWorldElement? element)
    {
        if (element == null || element.IsDestroyed)
            return null;
        if (element is IAssetProvider<TextureAsset> texture)
            return texture;
        if (element is ISyncRef reference)
            return reference.Target is IAssetProvider<TextureAsset> { IsDestroyed: false } target ? target : null;
        if (element is not Slot slot)
            return null;
        if (OnSlot(slot) is { } own)
            return own;
        foreach (var child in slot.Children)
        {
            if (OnSlot(child) is { } part)
                return part;
        }
        return null;
    }

    private static IAssetProvider<TextureAsset>? OnSlot(Slot slot)
    {
        foreach (var component in slot.Components)
        {
            if (component is IAssetProvider<TextureAsset> texture && !component.IsDestroyed)
                return texture;
        }
        return null;
    }
}
