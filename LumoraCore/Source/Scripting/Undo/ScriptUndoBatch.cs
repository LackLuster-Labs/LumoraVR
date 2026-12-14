// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Warden;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

internal sealed class ScriptUndoBatch
{
    private readonly List<ScriptUndoStep> _steps = new();

    public string Description { get; }
    public World World { get; }

    public Slot? Self { get; }

    public bool IsUndone { get; private set; }

    public int Count => _steps.Count;

    public ScriptUndoBatch(ScriptContext ctx, string description)
    {
        Description = description;
        World = ctx.World;
        Self = ctx.Self;
    }

    public bool Holds(ScriptUndoStep step)
    {
        foreach (var held in _steps)
        {
            if (held.Same(step))
                return true;
        }
        return false;
    }

    public void Add(ScriptUndoStep step) => _steps.Add(step);

    public bool Close()
    {
        _steps.RemoveAll(static step => !step.Close());
        return _steps.Count > 0;
    }

    public bool Apply(bool undo)
    {
        if (World.IsDisposed || World.IsDestroyed)
            return false;
        // never inside a gate-opening scope, the batch would be restored with that scope's rights
        if (PermissionEngine.IsGateOpenOnThisThread || WorldConfigEdit.IsOpen)
            return false;

        var ctx = new ScriptContext(World, Self);
        bool any = false;
        using (ctx.EnterWriter())
        {
            if (undo)
            {
                for (int i = _steps.Count - 1; i >= 0; i--)
                    any |= Try(_steps[i], ctx, undo: true);
            }
            else
            {
                for (int i = 0; i < _steps.Count; i++)
                    any |= Try(_steps[i], ctx, undo: false);
            }
        }
        if (any)
            IsUndone = undo;
        return any;
    }

    // drops the batch from every history for good
    public void Evict()
    {
        foreach (var step in _steps)
        {
            try
            {
                step.Evict();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Loom: letting go of an undo step failed: {ex.Message}");
            }
        }
        _steps.Clear();
    }

    private static bool Try(ScriptUndoStep step, ScriptContext ctx, bool undo)
    {
        try
        {
            return undo ? step.Undo(ctx) : step.Redo(ctx);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Loom: an undo step could not be put back: {ex.Message}");
            return false;
        }
    }
}
