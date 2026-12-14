// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Touch;

// remote touch = request minted in the touchers RefID namespace. gate refuses direct writes to world content
// authority re-checks the gates with the relays owner as toucher and runs the reaction itself, host authored -xlinka
[ComponentCategory("Interaction/Touch")]
public class TouchRelay : Component
{
    public readonly SyncRef<TouchControl> Target;

    // one field so a phase cant turn up without its counter, the authoritys dedupe relies on it. see Pack
    public readonly Sync<int> Signal;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Tip;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Point;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Penetration;

    // the relay belongs to the toucher, a hostile client can spam it as fast as it sends packets
    // an honest probe makes one contact per frame, this is the cap the authority acts on
    internal const int MaxActivationsPerSecond = 120;

    private const int PhaseBits = 7;
    private const int CounterMask = (1 << 24) - 1;

    private int _counter;
    private int _lastSignal;

    private double _windowStart;
    private int _windowCount;
    private bool _loggedFlood;

    // last state the authority sent a control, hovered and pressed
    // outgoing phases are diffed against these, a toucher leaving mid-press is released from them -xlinka
    private TouchControl? _hovered;
    private TouchControl? _held;
    private TouchProbeKind _heldKind;
    private Chirality _heldHand;

    public TouchRelay()
    {
        Target = new SyncRef<TouchControl>(this);
        Signal = new Sync<int>(this, 0);
        Tip = new Sync<float3>(this, float3.Zero);
        Point = new Sync<float3>(this, float3.Zero);
        Penetration = new Sync<float>(this, 0f);
    }

    public override void OnStart()
    {
        base.OnStart();
        // the value already in the field on first sight is old, not an activation. a joiner must not replay a press
        // that was in flight
        _lastSignal = Signal.Value;
        _windowStart = World?.Time.TotalTime ?? 0.0;
    }

    // called on the touchers peer by its probe, only writes this relay since the toucher owns it
    public void Publish(TouchControl control, in TouchContact contact)
    {
        if (control == null || control.IsDestroyed)
            return;

        if (!ReferenceEquals(Target.Target, control))
            Target.Target = control;

        Set(Tip, contact.Tip);
        Set(Point, contact.Point);
        if (Penetration.Value != contact.Penetration)
            Penetration.Value = contact.Penetration;

        _counter = (_counter + 1) & CounterMask;
        Signal.Value = Pack(contact.Hover, contact.Contact, contact.Kind, contact.Hand, _counter);
        control.TouchedHere(in contact);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (World?.IsAuthority != true)
            return;

        int signal = Signal.Value;
        if (signal == _lastSignal)
            return;

        // over the cap the signal waits, not dropped. it's the newest state and gets read when the window reopens
        // dropping it loses an End past the cap and the control stays held for good -xlinka
        if (!TakeActivationSlot())
            return;

        _lastSignal = signal;
        Consume(signal);
    }

    // a toucher leaving or torn down mid-press takes the relay with it and the control stays held forever. release it here -xlinka
    public override void OnDestroy()
    {
        if (World?.IsAuthority == true)
        {
            ReleaseHeld(TouchUserFilterExtensions.ResolveOwner(this));
        }
        else
        {
            _hovered = null;
            _held = null;
        }

        base.OnDestroy();
    }

