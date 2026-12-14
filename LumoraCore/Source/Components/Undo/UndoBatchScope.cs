// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// from UndoManager.BeginBatch. a struct so a gesture that records nothing allocates nothing
public readonly struct UndoBatchScope : IDisposable
{
    private readonly UndoManager? _manager;

    internal UndoBatchScope(UndoManager? manager)
    {
        _manager = manager;
    }

    public void Dispose() => _manager?.EndBatch();
}
