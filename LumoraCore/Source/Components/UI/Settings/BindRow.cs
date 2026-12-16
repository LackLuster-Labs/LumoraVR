// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI.Listing;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Components.UI;

// one action on one device page, its texts are cached until a bind changes
internal sealed class BindRow
{
    public readonly BindSheet Sheet;
    public readonly InputAction Action;
    public readonly ListingCustom Item;

    public IReadOnlyList<BindChip> Chips { get; private set; } = Array.Empty<BindChip>();
    // other actions on the same press, empty when none
    public string Also { get; private set; } = string.Empty;
    public bool Changed { get; private set; }
    public bool Bound => Chips.Count > 0;
    public int Version { get; private set; }

    // layout cached by the template, only it knows the type
    internal object? Plan;

    private string _keys = string.Empty;

    public BindRow(BindSheet sheet, InputAction action, string kind)
    {
        Sheet = sheet;
        Action = action;
        Item = new ListingCustom($"{sheet.Path}.b.{action.Path}", kind, action.LabelText) { Tag = this, DetailText = action.Hint };
    }

    public void Read(InputBindingMap map)
    {
        Version++;
        Chips = BindWords.ChipsOf(map, Action, Sheet.Devices);
        Changed = !map.IsStock(Action, Sheet.Devices);
        var also = BindList.AlsoOn(map, Sheet.Page, Action);
        if (also.Count == 0)
        {
            Also = string.Empty;
        }
        else
        {
            var names = new List<string>(also.Count);
            foreach (var other in also)
                names.Add(other.Label);
            Also = string.Join(", ", names);
        }

        // search matches the words on the row and the short key names
        var keys = new StringBuilder();
        foreach (var chip in Chips)
        {
            keys.Append(chip.Words).Append(' ');
            foreach (var binding in chip.Bindings)
                keys.Append(binding.Describe()).Append(' ');
        }
        _keys = keys.ToString();
    }

    public bool Matches(string search) => BindList.Finds(search, Item.Label, Item.Detail, _keys);
}
