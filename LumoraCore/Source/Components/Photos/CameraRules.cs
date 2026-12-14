// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components;

[ComponentCategory("World")]
public class CameraRules : Component
{
    public readonly Sync<bool> OnlyListedModes = new();
    public readonly SyncFieldList<PhotoCameraMode> Modes = new();
    public readonly Sync<bool> FramingOthers = new(true);

    private static readonly PhotoCameraMode[] AllModes =
    {
        PhotoCameraMode.FirstPerson, PhotoCameraMode.ThirdPerson, PhotoCameraMode.Group, PhotoCameraMode.Stationary, PhotoCameraMode.Manual,
    };

    public static CameraRules? For(World? world)
    {
        var root = world?.RootSlot;
        return root == null || root.IsDestroyed ? null : root.GetComponent<CameraRules>();
    }

    // the worlds rule, then the role of whoever runs the camera. no user given = this machines own
    public static bool ModeAllowed(World? world, PhotoCameraMode mode, User? user = null)
        => (For(world)?.Allows(mode) ?? true) && RoleAllows(world, user, FeatureOf(mode));

    public static bool FramingOthersAllowed(World? world, User? user = null)
        => (For(world)?.FramingOthers.Value ?? true) && RoleAllows(world, user, DataModelPermissionFeature.FrameOthers);

    private static bool RoleAllows(World? world, User? user, DataModelPermissionFeature feature)
        => world?.DataModelPermissions?.AllowsFeature(user ?? world.LocalUser, feature) != false;

    public static DataModelPermissionFeature FeatureOf(PhotoCameraMode mode) => mode switch
    {
        PhotoCameraMode.FirstPerson => DataModelPermissionFeature.CameraFirstPerson,
        PhotoCameraMode.ThirdPerson => DataModelPermissionFeature.CameraThirdPerson,
        PhotoCameraMode.Group => DataModelPermissionFeature.CameraGroup,
        PhotoCameraMode.Stationary => DataModelPermissionFeature.CameraStationary,
        _ => DataModelPermissionFeature.CameraManual,
    };

    // first mode both the world and this operators role allow
    private PhotoCameraMode? FirstAllowedFor(User? user)
    {
        foreach (var mode in AllModes)
        {
            if (Allows(mode) && RoleAllows(World, user, FeatureOf(mode)))
                return mode;
        }
        return null;
    }

    public bool Allows(PhotoCameraMode mode)
    {
        bool listed = false;
        foreach (var entry in Modes)
        {
            if (entry == mode)
            {
                listed = true;
                break;
            }
        }
        return OnlyListedModes.Value ? listed : !listed;
    }

    public PhotoCameraMode? FirstAllowed()
    {
        foreach (var mode in AllModes)
        {
            if (Allows(mode))
                return mode;
        }
        return null;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var world = World;
        if (world == null || !world.IsAuthority)
            return;
        List<PhotoCamera>? gone = null;
        foreach (var camera in PhotoCamera.InWorld(world))
        {
            if (camera.IsDestroyed)
                continue;
            var operatorUser = camera.Operator.Target;
            if (!FramingOthersAllowed(world, operatorUser) && camera.Subject.Target != null
                && !ReferenceEquals(camera.Subject.Target, operatorUser))
                camera.Subject.Target = null!;
            if (ModeAllowed(world, camera.Mode.Value, operatorUser))
                continue;
            if (FirstAllowedFor(operatorUser) is { } mode)
                camera.Mode.Value = mode;
            else
                (gone ??= new List<PhotoCamera>()).Add(camera);
        }
        if (gone != null)
        {
            foreach (var camera in gone)
                camera.Slot.Destroy();
        }
    }
}
