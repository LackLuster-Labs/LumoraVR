// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.UI.Boards;

[ComponentCategory("Hidden")]
public sealed class NoteEntry : WrittenEntry
{
    public readonly Sync<bool> Pinned = new();

    internal override int Look() => HashCode.Combine(base.Look(), Pinned.Value);

    internal override IEnumerable<IField> Fields()
    {
        foreach (var field in base.Fields())
            yield return field;
        yield return Pinned;
    }
}
