// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Nexus.Cloud.Cdn;

// stored by the content service, never rename one
public static class ContentLicences
{
    public const string None = "none";
    public const string AllRightsReserved = "all-rights-reserved";
    public const string Cc0 = "cc0";
    public const string CcBy = "cc-by";
    public const string CcBySa = "cc-by-sa";
    public const string CcByNc = "cc-by-nc";
    public const string CcByNcSa = "cc-by-nc-sa";
    public const string CcByNd = "cc-by-nd";
    public const string CcByNcNd = "cc-by-nc-nd";
    public const string Custom = "custom";

    public static readonly IReadOnlyList<string> All = new[]
    {
        None, AllRightsReserved, Cc0, CcBy, CcBySa, CcByNc, CcByNcSa, CcByNd, CcByNcNd, Custom,
    };

    // content service limits, longer text is refused with too_long
    public const int CreditsMax = 4000;
    public const int TextMax = 500;

    public static bool IsLicence(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return false;
        for (int i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i], id, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
