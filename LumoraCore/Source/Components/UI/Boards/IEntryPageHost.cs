// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Boards;

internal sealed class PageAction
{
    public LocaleText Words;
    // label while its on, empty = same as Words
    public LocaleText WordsOn;
    public string Icon = string.Empty;
    public Action<WrittenEntry> Press = null!;
    public Func<WrittenEntry, bool>? On;
    // changes nothing, so read only viewers get it too
    public bool Reads;
    public bool Warns;
}

internal interface IEntryPageHost
{
    LocaleText TitleHint { get; }
    LocaleText WordsHint { get; }
    LocaleText EditStep { get; }
    // empty when the page stands next to the list and needs no way back
    LocaleText BackWords { get; }
    string BackIcon { get; }
    bool HasPeople { get; }
    bool HasPlaces { get; }
    IReadOnlyList<(string Key, string Name)> Places { get; }
    IReadOnlyList<PageAction> Actions { get; }
    string PlaceOf(WrittenEntry entry);
    void MoveTo(WrittenEntry entry, string place, bool atEnd);
    void ClosePage();
}
