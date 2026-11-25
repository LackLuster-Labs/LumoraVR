// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

public class LocomotionPermissions
{
    private readonly World? _world;

    public LocomotionPermissions(World? world)
    {
        _world = world;
    }

    public bool CanUseLocomotion(LocomotionModule module)
    {
        if (module == null)
            return false;

        if (module is NullLocomotionModule)
            return true;

        // free-fly escapes the bounded world, so it's denied in host-locked worlds (Social/Event). ground locomotion
        // is allowed everywhere
        if (IsFreeFly(module) && IsWorldLocked())
            return false;

        // then the movers role. read on the movers own machine like the mode lock, the host owns the switch
        return FeatureOf(module) is not { } feature
            || _world?.DataModelPermissions?.AllowsFeature(MoverOf(module), feature) != false;
    }

    // a fly the world installed is the worlds choice, no role switch covers it
    private static DataModelPermissionFeature? FeatureOf(LocomotionModule module) => module switch
    {
        NoclipLocomotion => DataModelPermissionFeature.Noclip,
        PhysicalLocomotion { Fly.Value: true, IsInstalled: false } => DataModelPermissionFeature.Fly,
        PhysicalLocomotion { Fly.Value: true } => null,
        PhysicalLocomotion => DataModelPermissionFeature.Walk,
        BlinkLocomotion => DataModelPermissionFeature.Teleport,
        WorldGrabLocomotion => DataModelPermissionFeature.GrabWorld,
        _ => null,
    };

    private User? MoverOf(LocomotionModule module) => module.Slot?.ActiveUser ?? _world?.LocalUser;

    // always true, ground locomotion is never gated
    public bool CanUseAnyLocomotion() => true;

    // free-flight moves the rig with no ground or collision limits, so a user can leave the playable space
    // gated by base type so new fly modes inherit it. the user's own fly stops at walls but clears the top of any
    // wall, so it's gated too
    // a fly the world installed is the world's choice
    private static bool IsFreeFly(LocomotionModule module)
        => module is NoclipLocomotion || module is PhysicalLocomotion { Fly.Value: true, IsInstalled: false };

    // read the floor from the permission policy, re-deriving it here drifts from what the gate enforces
    // mode is baked by the host at host time, can't change live
    private bool IsWorldLocked()
    {
        var world = _world;
        if (world == null)
            return false;
        return Lumora.Warden.WorldModePolicy.SocialLockFloor(world.Mode);
    }
}
