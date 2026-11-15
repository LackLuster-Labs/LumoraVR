// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Strings/Locale/Translate", Description = "A line of the game's own text by its key, in the language this machine reads. A key with no line gives fallback, or the key itself. {0} to {3} in the line are filled in from the arguments.",
    Keywords = "localize, localise, translation, language, locale string, format locale")]
public sealed class LocaleLine : ReadNode
{
    [return: Port("text")]
    public static string Run(ScriptContext ctx, string? key, out bool found, string? fallback = "", string? arg0 = "", string? arg1 = "", string? arg2 = "", string? arg3 = "")
    {
        found = false;
        if (string.IsNullOrEmpty(key))
            return fallback ?? string.Empty;
        found = LocaleManager.HasKey(LocaleManager.CurrentLocale, key) || LocaleManager.HasKey(LocaleManager.BaseLocale, key);
        return LocaleText.Keyed(key, fallback ?? string.Empty, arg0 ?? string.Empty, arg1 ?? string.Empty, arg2 ?? string.Empty, arg3 ?? string.Empty).Resolve();
    }
}
