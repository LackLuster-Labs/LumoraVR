// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class InventoryConflictLocale
{
    // the save that lost the race, kept as a new item next to the one another machine saved
    public static LocaleText CopyName(string name)
        => LocaleText.Keyed("Inventory.Conflict.CopyName", "{0} (conflicting copy)", name);

    public static LocaleText Kept(string name, string copy)
        => LocaleText.Keyed("Inventory.Conflict.Kept",
            "\"{0}\" was saved from somewhere else after you opened it, so your save went in beside it as \"{1}\".", name, copy);
}
