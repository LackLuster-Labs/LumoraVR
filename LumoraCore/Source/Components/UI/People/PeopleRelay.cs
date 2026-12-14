// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

// SyncDelegate cant name a closure so presses land here. rows rebind on scroll so
// register the ROW and a control index, read the item off the row at fire time -xlinka
[ComponentCategory("Hidden")]
public sealed class PeopleRelay : Component
{
    private readonly struct Binding
    {
        public readonly ListingRow Row;
        public readonly int Index;

        public Binding(ListingRow row, int index)
        {
            Row = row;
            Index = index;
        }
    }

    internal PeopleScreen? Screen;

    private readonly Dictionary<Button, Binding> _bindings = new();

    internal void Register(Button button, ListingRow row, int index)
    {
        if (button == null || row == null)
            return;
        _bindings[button] = new Binding(row, index);
        button.SetAction(OnPressed);
    }

    internal void RegisterHold(Button button, ListingRow row)
    {
        if (button == null || row == null)
            return;
        button.Pressed += _ => Screen?.HoldDown(button, row);
        button.Released += _ => Screen?.HoldUp(button);
    }

    [SyncMethod]
    public void OnPressed(Button button, UIInteractionContext context)
    {
        if (button == null || Screen == null || Screen.IsDestroyed)
            return;
        if (Screen.TakeHeldRelease(button))
            return;
        if (!_bindings.TryGetValue(button, out var binding) || binding.Row.Item is not { } item)
            return;
        Screen.Press(item, binding.Index);
    }
}
