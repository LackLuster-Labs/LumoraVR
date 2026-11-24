// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class LocomotionAnimationSuppressor : UserRootComponent
{
    // covers the arm simulation and the head bob
    public readonly Sync<bool> SuppressHandMotion;

    public readonly Sync<bool> SuppressFeet;

    public LocomotionAnimationSuppressor()
    {
        SuppressHandMotion = new Sync<bool>(this, true);
        SuppressFeet = new Sync<bool>(this, false);
    }

    public static bool IsSuppressed(Slot? slot, out bool feet)
    {
        feet = false;
        var root = slot?.ActiveUserRoot;
        if (root == null || root.IsDestroyed)
            return false;

        feet = root.GetRegisteredComponent<LocomotionAnimationSuppressor>(static s => s.IsOn && s.SuppressFeet.Value) != null;
        return root.GetRegisteredComponent<LocomotionAnimationSuppressor>(static s => s.IsOn && s.SuppressHandMotion.Value) != null;
    }

    private bool IsOn => !IsDestroyed && Enabled.Value && Slot?.IsActive == true;
}
