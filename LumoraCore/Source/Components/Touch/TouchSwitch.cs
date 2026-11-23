// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Touch;

[ComponentCategory("Interaction/Touch")]
public class TouchSwitch : TouchControl
{
    public readonly Sync<bool> IsPressed;

    public readonly Sync<bool> IsHovering;

    // driven as the caption, also used as the pointer label
    public readonly SyncRef<IField<string>> Label;

    public readonly SyncDelegate<TouchAction> Pressed;

    // every frame while held
    public readonly SyncDelegate<TouchAction> Pressing;

    public readonly SyncDelegate<TouchAction> Released;

    private TouchAction? _localPressed;
    private TouchAction? _localPressing;
    private TouchAction? _localReleased;

    public TouchSwitch()
    {
        IsPressed = new Sync<bool>(this, false);
        IsHovering = new Sync<bool>(this, false);
        Label = new SyncRef<IField<string>>(this);
        Pressed = new SyncDelegate<TouchAction>(this);
        Pressing = new SyncDelegate<TouchAction>(this);
        Released = new SyncDelegate<TouchAction>(this);
    }

    public string? LabelText
    {
        get => Label.Target?.Value;
        set
        {
            if (Label.Target != null)
                Label.Target.Value = value!;
        }
    }

    protected override string? PointerLabel => LabelText ?? base.PointerLabel;

    // a component method replicates, a closure stays local
    public void SetPressedAction(TouchAction? action) => Bind(Pressed, ref _localPressed, action);

    public void SetPressingAction(TouchAction? action) => Bind(Pressing, ref _localPressing, action);

    public void SetReleasedAction(TouchAction? action) => Bind(Released, ref _localReleased, action);

    public override SyncDelegate<TouchAction>? ResponseSlot(TouchResponse response) => response switch
    {
        TouchResponse.Pressed => Pressed,
        TouchResponse.Pressing => Pressing,
        TouchResponse.Released => Released,
        _ => null,
    };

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

        switch (contact.Contact)
        {
            case TouchPhase.Begin:
                IsPressed.Value = true;
                PulseContact(in contact);
                Run(Pressed, _localPressed, in contact);
                break;

            case TouchPhase.Stay:
                // a hand sweeping in from the next control arrives mid-contact, so a Stay with no Begin counts as the press -xlinka
                if (!IsPressed.Value)
                {
                    IsPressed.Value = true;
                    PulseContact(in contact);
                    Run(Pressed, _localPressed, in contact);
                }
                else
                {
                    Run(Pressing, _localPressing, in contact);
                }
                break;

            case TouchPhase.End:
                if (IsPressed.Value)
                {
                    IsPressed.Value = false;
                    PulseContact(in contact);
                    Run(Released, _localReleased, in contact);
                }
                break;
        }
    }
}
