// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.UI.Boards;

[ComponentCategory("Hidden")]
public sealed class KanbanCard : WrittenEntry
{
    // key of its column, if that column is gone the card shows in the first one
    public readonly Sync<string> Column = new(string.Empty);
    // low is up. a card dropped between two takes the middle, so nothing else on the column has to change
    public readonly Sync<double> Order = new();
    // names, one a line
    public readonly Sync<string> Who = new(string.Empty);

    internal string[] People => Who.Value is { Length: > 0 } who
        ? who.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        : Array.Empty<string>();

    internal override int Look() => HashCode.Combine(base.Look(), Column.Value, Order.Value, Who.Value);

    internal override IEnumerable<IField> Fields()
    {
        foreach (var field in base.Fields())
            yield return field;
        yield return Column;
        yield return Order;
        yield return Who;
    }
}
