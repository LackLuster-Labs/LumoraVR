// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsPage
{
    public required string Path;
    // empty for a category
    public string Parent = string.Empty;
    public required string Icon;
    public LocaleText Title;
    // shown under the page title
    public LocaleText Blurb;
    // shown on the pages card, empty = Blurb
    public LocaleText Card;
    // live text for the card, replaces Card
    public Func<string>? Now;

    public string CardLine => Now?.Invoke() ?? (Card.IsEmpty ? Blurb : Card).Resolve();
}
