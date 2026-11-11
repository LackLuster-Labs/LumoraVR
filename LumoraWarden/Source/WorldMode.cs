// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Warden;

// picked at host time from the worlds allowed modes and baked into the session, NOT a live toggle
// the lock is enforced host authoritatively at the datamodel gate, no client or host bypasses it
public enum WorldMode
{
    // full editing, spawn build manipulate dev tools inspectors. the default
    Builder,

    Social,

    Event
}

// re-deriving mode != Builder at call sites lets the floor drift -xlinka
public static class WorldModePolicy
{
    public static bool SocialLockFloor(WorldMode mode) => mode switch
    {
        WorldMode.Social => true,
        WorldMode.Event => true,
        _ => false
    };

    public static bool AllowsOwnItems(WorldMode mode) => mode != WorldMode.Event;

    // ceiling on every role including host, applied after config toggles, a toggle restricts, never raises past it
    // a new domain must be added here or the mode stops constraining it ffs -xlinka
    public static bool ModeAllows(WorldMode mode, PermissionDomain domain) => domain switch
    {
        // own items, frozen worlds allow it, events dont
        PermissionDomain.Spawn => AllowsOwnItems(mode),

        // build tools, inspectors, dev gear, Builder only, host included
        PermissionDomain.ToolUse => mode == WorldMode.Builder,

        PermissionDomain.Touch => true,

        // graphs riding on a person run in every mode, only the hosts own switch for a role stops them
        PermissionDomain.Script => true,

        // copying isn't editing, the freeze doesn't reach it. ownership, per-role toggles and the protection marker gate these
        PermissionDomain.SaveCopy => true,
        PermissionDomain.Export => true,

        _ => false
    };

    // same ceiling for the per role switches, a frozen world keeps people on the ground. everything else is the roles call
    public static bool ModeAllowsFeature(WorldMode mode, PermissionFeature feature) => feature switch
    {
        PermissionFeature.Fly or PermissionFeature.Noclip => !SocialLockFloor(mode),
        _ => true
    };
}
