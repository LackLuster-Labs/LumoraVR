// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Warden;

namespace Lumora.Core;

// edit mode reads off whenever build permission disappears without needing a replicated write - xlinka
public static class UserEditMode
{
    private static readonly LocaleText Title = "Interaction.EditMode.Title".AsLocale("Edit mode");
    private static readonly LocaleText TurnedOn = "Interaction.EditMode.On".AsLocale("On. Things marked Edit Mode Only answer you now.");
    private static readonly LocaleText TurnedOff = "Interaction.EditMode.Off".AsLocale("Off.");
    private static readonly LocaleText NotHere = "Interaction.EditMode.NotHere".AsLocale("Only the host, admins and builders switch it on, in a world that allows editing.");

    public static bool CanEnable(User? user)
    {
        var world = user?.World;
        if (user == null || user.IsDestroyed || world == null || world.IsDestroyed || !world.AllowsWorldEditing)
            return false;
        var permissions = world.DataModelPermissions;
        return permissions == null || permissions.GetRole(user).Allows(PermissionAction.Mutation, ownsTarget: false);
    }

    public static bool IsOn(User? user) => user != null && !user.IsDestroyed && user.EditMode.Value && CanEnable(user);

    public static bool Toggle(User? user)
    {
        if (user == null || user.IsDestroyed || !user.IsLocal)
            return false;
        bool on = !IsOn(user);
        if (on && !CanEnable(user))
            return false;
        user.EditMode.Value = on;
        return true;
    }

    // toggle from the local user's own keys or hands, pops a card with the new state. world thread only
    public static bool Switch(World? world)
    {
        var user = world?.LocalUser;
        if (user == null)
            return false;
        bool switched = Toggle(user);
        if (switched)
            ToolNotice.Say(world, Title.Resolve(), (IsOn(user) ? TurnedOn : TurnedOff).Resolve(), DashTheme.Accent);
        else
            ToolNotice.Say(world, Title.Resolve(), NotHere.Resolve());
        return switched;
    }
}
