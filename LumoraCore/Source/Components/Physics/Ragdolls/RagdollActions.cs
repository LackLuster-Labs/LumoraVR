// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Security;

namespace Lumora.Core.Components;

// one undo step each, used by the inspector and the ring menu
internal static class RagdollActions
{
    // an imported model has a wrapper slot or two above its rig, any deeper and its part of something bigger
    private const int DeepestModel = 3;

    private static bool MayChange(Slot? model, bool tell)
        => model is { IsDestroyed: false, World.AllowsWorldEditing: true } && !ImmutableComponent.IsProtected(model)
           && !(tell ? ItemSeals.RefusesHere(model, SealRule.Inspect) : ItemSeals.Refuses(model, SealRule.Inspect, out _));

    public static void Make(HumanoidRig rig)
    {
        if (rig.IsDestroyed || RagdollBuilder.Of(rig.Slot) != null || !MayChange(rig.Slot, tell: true))
            return;
        var world = rig.World!;
        if (RagdollBuilder.Refusal(rig) is { } why)
        {
            ToolNotice.Say(world, RagdollLocale.Title.Resolve(), why.Resolve());
            return;
        }
        Guarded(world, undo =>
        {
            if (RagdollBuilder.Make(rig) is { } made)
                undo?.Record(SlotExistenceUndoBatch.Created(world, new[] { made.Slot }, UndoLocale.MakeRagdoll));
        });
    }

    public static void Switch(Ragdoll doll)
    {
        if (doll.IsDestroyed || !MayChange(doll.Model.Target ?? doll.Slot, tell: true))
            return;
        Guarded(doll.World!, undo =>
        {
            bool was = doll.Limp.Value;
            doll.Limp.Value = !was;
            undo?.Record(new FieldEditUndoBatch(doll.Limp, was, !was, was ? RagdollLocale.GetUp : RagdollLocale.Fall, mergeable: false));
        });
    }

    public static void Remove(Ragdoll doll)
    {
        if (doll.IsDestroyed || !MayChange(doll.Model.Target ?? doll.Slot, tell: true))
            return;
        Guarded(doll.World!, undo =>
        {
            if (SlotExistenceUndoBatch.Destroy(doll.World, new[] { doll.Slot }, UndoLocale.RemoveRagdoll) is { } gone)
                undo?.Record(gone);
        });
    }

    private static void Guarded(World world, Action<UndoManager?> act)
    {
        try
        {
            act(OwnParts.Component<UndoManager>(world.LocalUser?.Root?.Slot));
        }
        catch (UnauthorizedAccessException)
        {
            ToolNotice.Say(world, RagdollLocale.Title.Resolve(), RagdollLocale.Refused.Resolve());
        }
    }

    // entry for a held or selected model, null for anything that cant be a ragdoll. hand = the grabber
    // holding it, the model falls out of it
    public static ContextMenuItem? Entry(Slot? thing, Grabber? hand)
    {
        if (thing == null || thing.IsDestroyed || thing.IsRootSlot)
            return null;
        var doll = Ragdoll.OfPart(thing);
        var rig = doll == null ? RigOf(thing) : null;
        doll ??= RagdollBuilder.Of(rig?.Slot);
        var model = doll?.Model.Target ?? rig?.Slot;
        if (model == null || !MayChange(model, tell: false))
            return null;
        if (doll != null)
        {
            if (doll.IsWorn)
                return null;
            bool lies = doll.Limp.Value;
            return new ContextMenuItem
            {
                Label = (lies ? RagdollLocale.GetUp : RagdollLocale.Fall).Resolve(),
                Hint = (lies ? RingHints.GetUp : RingHints.GoLimp).Resolve(),
                IconPath = "pose",
                Colour = RingColour.Ragdoll,
                FillColor = Fill,
                OnPressed = _ =>
                {
                    if (!lies)
                        LetFall(thing, hand);
                    Switch(doll);
                },
            };
        }
        var why = RagdollBuilder.Refusal(rig);
        // no entry for a worn or non humanoid model. a body in the way can be removed, so that refusal still gets shown
        if (why != null && why.Value.Key != RagdollLocale.HasBody.Key)
            return null;
        return new ContextMenuItem
        {
            Label = RagdollLocale.Make.Resolve(),
            IconPath = "pose",
            Colour = RingColour.Ragdoll,
            Detail = why?.Resolve(),
            Hint = RagdollLocale.MakeDetail.Resolve(),
            IsEnabled = why == null,
            FillColor = Fill,
            OnPressed = _ => Make(rig!),
        };
    }

    private static readonly float[] Fill = { 0.16f, 0.22f, 0.30f, 0.92f };

    private static void LetFall(Slot thing, Grabber? hand)
    {
        if (hand is not { IsDestroyed: false })
            return;
        foreach (var held in new System.Collections.Generic.List<IGrabbable>(hand.GrabbedObjects))
        {
            if (held is Component component && ReferenceEquals(component.Slot, thing))
                hand.Release(held);
        }
    }

    private static HumanoidRig? RigOf(Slot thing)
    {
        for (var slot = thing; slot != null && !slot.IsRootSlot && slot.GetComponent<UserRoot>() == null; slot = slot.Parent)
        {
            if (slot.GetComponent<HumanoidRig>() is { IsDestroyed: false } over)
                return over;
        }
        HumanoidRig? found = null;
        return Inside(thing, DeepestModel, ref found) ? found : null;
    }

    private static bool Inside(Slot slot, int deeper, ref HumanoidRig? found)
    {
        if (slot.GetComponent<HumanoidRig>() is { IsDestroyed: false } rig)
        {
            if (found != null)
                return false;
            found = rig;
            return true;
        }
        if (deeper == 0)
            return true;
        foreach (var child in slot.Children)
        {
            if (!Inside(child, deeper - 1, ref found))
                return false;
        }
        return true;
    }
}
