// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

public readonly struct PressEvent
{
    public readonly Component Source;
    public readonly User? Actor;
    public readonly float3 Point;

    public PressEvent(Component source, User? actor, in float3 point)
    {
        Source = source;
        Actor = actor;
        Point = point;
    }

    public static bool SameMaker(IWorldElement? control, IWorldElement? part)
        => control != null && part != null && part.ReferenceID.GetUserByte() == control.ReferenceID.GetUserByte();

    // sameAuthor skips receivers from other authors, running one in this scope would lend out the authors rights
    // without it they run as the presser alone, outside what the control in use is allowed
    // presserOnly is the toucher's own copy of a physical press, it only reaches RunsOnPresser receivers -xlinka
    public void Send(Slot? slot, bool sameAuthor = false, bool presserOnly = false)
    {
        if (slot == null || slot.IsDestroyed || Source == null)
            return;
        var here = slot.World?.LocalUser;
        // the receivers as they were at the press. one that destroys its own slot or adds a component here changes
        // the live list and the next step of the loop throws, so the rest never ran -xlinka
        List<Component>? receivers = null;
        foreach (var component in slot.GetComponents<Component>())
        {
            if (component is IPressReceiver)
                (receivers ??= new List<Component>(2)).Add(component);
        }
        if (receivers == null)
            return;
        foreach (var component in receivers)
        {
            if (component is not IPressReceiver receiver || component.IsDestroyed || !component.Enabled.Value)
                continue;
            // somebody elses press never runs a presser only receiver here, their machine gets it
            if (receiver.RunsOnPresser ? Actor != null && !ReferenceEquals(Actor, here) : presserOnly)
                continue;
            bool sameMaker = SameMaker(Source, component);
            if (sameAuthor && !sameMaker)
                continue;
            try
            {
                using (sameMaker ? default : Lumora.Warden.PermissionEngine.PauseControlUse())
                    receiver.OnPressed(in this);
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"Press receiver {component.GetType().Name} on '{slot.Name.Value}' threw: {ex.Message}");
            }
        }
    }
}
