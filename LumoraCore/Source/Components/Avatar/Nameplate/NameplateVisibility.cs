// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

internal static class NameplateVisibility
{
    public static bool Shows(User? user)
    {
        var mode = EngineSettings.Nameplates;
        if (mode == EngineSettings.NameplateVisibilityMode.ShowAll)
            return true;
        if (mode == EngineSettings.NameplateVisibilityMode.HideAll)
            return false;

        if (user is { IsDestroyed: false } && ReferenceEquals(user, user.World?.LocalUser))
            return true;

        bool friend = user is { IsDestroyed: false, IsGuest: false }
            && !string.IsNullOrEmpty(user.AccountId.Value)
            && Engine.Current?.Social?.IsFriend(user.AccountId.Value) == true;
        return mode == EngineSettings.NameplateVisibilityMode.HideFriends ? !friend : friend;
    }
}
