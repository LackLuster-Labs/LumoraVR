// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// the side a friend opens on from the list or their nameplate, the last pick on the chat and profile switch
// chat until someone picks profile, follows the account and the key only exists while profile is the pick
// someone who isnt a friend always gets their profile - xlinka
internal static class PeopleOpenOn
{
    public const string Key = "People.OpenOn";
    private const string ProfileValue = "Profile";

    public static bool Follows(string key) => key == Key;

    public static bool Chat => Lumora.Core.Settings.ReadValue(Key, string.Empty) != ProfileValue;

    // only writes on a change, every write saves the whole store
    public static void Remember(bool chat)
    {
        if (chat)
        {
            if (Lumora.Core.Settings.HasValue(Key))
                Lumora.Core.Settings.DeleteValue(Key);
            return;
        }
        if (Lumora.Core.Settings.ReadValue(Key, string.Empty) != ProfileValue)
            Lumora.Core.Settings.WriteValue(Key, ProfileValue);
    }

    public static string Tip(string account)
        => Chat && Engine.Current?.Social?.IsFriend(account) == true ? PeopleLocale.OpenChat.Resolve() : ProfileLink.ViewProfile.Resolve();
}
