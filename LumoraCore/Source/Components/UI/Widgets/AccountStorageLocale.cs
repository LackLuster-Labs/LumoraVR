// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class AccountStorageLocale
{
    public static LocaleText Gifted(string size, string categories) => LocaleText.Keyed("Account.Storage.Gifted", "Gifted {0} ({1})", size, categories);
    public static readonly LocaleText GiftEvent = LocaleText.Keyed("Account.Storage.GiftEvent", "Event");
    public static readonly LocaleText GiftBugBounty = LocaleText.Keyed("Account.Storage.GiftBugBounty", "Bug bounty");
    public static readonly LocaleText GiftTranslation = LocaleText.Keyed("Account.Storage.GiftTranslation", "Translation");
    public static readonly LocaleText GiftOther = LocaleText.Keyed("Account.Storage.GiftOther", "Other");
}
