// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Social;

public enum PersonView
{
    Profile,
    Chat,
    Report,
    // chat or profile, whichever was last picked, the profile for anyone not a friend
    Last,
}

public static class Profiles
{
    public static event Action<string, PersonView>? OpenRequested;

    public static void Open(string? accountId, PersonView view = PersonView.Profile)
    {
        if (string.IsNullOrWhiteSpace(accountId))
            return;
        OpenRequested?.Invoke(accountId, view);
    }
}
