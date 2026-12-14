// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// edges run only on the grabbing peer. handler writes replicate, get refused like any edit
// binding frozen while held, mid-carry a re-walk finds the hand rigs grabbable, release hits the wrong fucking object
// held check reads the REPLICATED holder ref, remotes match. failed walk polls, attach fires no event -xlinka
public abstract class GrabEventBehaviour : Component
{
    private const float RebindInterval = 0.5f;

    private Grabbable? _carrier;
    private bool _hooked;
    private bool _heldLocally;
    private float _rebindTimer;

    public Grabbable? Carrier => _carrier;

    // true between grab and release edges on this machine only
    public bool IsHeldLocally => _heldLocally;

    // from the replicated holder ref
    public bool IsCarried => _carrier != null && !_carrier.IsDestroyed && _carrier.IsGrabbed;

    public override void OnStart()
    {
        base.OnStart();
        BindCarrier(0f);
    }

    public sealed override void OnUpdate(float delta)
    {
        BindCarrier(delta);
        OnBehaviourUpdate(delta);
    }

    public override void OnDestroy()
    {
        UnhookCarrier();
        base.OnDestroy();
    }

    // runs after the carrier binding refresh
    protected virtual void OnBehaviourUpdate(float delta) { }

    protected virtual void OnGrabbed(Grabbable carrier) { }

    // local user's hand let go or had it taken
    protected virtual void OnReleased(Grabbable carrier) { }

    private void BindCarrier(float delta)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;

        if (_carrier != null && !_carrier.IsDestroyed)
        {
            if (_carrier.IsGrabbed || _heldLocally)
                return;
            var carrierSlot = _carrier.Slot;
            if (carrierSlot != null && !carrierSlot.IsDestroyed
                && (ReferenceEquals(carrierSlot, slot) || slot.IsDescendantOf(carrierSlot)))
                return;
        }

        _rebindTimer -= delta;
        if (_carrier == null && _rebindTimer > 0f)
            return;
        _rebindTimer = RebindInterval;

        UnhookCarrier();
        var found = OwnParts.Above<Grabbable>(slot);
        if (found == null || found.IsDestroyed)
            return;

        _carrier = found;
        found.OnLocalGrabbed += HandleGrabbed;
        found.OnLocalReleased += HandleReleased;
        _hooked = true;
    }

    private void UnhookCarrier()
    {
        if (_hooked && _carrier != null)
        {
            _carrier.OnLocalGrabbed -= HandleGrabbed;
            _carrier.OnLocalReleased -= HandleReleased;
        }
        _hooked = false;
        _heldLocally = false;
        _carrier = null;
    }

    private void HandleGrabbed(IGrabbable grabbable)
    {
        if (IsDestroyed || !Enabled.Value || grabbable is not Grabbable carrier)
            return;
        _heldLocally = true;
        Run(carrier, released: false);
    }

    private void HandleReleased(IGrabbable grabbable)
    {
        if (grabbable is not Grabbable carrier)
            return;
        // cleared even when off, a behaviour disabled mid-carry would stay stuck held and never rebind
        bool wasHeld = _heldLocally;
        _heldLocally = false;
        if (IsDestroyed || !Enabled.Value || !wasHeld)
            return;
        Run(carrier, released: true);
    }

    // a throwing handler must not kill the rest of the release, the grabbable raises this edge to each listener in
    // turn and the later ones would get skipped silently
    private void Run(Grabbable carrier, bool released)
    {
        try
        {
            if (released)
                OnReleased(carrier);
            else
                OnGrabbed(carrier);
        }
        catch (System.Exception ex)
        {
            Logging.Logger.Error(
                $"{GetType().Name} on {ParentHierarchyToString()} threw on {(released ? "release" : "grab")}: {ex}");
        }
    }
}
