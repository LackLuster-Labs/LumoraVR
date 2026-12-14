// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;

namespace Lumora.Core.Components.Utility;

// one responder claims the delegate and runs the rest on its slot or the controls slot with the SAME response
// claim rechecked each frame, a destroyed holder, retargeted control or rebound delegate raises no change event
// runs on the authority, non-authority touch is a request via TouchRelay so the ownership gate accepts each write -xlinka
public abstract class TouchResponder : Component
{
    // empty = a control on this slot
    public readonly SyncRef<TouchControl> SourceControl;

    public readonly Sync<TouchResponse> Response;

    protected TouchResponder()
    {
        SourceControl = new SyncRef<TouchControl>(this);
        Response = new Sync<TouchResponse>(this, TouchResponse.Pressed);
    }

    public override void OnAttach()
    {
        base.OnAttach();
        if (SourceControl.Target == null)
            SourceControl.Target = Slot.GetComponent<TouchControl>();
    }

    public override void OnUpdate(float delta)
    {
        // authority only, replicated delegate. clients claiming puts every peer in a permission-denied write loop from hell
        if (World?.IsAuthority != true)
            return;

        var control = SourceControl.Target;
        if (control == null || control.IsDestroyed)
            return;

        var action = control.ResponseSlot(Response.Value);
        if (action == null)
            return;

        var holder = ((ISyncRef)action).RawTarget as TouchResponder;
        if (holder != null && !holder.IsDestroyed
            && holder.SourceControl.Target == control
            && holder.Response.Value == Response.Value)
        {
            return;
        }

        // no usable responder holds the delegate, take it. unless a non-responder holds it, thats a deliberately
        // wired action and stealing it breaks whatever set it
        if (action.Target != null && holder == null)
            return;

        action.Target = OnTouch;
    }

    // bound as the control's action by the claiming responder. a responder only claims the delegate its own Response
    // names, so this firing means that response fired
    [SyncMethod]
    public void OnTouch(TouchControl source, TouchContact contact)
    {
        var actor = contact.User;
        Dispatch(Slot, source, in contact, actor);
        var controlSlot = source?.Slot;
        // a component lives on one slot, so two distinct slots can't yield the same responder twice, no dedupe needed
        if (controlSlot != null && controlSlot != Slot)
            Dispatch(controlSlot, source!, in contact, actor);
    }

    private void Dispatch(Slot? slot, TouchControl? control, in TouchContact contact, User? actor)
    {
        if (slot == null || slot.IsDestroyed || control == null)
            return;

        var response = Response.Value;
        byte controlByte = control.ReferenceID.GetUserByte();
        foreach (var responder in slot.GetComponents<TouchResponder>())
        {
            if (responder.IsDestroyed || !responder.Enabled.Value
                || responder.SourceControl.Target != control
                || responder.Response.Value != response)
            {
                continue;
            }

            // runs as the controls author, another authors responder would inherit that authority. same author or no run -xlinka
            if (responder.ReferenceID.GetUserByte() != controlByte)
                continue;

            responder.Fire(contact, actor);
        }
    }

    // authority only, scoped to the control's author. actor is the user who touched, for responses that care. it is
    // NOT what the writes are gated by
    protected abstract void Fire(TouchContact contact, User? actor);
}
