// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// the last sort picked, one for every folder, follows the account. kept by name and only while it differs from
// the default -xlinka
public static class InventoryPrefs
{
    public const string SortKey = "Inventory.Sort";

    public static bool Follows(string key) => key == SortKey;

    // empty is the default sort
    public static string Sort
    {
        get => Settings.ReadValue(SortKey, string.Empty) ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                if (Settings.HasValue(SortKey))
                    Settings.DeleteValue(SortKey);
                return;
            }
            if (Sort != value)
                Settings.WriteValue(SortKey, value);
        }
    }
}
