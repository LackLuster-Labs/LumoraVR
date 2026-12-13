// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;

namespace Lumora.Core.Scripting;

internal static class ScriptHands
{
    // cached per body and validated on read so an update read doesn't walk the avatar
    private static readonly ConditionalWeakTable<UserRoot, HandTool?[]> _found = new();

    public static HandTool? Hand(UserRoot? root, Chirality side)
    {
        var body = root?.Slot;
        if (root == null || body == null || body.IsDestroyed || side is not (Chirality.Left or Chirality.Right))
            return null;
        var cached = _found.GetValue(root, static _ => new HandTool?[2]);
        int index = side == Chirality.Left ? 0 : 1;
        var hand = cached[index];
        if (hand is { IsDestroyed: false } && hand.Side.Value == side && hand.Slot.IsDescendantOf(body))
            return hand;
        hand = null;
        foreach (var candidate in OwnParts.Components<HandTool>(body))
        {
            if (!candidate.IsDestroyed && candidate.Side.Value == side)
            {
                hand = candidate;
                break;
            }
        }
        cached[index] = hand;
        return hand;
    }

    public static HandTool? Hand(ScriptContext ctx, User? user, Chirality side)
    {
        if (!ScriptReads.Visible(ctx, user))
            return null;
        var root = ScriptReads.RootOf(user);
        var hand = Hand(root, side);
        return hand != null && ScriptReads.Visible(ctx, hand) ? hand : null;
    }

    public static HandTool? HandOf(Grabber? grabber)
        => grabber?.Slot?.GetComponentInParents<HandTool>() is { IsDestroyed: false } hand ? hand : null;

    // owners grabber first. a machine that sees a hand before the owners rig arrives builds its own beside it and the
    // hand might hold that one, lovely. grabs name the owners -xlinka
    public static void GrabbersOf(HandTool? hand, List<Grabber> into)
    {
        into.Clear();
        if (hand == null || hand.IsDestroyed)
            return;
        byte owner = hand.ReferenceID.GetUserByte();
        foreach (var child in hand.Slot.Children)
        {
            foreach (var grabber in child.GetComponents<Grabber>())
            {
                if (grabber.IsDestroyed)
                    continue;
                if (grabber.ReferenceID.GetUserByte() == owner)
                    into.Insert(0, grabber);
                else
                    into.Add(grabber);
            }
        }
    }

    // owners first like GrabbersOf, without a list, Tracked Slot reads this every frame
    public static Grabber? GrabberOf(HandTool? hand)
    {
        if (hand == null || hand.IsDestroyed)
            return null;
        byte owner = hand.ReferenceID.GetUserByte();
        Grabber? other = null;
        foreach (var child in hand.Slot.Children)
        {
            foreach (var component in child.Components)
            {
                if (component is not Grabber { IsDestroyed: false } grabber)
                    continue;
                if (grabber.ReferenceID.GetUserByte() == owner)
                    return grabber;
                other ??= grabber;
            }
        }
        return other;
    }

    // reads the replicated link so a remote user's tool reads the same everywhere
    public static ToolItem? ToolOf(HandTool? hand)
        => hand?.ActiveToolItem.Target is { IsDestroyed: false } item ? item : null;

    // own grabbable, else the nearest one up the parents, same as a hand finds one from the collider it touched
    // a search block above the slot is a boundary owned by another rig
    public static IGrabbable? GrabbableAt(Slot? slot)
    {
        for (var current = slot; current != null && !current.IsRemoved; current = current.Parent)
        {
            if (!ReferenceEquals(current, slot) && current.GetComponent<SearchStop>() != null)
                return null;
            foreach (var grabbable in current.GetComponentsImplementing<IGrabbable>())
            {
                if (grabbable is Component { IsDestroyed: false })
                    return grabbable;
            }
        }
        return null;
    }
}
