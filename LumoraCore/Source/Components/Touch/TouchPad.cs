// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Components.Touch;

[ComponentCategory("Interaction/Touch")]
public class TouchPad : TouchControl
{
    public readonly Sync<bool> Hovering;

    public readonly Sync<bool> Touching;

    // metres the tip is past the surface, 0 when nothing touches
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ContactDepth;

    public readonly SyncDelegate<TouchAction> Touched;

    // every frame while contact continues
    public readonly SyncDelegate<TouchAction> Held;

    public readonly SyncDelegate<TouchAction> Released;

    private TouchAction? _localTouched;
    private TouchAction? _localHeld;
    private TouchAction? _localReleased;

    public TouchPad()
    {
        Hovering = new Sync<bool>(this, false);
        Touching = new Sync<bool>(this, false);
        ContactDepth = new Sync<float>(this, 0f);
        Touched = new SyncDelegate<TouchAction>(this);
        Held = new SyncDelegate<TouchAction>(this);
        Released = new SyncDelegate<TouchAction>(this);
    }

    public event Action<TouchPad, TouchContact>? HoverEntered;

    public event Action<TouchPad, TouchContact>? HoverExited;

    public event Action<TouchPad, TouchContact>? TouchBegan;

    public event Action<TouchPad, TouchContact>? TouchStayed;

    public event Action<TouchPad, TouchContact>? TouchEnded;

    // events above are C# handlers on the touching peer, die with the session. bound actions survive duplicate and
    // save, so a pad from an inventory still works. a component method replicates, a closure stays local
    public void SetTouchedAction(TouchAction? action) => Bind(Touched, ref _localTouched, action);

    public void SetHeldAction(TouchAction? action) => Bind(Held, ref _localHeld, action);

    public void SetReleasedAction(TouchAction? action) => Bind(Released, ref _localReleased, action);

    public override SyncDelegate<TouchAction>? ResponseSlot(TouchResponse response) => response switch
    {
        TouchResponse.Pressed => Touched,
        TouchResponse.Pressing => Held,
        TouchResponse.Released => Released,
        _ => null,
    };

    protected override void OnTouchContact(in TouchContact contact)
    {
        switch (contact.Hover)
        {
            case TouchPhase.Begin:
                Hovering.Value = true;
                PulseHover(in contact);
                HoverEntered?.Invoke(this, contact);
                break;

            case TouchPhase.End:
                Hovering.Value = false;
                HoverExited?.Invoke(this, contact);
                break;
        }

        switch (contact.Contact)
        {
            case TouchPhase.Begin:
                Touching.Value = true;
                ContactDepth.Value = contact.Penetration;
                PulseContact(in contact);
                TouchBegan?.Invoke(this, contact);
                Run(Touched, _localTouched, in contact);
                break;

            case TouchPhase.Stay:
                Touching.Value = true;
                ContactDepth.Value = contact.Penetration;
                TouchStayed?.Invoke(this, contact);
                Run(Held, _localHeld, in contact);
                break;

            case TouchPhase.End:
                Touching.Value = false;
                ContactDepth.Value = 0f;
                PulseContact(in contact);
                TouchEnded?.Invoke(this, contact);
                Run(Released, _localReleased, in contact);
                break;
        }
    }
}
