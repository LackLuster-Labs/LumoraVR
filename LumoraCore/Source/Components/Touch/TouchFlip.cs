// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Touch;

[ComponentCategory("Interaction/Touch")]
public class TouchFlip : TouchControl
{
    public readonly Sync<bool> State;

    public readonly Sync<TouchFlipTrigger> Trigger;

    public readonly Sync<bool> IsHovering;

    // every flip, either direction
    public readonly SyncDelegate<TouchAction> Toggled;

    public readonly SyncDelegate<TouchAction> TurnedOn;

    public readonly SyncDelegate<TouchAction> TurnedOff;

    private TouchAction? _localToggled;
    private TouchAction? _localTurnedOn;
    private TouchAction? _localTurnedOff;

    public TouchFlip()
    {
        State = new Sync<bool>(this, false);
        Trigger = new Sync<TouchFlipTrigger>(this, TouchFlipTrigger.OnBegin);
        IsHovering = new Sync<bool>(this, false);
        Toggled = new SyncDelegate<TouchAction>(this);
        TurnedOn = new SyncDelegate<TouchAction>(this);
        TurnedOff = new SyncDelegate<TouchAction>(this);
    }

    // a component method replicates, a closure stays local
    public void SetToggledAction(TouchAction? action) => Bind(Toggled, ref _localToggled, action);

    public void SetTurnedOnAction(TouchAction? action) => Bind(TurnedOn, ref _localTurnedOn, action);

    public void SetTurnedOffAction(TouchAction? action) => Bind(TurnedOff, ref _localTurnedOff, action);

    public override SyncDelegate<TouchAction>? ResponseSlot(TouchResponse response) => response switch
    {
        TouchResponse.Pressed => Toggled,
        TouchResponse.TurnedOn => TurnedOn,
        TouchResponse.TurnedOff => TurnedOff,
        _ => null,
    };

    protected override bool PressesHere(in TouchContact contact)
        => contact.Contact == (Trigger.Value == TouchFlipTrigger.OnBegin ? TouchPhase.Begin : TouchPhase.End);

    protected override void OnTouchContact(in TouchContact contact)
    {
        if (contact.Hover == TouchPhase.Begin)
        {
            IsHovering.Value = true;
            PulseHover(in contact);
        }
        else if (contact.Hover == TouchPhase.End)
        {
            IsHovering.Value = false;
        }

        var wanted = Trigger.Value == TouchFlipTrigger.OnBegin ? TouchPhase.Begin : TouchPhase.End;
        if (contact.Contact != wanted)
            return;

        bool next = !State.Value;
        State.Value = next;
        PulseContact(in contact);

        Run(Toggled, _localToggled, in contact);
        Run(next ? TurnedOn : TurnedOff, next ? _localTurnedOn : _localTurnedOff, in contact);
    }
}
