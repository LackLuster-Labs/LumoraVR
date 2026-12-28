// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static class ItemLicences
{
    public static string IdOf(ItemLicence licence) => licence switch
    {
        ItemLicence.AllRightsReserved => ContentLicences.AllRightsReserved,
        ItemLicence.Cc0 => ContentLicences.Cc0,
        ItemLicence.CcBy => ContentLicences.CcBy,
        ItemLicence.CcBySa => ContentLicences.CcBySa,
        ItemLicence.CcByNc => ContentLicences.CcByNc,
        ItemLicence.CcByNcSa => ContentLicences.CcByNcSa,
        ItemLicence.CcByNd => ContentLicences.CcByNd,
        ItemLicence.CcByNcNd => ContentLicences.CcByNcNd,
        ItemLicence.Custom => ContentLicences.Custom,
        _ => ContentLicences.None,
    };

    public static ItemLicence FromId(string? id) => id switch
    {
        ContentLicences.AllRightsReserved => ItemLicence.AllRightsReserved,
        ContentLicences.Cc0 => ItemLicence.Cc0,
        ContentLicences.CcBy => ItemLicence.CcBy,
        ContentLicences.CcBySa => ItemLicence.CcBySa,
        ContentLicences.CcByNc => ItemLicence.CcByNc,
        ContentLicences.CcByNcSa => ItemLicence.CcByNcSa,
        ContentLicences.CcByNd => ItemLicence.CcByNd,
        ContentLicences.CcByNcNd => ItemLicence.CcByNcNd,
        ContentLicences.Custom => ItemLicence.Custom,
        _ => ItemLicence.NotStated,
    };

    public static LocaleText Words(ItemLicence licence) => licence switch
    {
        ItemLicence.AllRightsReserved => "ItemInfo.Licence.AllRightsReserved".AsLocale("All rights reserved"),
        ItemLicence.Cc0 => "ItemInfo.Licence.Cc0".AsLocale("CC0 (public domain)"),
        ItemLicence.CcBy => "ItemInfo.Licence.CcBy".AsLocale("CC BY"),
        ItemLicence.CcBySa => "ItemInfo.Licence.CcBySa".AsLocale("CC BY-SA"),
        ItemLicence.CcByNc => "ItemInfo.Licence.CcByNc".AsLocale("CC BY-NC"),
        ItemLicence.CcByNcSa => "ItemInfo.Licence.CcByNcSa".AsLocale("CC BY-NC-SA"),
        ItemLicence.CcByNd => "ItemInfo.Licence.CcByNd".AsLocale("CC BY-ND"),
        ItemLicence.CcByNcNd => "ItemInfo.Licence.CcByNcNd".AsLocale("CC BY-NC-ND"),
        ItemLicence.Custom => "ItemInfo.Licence.Custom".AsLocale("Custom"),
        _ => "ItemInfo.Licence.NotStated".AsLocale("Not stated"),
    };
}
