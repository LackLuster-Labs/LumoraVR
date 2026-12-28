// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class ItemInfoLocale
{
    public static readonly LocaleText Name = "ItemInfo.Name".AsLocale("Item Info");
    public static readonly LocaleText Mature = "ItemInfo.Mature".AsLocale("18+");
    public static readonly LocaleText MadeWithAi = "ItemInfo.MadeWithAi".AsLocale("Made with AI");
    public static readonly LocaleText MadeWithAiHint = "ItemInfo.MadeWithAi.Hint".AsLocale("Any part of it: models, textures, sounds, code or writing");
    public static readonly LocaleText Credits = "ItemInfo.Credits".AsLocale("Credits");
    public static readonly LocaleText Licence = "ItemInfo.Licence".AsLocale("Licence");
    public static readonly LocaleText LicenceText = "ItemInfo.LicenceText".AsLocale("Licence wording or link");

    public static readonly LocaleText SealedRefusal = "ItemInfo.Refused.Sealed".AsLocale("only whoever protected it can change or remove its Item Info");

    public static readonly LocaleText MatureNoticeTitle = "ItemInfo.Mature.Notice".AsLocale("Marked 18+");
    public static readonly LocaleText MatureRefused = "ItemInfo.Mature.Refused".AsLocale("That's marked 18+ and this session isn't, so it wasn't loaded.");
    public static readonly LocaleText MatureAvatar = "ItemInfo.Mature.Avatar".AsLocale("Your avatar is marked 18+ and this session isn't, so you're in the default avatar here.");

    public static LocaleText MatureLeftOut(int parts) => parts == 1
        ? "ItemInfo.Mature.LeftOutOne".AsLocale("A part marked 18+ was left out because this session isn't 18+.")
        : "ItemInfo.Mature.LeftOut".AsLocale("{0} parts marked 18+ were left out because this session isn't 18+.", parts);
}
