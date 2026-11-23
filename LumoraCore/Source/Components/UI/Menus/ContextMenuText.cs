// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class ContextMenuText
{
    public static readonly LocaleText Previous = "ContextMenu.Previous".AsLocale("Previous");
    public static readonly LocaleText Next = "ContextMenu.Next".AsLocale("Next");
    public static readonly LocaleText Cancel = "ContextMenu.Cancel".AsLocale("Cancel");
    public static readonly LocaleText On = "ContextMenu.On".AsLocale("On");
    public static readonly LocaleText Off = "ContextMenu.Off".AsLocale("Off");
    public static readonly LocaleText Open = "ContextMenu.Open".AsLocale("Open");
    public static readonly LocaleText Select = "ContextMenu.Select".AsLocale("Select");
    public static readonly LocaleText Back = "ContextMenu.Back".AsLocale("Back");
    public static readonly LocaleText Close = "ContextMenu.Close".AsLocale("Close");
    public static readonly LocaleText Default = "ContextMenu.Dial.Default".AsLocale("Default");
    public static readonly LocaleText TurnToSet = "ContextMenu.Dial.TurnToSet".AsLocale("Turn to set");

    public static string Page(int page, int count) => "ContextMenu.Page".AsLocale("Page {0} of {1}", page, count).Resolve();

    private static readonly Dictionary<string, string> _resolved = new();

    static ContextMenuText() => LocaleManager.Changed += () => { lock (_resolved) _resolved.Clear(); };

    // the hub rewrites these every frame, one resolve per line per language instead of a new string each frame
    public static string Cached(in LocaleText line)
    {
        string key = line.Key ?? string.Empty;
        lock (_resolved)
        {
            if (_resolved.TryGetValue(key, out var text))
                return text;
            text = line.Resolve();
            _resolved[key] = text;
            return text;
        }
    }
}
