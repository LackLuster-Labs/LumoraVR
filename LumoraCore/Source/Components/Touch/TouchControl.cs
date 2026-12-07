// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Touch;

// higher priority than a bare grabbable or a grabbable root eats every bloody press -xlinka
public abstract class TouchControl : Component, ITouchTarget, IInteractionTarget
{
    public readonly Sync<bool> AcceptFingertipTouch;

    // leave on or desktop users are locked out
    public readonly Sync<bool> AcceptRemoteTouch;

    public readonly Sync<bool> AcceptOutOfSightTouch;

    // only the host and people who can build here may touch it - xlinka
    [OldName("EditModeOnly")]
    public readonly Sync<bool> BuildersOnly;

    public readonly Sync<TouchUserFilter> UserFilter;

    // priority vs other pointer targets on the same object, above a grabbable by default
    public readonly Sync<int> InteractionPriority;

    // pulse on hover start
    public readonly Sync<TouchHaptics> HoverHaptics;

    // pulse on contact start and end
    public readonly Sync<TouchHaptics> ContactHaptics;

    protected TouchControl()
    {
        AcceptFingertipTouch = new Sync<bool>(this, true);
        AcceptRemoteTouch = new Sync<bool>(this, true);
        AcceptOutOfSightTouch = new Sync<bool>(this, false);
        BuildersOnly = new Sync<bool>(this, false);
        UserFilter = new Sync<TouchUserFilter>(this, TouchUserFilter.Anyone);
        InteractionPriority = new Sync<int>(this, DefaultInteractionPriority);
        HoverHaptics = new Sync<TouchHaptics>(this, TouchHaptics.Light);
        ContactHaptics = new Sync<TouchHaptics>(this, TouchHaptics.Medium);
    }

    // above Grabbable and RayTarget, both default to 0
    public const int DefaultInteractionPriority = 10;

    public bool AcceptsFingertip => AcceptFingertipTouch.Value;

    public bool AcceptsRemote => AcceptRemoteTouch.Value;

    public bool AcceptsOutOfSight => AcceptOutOfSightTouch.Value;

    public int InteractionTargetPriority => InteractionPriority.Value;

    // pointer text while aimed at, slot name unless overridden
    protected virtual string? PointerLabel => Slot?.SlotName.Value;

    public virtual bool CanTouch(TouchProbe probe)
        => probe != null && CanTouch(probe.Owner.Target, probe.Kind);

    // authority runs this for relayed touches, probe on another machine, the only check before the world reacts
    // same check the touchers client ran, not a looser copy -xlinka
    public virtual bool CanTouch(User? user, TouchProbeKind kind)
    {
        if (IsDestroyed || !Enabled.Value)
            return false;

        if (!(kind == TouchProbeKind.Fingertip ? AcceptFingertipTouch.Value : AcceptRemoteTouch.Value))
            return false;

        if (BuildersOnly.Value && !BuilderAccess.Allows(user))
            return false;

        // enforced on the authority only. a joiner lacks the host's role tables, so its result is a guess -xlinka
        if (World?.DataModelPermissions?.AllowsDomain(user, DataModelPermissionDomain.Touch) == false)
            return false;

        return UserFilter.Value.Allows(this, user);
    }

    public virtual InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        bool usable = AcceptRemoteTouch.Value
            && (!BuildersOnly.Value || BuilderAccess.Allows(World?.LocalUser))
            && UserFilter.Value.Allows(this, World?.LocalUser);

