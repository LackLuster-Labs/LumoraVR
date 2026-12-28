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
}
