// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;

namespace Lumora.Core.Components;

[ComponentCategory("Hidden")]
public sealed class NoticeTouch : TouchControl
{
    private readonly HashSet<TouchProbe> _over = new();

    internal string? Label;

    public bool Hovered => _over.Count > 0;

    public bool Pressed { get; private set; }

    public override bool RunsOnToucher => true;

    protected override string? PointerLabel => Label;

    public override bool CanTouch(User? user, TouchProbeKind kind)
        => !IsDestroyed && Enabled.Value && user != null && ReferenceEquals(user, World?.LocalUser)
           && (kind == TouchProbeKind.Fingertip ? AcceptFingertipTouch.Value : AcceptRemoteTouch.Value);

    protected override void OnTouchContact(in TouchContact contact)
    {
        var probe = contact.Probe;
        if (contact.Hover == TouchPhase.Begin && probe != null && _over.Add(probe))
            PulseHover(in contact);
        if (contact.Contact == TouchPhase.Begin && !Pressed && Fresh(in contact))
        {
            Pressed = true;
            PulseContact(in contact);
        }
        if (contact.Hover == TouchPhase.End && probe != null)
            _over.Remove(probe);
    }

    private static bool Fresh(in TouchContact contact)
    {
        // a held trigger crossing the card must not click it - xlinka
        if (contact.Hover != TouchPhase.Begin)
            return true;
        if (contact.Kind == TouchProbeKind.Fingertip)
            return false;
        var actions = Engine.Current?.InputInterface?.Actions;
        if (actions == null || !actions.HasEvaluated)
            return false;
        var side = contact.Hand == Chirality.Left ? Chirality.Left : Chirality.Right;
        return actions.Interaction(side).Primary.Pressed;
    }

    public override void OnDestroy()
    {
        _over.Clear();
        base.OnDestroy();
    }
}