        return new InteractionDescription
        {
            Name = PointerLabel,
            Cursor = usable ? LaserCursor.Default : LaserCursor.Disabled,
            ForceActivate = false,
        };
    }

    public virtual SyncDelegate<TouchAction>? ResponseSlot(TouchResponse response) => null;

    // relayed touch, raised on the authority. listeners run in the controls scope, queue work, never act inline ffs -xlinka
    public event Action<TouchControl, TouchResponse, TouchContact>? Responded;

    // raised on the toucher's machine when the touch is sent to the authority
    // phases only, control state like plunger travel belongs to the authority
    public event Action<TouchControl, TouchResponse, TouchContact>? RespondedHere;

    internal void TouchedHere(in TouchContact contact)
    {
        bool pressed = PressesHere(in contact);
        var heard = RespondedHere;
        TouchResponse? response = contact.Contact switch
        {
            TouchPhase.Begin => TouchResponse.Pressed,
            TouchPhase.Stay => TouchResponse.Pressing,
            TouchPhase.End => TouchResponse.Released,
            _ => null,
        };
        if (heard != null && response is { } phase && ResponseSlot(phase) != null && CanTouch(contact.User, contact.Kind))
            heard(this, phase, contact);

        // the authority hears this press as someone elses so a picker or a browser never opens for a guest, they get
        // it here on the toucher's machine. world writing receivers still only run on the authority -xlinka
        if (pressed && ResponseSlot(TouchResponse.Pressed) != null && Slot is { IsDestroyed: false } slot
            && CanTouch(contact.User, contact.Kind))
            new PressEvent(this, contact.User, contact.Point).Send(slot, sameAuthor: true, presserOnly: true);
    }

    // the press edge as the toucher's machine sees its own touch, the contact starting unless the control presses on
    // something else. called for every relayed frame so a control can keep its own state here
    protected virtual bool PressesHere(in TouchContact contact) => contact.Contact == TouchPhase.Begin;

    public virtual bool RunsOnToucher => false;

    void ITouchTarget.OnTouch(in TouchContact contact) => RunTouch(in contact);

    // on the authority runs as the controls author, world built as the world, user built scoped to that user
    // otherwise Social/Event lock stops every authored button, host included. guest touch = host authored writes -xlinka
    internal void RunTouch(in TouchContact contact)
    {
        var permissions = World?.IsAuthority == true ? World.DataModelPermissions : null;
        if (permissions == null)
        {
            OnTouchContact(in contact);
            return;
        }

        // world-injected controls run with toucher authority and still obey the user boundary - xlinka
        if (contact.User is { IsDestroyed: false } toucher && Avatar.WorldInjected.Covers(this))
        {
            using (permissions.EnterControlUse(this, toucher))
                OnTouchContact(in contact);
            return;
        }

        if (ReferenceID.IsAuthorityID)
        {
            // open world needs no scope, the authority already has every right it would grant. only a locked world allocates one
            if (!permissions.SocialLock)
            {
                OnTouchContact(in contact);
                return;
            }

            // authored content scope not a system bypass, control and write target both have to be authority authored -xlinka
            using (permissions.EnterAuthoredContentScope(this))
                OnTouchContact(in contact);
            return;
        }

        // unresolved author who left mid touch gets no scope, not the worlds. fail toward less authority
        var author = TouchUserFilterExtensions.ResolveOwner(this);
        if (author == null)
        {
            OnTouchContact(in contact);
            return;
        }

        using (permissions.EnterActor(author))
            OnTouchContact(in contact);
    }

    // called after the accept and filter gates pass
    protected abstract void OnTouchContact(in TouchContact contact);

    protected void PulseHover(in TouchContact contact)
        => Haptics.Pulse(contact.User, contact.Hand, HoverHaptics.Value);

    protected void PulseContact(in TouchContact contact)
        => Haptics.Pulse(contact.User, contact.Hand, ContactHaptics.Value);

    // a method on a world element becomes a duplicable ref, a closure falls back to the local-only event
    // same as a Helio button, so one handler serves a screen button and a physical one
    protected static void Bind(SyncDelegate<TouchAction> slot, ref TouchAction? localEvent, TouchAction? action)
    {
        if (action == null)
            return;
        if (action.Target is IWorldElement)
            slot.Target = action;
        else
            localEvent += action;
    }

    protected void Run(SyncDelegate<TouchAction> slot, TouchAction? localEvent, in TouchContact contact)
    {
        var boundContact = contact;
        try
        {
            slot.Target?.Invoke(this, boundContact);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Touch control {ParentHierarchyToString()} action threw: {ex}");
        }

        try
        {
            localEvent?.Invoke(this, boundContact);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Touch control {ParentHierarchyToString()} local handler threw: {ex}");
        }

        // same press as a panel button so press receivers on this slot fire. runs inside the author scope
        // so only the authors own receivers fire -xlinka
        if (ReferenceEquals(ResponseSlot(TouchResponse.Pressed), slot))
            new PressEvent(this, boundContact.User, boundContact.Point).Send(Slot, sameAuthor: true);

        var responded = Responded;
        if (responded == null)
            return;

        foreach (TouchResponse response in Enum.GetValues<TouchResponse>())
        {
            if (!ReferenceEquals(ResponseSlot(response), slot))
                continue;
            try
            {
                responded(this, response, boundContact);
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"Touch control {ParentHierarchyToString()} listener threw: {ex}");
            }
            break;
        }
    }
}
