// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Warden;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public class Button : PointerElement
{
    // stored as target + method name so it survives Slot.Duplicate and the clone calls the clones handler
    // closures use Clicked
    public readonly SyncDelegate<Action<Button, UIInteractionContext>> PressAction;

    // press clears the pressers text field focus
    // off by default, in-world keyboard keys are buttons and have to keep the field
    [OldName("ClearFocusOnPress")]
    public readonly Sync<bool> UnfocusOnPress;

    public readonly Sync<bool> ActOnRelease;

    // hold controls like keyboard keys, press lasts until trigger release not when easing off the deep-click threshold
    public readonly Sync<bool> KeepPressUntilRelease = new();

    public event Action<Button, UIInteractionContext>? Clicked;

    public Button()
    {
        PressAction = new SyncDelegate<Action<Button, UIInteractionContext>>(this);
        UnfocusOnPress = new Sync<bool>(this, false);
        ActOnRelease = new Sync<bool>(this, false);
    }

    protected override bool ActsOnPress => !ActOnRelease.Value && !InReleaseList();
    protected override bool IsClickControl => !KeepPressUntilRelease.Value;

    // a method on a component is stored as a duplicable reference, a closure falls back to the local-only Clicked event
    public void SetAction(Action<Button, UIInteractionContext>? action)
    {
        if (action == null)
            return;
        if (action.Target is IWorldElement)
            PressAction.Target = action;
        else
            Clicked += action;
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var image = Slot.GetComponent<Image>();
        if (image != null)
        {
            ApplyBackground(image.Tint);
        }
    }

    public StateTint ApplyBackground(IField<color> tint)
    {
        return AddStateTint(tint, tint.Value);
    }

    // inside a scroll list a real drag goes to the list. the press already acted when it landed and won't act again,
    // an act-on-release button never acts once the list has the drag
    public override bool PassDragToParent(in float2 dragDelta)
        => System.Math.Abs(dragDelta.x) > DragPassThreshold || System.Math.Abs(dragDelta.y) > DragPassThreshold;

    // focus and press are both local so the presser is the typist
    // a field on this buttons own slot is the press target, not another field
    protected override void OnPress(in UIInteractionContext context)
    {
        // the field let go of isnt this buttons, what it commits runs as the presser alone
        if (UnfocusOnPress.Value && TextInput.Focused is { IsDestroyed: false } typing && !ReferenceEquals(typing.Slot, Slot))
        {
            using (PermissionEngine.PauseControlUse())
                typing.Unfocus();
        }
    }

    protected override void OnSubmit(in UIInteractionContext context)
    {
        Clicked?.Invoke(this, context);
        // a button a user made and wears runs on the wearer's machine, so the press gets sent there. the world's own
        // graphs listening to it still get it here
        if (WornPress.GoesElsewhere(this, context.Actor))
        {
            WornPress.Send(this, WornPress.Submit, context.WorldPoint);
            if (Slot is { IsDestroyed: false } slot && slot.World is { ScriptsIfAny: { } scripts })
            {
                using (PermissionEngine.PauseControlUse())
                    scripts.Groups.Pressed(slot, context.Actor, context.WorldPoint);
            }
            return;
        }
        if (PressAction.Target is { } action)
        {
            using (ForeignActionScope(this, action.Target))
                action.Invoke(this, context);
        }
        Broadcast(in context);
    }

    // another user's press relayed to the wearer's machine. what the wearer made on it runs as the wearer with the
    // presser as who pressed, nothing else on it runs
    internal void RunWornPress(User presser, in float3 point)
    {
        var slot = Slot;
        var world = World;
        if (slot == null || slot.IsDestroyed || world == null || !CanInteract)
            return;
        var context = new UIInteractionContext(slot.GetComponentInParents<Canvas>()!, UIInteractionSource.Unknown, -1, default,
            point, point, float3.Zero, 0f, presser);
        using var use = world.DataModelPermissions?.EnterControlUse(this, world.LocalUser, presser) ?? default;
        try
        {
            if (PressAction.Target is { } action && PressEvent.SameMaker(this, action.Target as IWorldElement))
                action.Invoke(this, context);
            Deliver(in context, worn: true);
        }
        catch (UnauthorizedAccessException ex)
        {
            Lumora.Core.Logging.Logger.Warn($"Button '{slot.Name.Value}': a relayed press was refused: {ex.Message}");
        }
    }

    private void Broadcast(in UIInteractionContext context) => Deliver(in context, worn: false);

    // anything this buttons maker didnt put on it, like a receiver or a script, runs as the presser alone or not at
    // all for a relayed press
    private void Deliver(in UIInteractionContext context, bool worn)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;

        foreach (var component in slot.GetComponents<Lumora.Core.Component>())
        {
            if (component is not IButtonPressReceiver receiver || component.IsDestroyed || !component.Enabled.Value)
                continue;
            if (worn && !PressEvent.SameMaker(this, component))
                continue;
            try
            {
                using (worn ? default : ForeignActionScope(this, component))
                    receiver.OnButtonPressed(this, in context);
            }
            catch (System.Exception ex)
            {
                // one bad handler must not eat the press for the others
                Lumora.Core.Logging.Logger.Error($"Button: a press receiver threw: {ex.Message}");
            }
        }

        if (slot.World is { ScriptsIfAny: { } scripts } world && CanInteract
            && world.DataModelPermissions?.AllowsDomain(context.Actor ?? world.LocalUser, DataModelPermissionDomain.Touch) != false)
        {
            using (PermissionEngine.PauseControlUse())
            {
                if (worn)
                    scripts.Groups.PressedWorn(slot, context.Actor ?? world.LocalUser, context.WorldPoint);
                else
                    scripts.Groups.Pressed(slot, context.Actor ?? world.LocalUser, context.WorldPoint);
            }
        }

        if (!IsDestroyed && !slot.IsDestroyed)
            new PressEvent(this, context.Actor, context.WorldPoint).Send(slot, sameAuthor: worn);
    }
}
