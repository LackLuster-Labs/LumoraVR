// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.UI.Boards;

[ComponentCategory("Hidden")]
public sealed class KanbanColumn : BoardEntry
{
    public readonly Sync<double> Order = new();

    internal override int Look() => HashCode.Combine(base.Look(), Order.Value);

    internal override IEnumerable<IField> Fields()
    {
        yield return Title;
        yield return Order;
    }
}
