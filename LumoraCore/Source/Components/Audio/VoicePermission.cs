// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Audio;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class VoicePermission : Component
{
    [OldName("MaxAllowedVoiceMode")]
    public readonly Sync<VoiceMode> LoudestVoiceMode;

    [OldName("AllowChangeOtherUsers")]
    public readonly Sync<bool> MayChangeOthers;

    public VoicePermission()
    {
        LoudestVoiceMode = new Sync<VoiceMode>(this, VoiceMode.Broadcast);
        MayChangeOthers = new Sync<bool>(this, true);
    }

    // null = world-wide. not cached since the slot can move under a user root at any time
    public User? ScopedUser => Slot?.ActiveUserRoot?.ActiveUser;

    public bool AppliesTo(User user)
    {
        if (user == null || IsDestroyed || !Enabled.Value || Slot == null || !Slot.IsActive)
            return false;
        var scoped = ScopedUser;
        return scoped == null || ReferenceEquals(scoped, user);
    }

    public override void OnStart()
    {
        base.OnStart();
        World?.Audio?.RegisterVoicePermission(this);
    }

    public override void OnDestroy()
    {
        World?.Audio?.UnregisterVoicePermission(this);
        base.OnDestroy();
    }

    public static bool AllowsChangingOtherUsers(World? world)
    {
        var manager = world?.Audio;
        return manager == null || manager.VoicePermissionsAllowChangingOtherUsers;
    }

    // the loudest a users role lets them go, where every components cap starts from. the host clamps the record by
    // it, the speakers own machine by its own view of the same role
    public static VoiceMode RoleCeiling(World? world, User? user)
        => world?.DataModelPermissions?.VoiceCeilingFor(user) ?? VoiceMode.Broadcast;
}
