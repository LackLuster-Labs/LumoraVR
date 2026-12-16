// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Boards;

internal static class BoardWords
{
    // a stamp from a clock ahead of this one reads as now
    public static string Edited(BoardEntry entry)
    {
        if (entry.EditedAt.Value <= 0)
            return string.Empty;
        string when = PeopleFormat.Ago(DateTimeOffset.FromUnixTimeSeconds(System.Math.Min(entry.EditedAt.Value, 253402300799L)).UtcDateTime);
        string who = entry.EditedBy.Value ?? string.Empty;
        return who.Length == 0 ? when : BoardLocale.ByWhen(who, when).Resolve();
    }

    public static string Title(WrittenEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Title.Value))
            return entry.Title.Value;
        string gist = TickText.Gist(entry.Text.Value, 60);
        return gist.Length > 0 ? gist : BoardLocale.Untitled.Resolve();
    }
}