    private void Consume(int signal)
    {
        // toucher = the user whose allocation byte minted this relay, never a field on it
        // a client can write an owner ref, the byte is host-assigned and a forged relay can't change it -xlinka
        var toucher = TouchUserFilterExtensions.ResolveOwner(this);
        if (toucher == null || toucher.IsDestroyed)
            return;

        var control = Target.Target;
        if (control == null || control.IsDestroyed || control.Slot?.IsActive != true)
        {
            ReleaseHeld(toucher);
            return;
        }

        // a hand sweeping control to control gives the old End and new Begin in the SAME bloody frame, only the last
        // survives in the field
        // release the old one here or it stays pressed for the session -xlinka
        if (_hovered != null && !ReferenceEquals(_hovered, control))
            ReleaseHeld(toucher);

        var kind = KindOf(signal);
        var hand = HandOf(signal);
        var hover = HoverOf(signal);
        var contactPhase = ContactOf(signal);

        // the enforcing check, the toucher's own is only for responsiveness
        // a control going dead mid-press still sends the toucher a release
        if (!control.CanTouch(toucher, kind))
        {
            ReleaseHeld(toucher);
            return;
        }

        _heldKind = kind;
        _heldHand = hand;

        // only the newest value arrives, one per tick, a release plus the hover frame after it show up as just the
        // hover
        // send phases as the diff from the last ones sent not the edge that survived or pads stay touched and
        // plungers pressed, ffs -xlinka
        bool contacting = contactPhase == TouchPhase.Begin || contactPhase == TouchPhase.Stay;
        bool hovering = contacting || hover == TouchPhase.Begin || hover == TouchPhase.Stay;

        // a Begin on whats still held here means let go and touched again in between, the release goes first -xlinka
        if (ReferenceEquals(_hovered, control) && hover == TouchPhase.Begin)
        {
            ReleaseHeld(toucher);
        }
        else if (ReferenceEquals(_held, control) && contactPhase == TouchPhase.Begin)
        {
            _held = null;
            control.RunTouch(new TouchContact(
                TouchPhase.Stay, TouchPhase.End, Point.Value, Tip.Value, 0f, kind, hand, toucher));
        }

        if (control.IsDestroyed)
            return;

        var hoverPhase = Phase(ReferenceEquals(_hovered, control), hovering);
        var touchPhase = Phase(ReferenceEquals(_held, control), contacting);
        _hovered = hovering ? control : null;
        _held = contacting ? control : null;
        if (hoverPhase == TouchPhase.None && touchPhase == TouchPhase.None)
            return;

        control.RunTouch(new TouchContact(
            hoverPhase, touchPhase, Point.Value, Tip.Value, Penetration.Value, kind, hand, toucher));
    }

    private static TouchPhase Phase(bool was, bool now)
        => now ? (was ? TouchPhase.Stay : TouchPhase.Begin) : (was ? TouchPhase.End : TouchPhase.None);

    private void ReleaseHeld(User? toucher)
    {
        var hovered = _hovered ?? _held;
        bool held = _held != null;
        _hovered = null;
        _held = null;
        if (hovered == null || hovered.IsDestroyed)
            return;

        hovered.RunTouch(new TouchContact(
            TouchPhase.End, held ? TouchPhase.End : TouchPhase.None, Point.Value, Tip.Value, 0f, _heldKind, _heldHand, toucher));
    }

    private bool TakeActivationSlot()
    {
        double now = World?.Time.TotalTime ?? 0.0;
        if (now - _windowStart >= 1.0)
        {
            _windowStart = now;
            _windowCount = 0;
        }

        if (_windowCount >= MaxActivationsPerSecond)
        {
            if (!_loggedFlood)
            {
                _loggedFlood = true;
                LumoraLogger.Warn(
                    $"Touch relay {ParentHierarchyToString()} is activating faster than {MaxActivationsPerSecond}/s - capping it.");
            }
            return false;
        }

        _windowCount++;
        return true;
    }

    private void Set(Sync<float3> field, in float3 value)
    {
        if (!field.Value.Equals(value))
            field.Value = value;
    }

    // Layout, low bits up: hover phase (2), contact phase (2), probe kind (1), hand (2), counter.
    public static int Pack(TouchPhase hover, TouchPhase contact, TouchProbeKind kind, Chirality hand, int counter)
        => ((int)hover & 3)
           | (((int)contact & 3) << 2)
           | ((kind == TouchProbeKind.Remote ? 1 : 0) << 4)
           | (((int)hand & 3) << 5)
           | ((counter & CounterMask) << PhaseBits);

    public static TouchPhase HoverOf(int signal) => (TouchPhase)(signal & 3);

    public static TouchPhase ContactOf(int signal) => (TouchPhase)((signal >> 2) & 3);

    public static TouchProbeKind KindOf(int signal)
        => ((signal >> 4) & 1) != 0 ? TouchProbeKind.Remote : TouchProbeKind.Fingertip;

    public static Chirality HandOf(int signal) => (Chirality)((signal >> 5) & 3);
}
