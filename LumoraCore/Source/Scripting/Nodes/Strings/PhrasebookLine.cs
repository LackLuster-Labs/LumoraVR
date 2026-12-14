// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Utility;
using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Strings/Locale/Phrasebook Line", Capability.WorldRead, Description = "A line from a world's own phrasebook by its key, in the language this machine reads, else the game's own text with that key. {0} to {3} and plural or select forms are filled in from the arguments.",
    Keywords = "localize, localise, translation, language, world strings, string table, phrase book")]
public sealed class PhrasebookLine : ReadNode
{
    [return: Port("text")]
    public static string Run(ScriptContext ctx, Phrasebook? phrasebook, string? key, out bool found, string? fallback = "", string? arg0 = "", string? arg1 = "", string? arg2 = "", string? arg3 = "")
    {
        found = false;
        if (string.IsNullOrEmpty(key))
            return fallback ?? string.Empty;
        object?[] args =
        {
            TranslatedText.ArgumentValue(arg0),
            TranslatedText.ArgumentValue(arg1),
            TranslatedText.ArgumentValue(arg2),
            TranslatedText.ArgumentValue(arg3),
        };
        if (ScriptReads.Visible(ctx, phrasebook) && phrasebook!.TryFind(key, LocaleManager.LookupLocale, out var line, out var language))
        {
            found = true;
            return LocaleManager.FormatLine(line, language, args);
        }
        if (LocaleManager.TryFindLine(key, out var pattern, out var tableLanguage))
        {
            found = true;
            return LocaleManager.FormatLine(pattern, tableLanguage, args);
        }
        return LocaleManager.FormatLine(string.IsNullOrEmpty(fallback) ? key : fallback, LocaleManager.BaseLocale, args);
    }
}
