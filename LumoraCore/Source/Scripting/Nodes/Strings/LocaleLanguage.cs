// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Strings/Locale/Language", Description = "The language this machine reads: its code such as de, its name in that language, and how many lines the game has in it.",
    Keywords = "locale, current language, locale code, message count, country")]
public sealed class LocaleLanguage : ReadNode
{
    [return: Port("code")]
    public static string Run(ScriptContext ctx, out string name, out int lines)
    {
        string code = LocaleManager.CurrentLocale;
        int at = LocaleManager.IndexOf(code);
        name = at >= 0 ? LocaleManager.Available[at].NativeName : code;
        lines = LocaleManager.MessageCount(code);
        return code;
    }
}
