// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;

namespace Lumora.Core.Scripting;

internal sealed class ScriptUndoLocalBatch : IUndoBatch
{
    private readonly ScriptUndoBatch _batch;

    public ScriptUndoLocalBatch(ScriptUndoBatch batch)
    {
        _batch = batch;
    }

    public string Description => _batch.Description;

    public bool Undo() => _batch.Apply(undo: true);

    public bool Redo() => _batch.Apply(undo: false);

    public void OnEvicted() => _batch.Evict();
}
