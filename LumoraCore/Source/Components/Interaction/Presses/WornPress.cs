// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// relay presses on owned worn controls to the wearer because only that machine may write the worn content - xlinka
public static class WornPress
{
    public const int Submit = 0;
    public const int Begin = 1;
    public const int Stay = 2;
    public const int End = 3;

    // the user who wears this control and made it, the slot it stands on included, else null
    public static User? WearerOf(IWorldElement? control)
    {
        var slot = SlotOf(control);
        if (control == null || slot == null || slot.IsDestroyed || slot.ActiveUser is not { IsDestroyed: false } wearer)
            return null;
        return wearer.HoldsByte(control.ReferenceID.GetUserByte()) && wearer.HoldsByte(slot.ReferenceID.GetUserByte()) ? wearer : null;
    }

    public static bool GoesElsewhere(IWorldElement? control, User? presser)
        => presser != null && ReferenceEquals(presser, control?.World?.LocalUser) && WearerOf(control) is { } wearer
           && !ReferenceEquals(wearer, presser);

    // queued so it runs outside the control's own scope and only writes the presser's relay
    public static void Send(IWorldElement control, int phase, float3 point, float3 tip = default,
        Chirality hand = Chirality.None, TouchProbeKind kind = TouchProbeKind.Remote)
    {
        var world = control.World;
        var slot = SlotOf(control);
        if (world == null || slot == null)
            return;
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed && !slot.IsDestroyed)
                WornPressRelay.Of(world)?.Publish(slot, phase, point, tip, hand, kind);
        });
    }

    public static int PhaseOf(TouchResponse response) => response switch
    {
        TouchResponse.Pressed => Begin,
        TouchResponse.Pressing => Stay,
        TouchResponse.Released => End,
        _ => -1,
    };

    private static Slot? SlotOf(IWorldElement? element) => element switch
    {
        Slot slot => slot,
        Component component => component.Slot,
        _ => null,
    };
}
