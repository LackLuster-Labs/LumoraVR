// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Components.UI;

internal sealed class BindSection
{
    public readonly BindSheet Sheet;
    public readonly InputActionSet Set;
    public readonly ListingCustom Item;
    public readonly List<BindRow> Rows = new();
    public bool Open;

    public BindSection(BindSheet sheet, InputActionSet set, string kind)
    {
        Sheet = sheet;
        Set = set;
        Item = new ListingCustom($"{sheet.Path}.s.{set.Name}", kind, BindList.NameOf(set)) { Tag = this };
    }

    // as listed right now, one the search left out isn't counted
    public int Shown;
    public int Changed;
}
