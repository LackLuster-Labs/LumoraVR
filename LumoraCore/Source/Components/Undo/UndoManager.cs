// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// plain local state, no sync, undo history is a per-client thing
[ComponentCategory("Users")]
public class UndoManager : Component
{
    public static UndoManager? ForLocalUser(World? world)
        => OwnParts.Component<UndoManager>(world?.LocalUser?.Root?.Slot);

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var localRoot = World.LocalUser?.Root;
        if (!World.IsFocused || localRoot == null || !ReferenceEquals(Slot.ActiveUserRoot, localRoot)
            || Helio.UI.TextInput.Focused != null)
            return;
        var input = Engine.Current?.InputInterface;
        var actions = input?.Actions?.Editing;
        if (actions == null) return;
        bool shift = input!.Keyboard?.IsKeyPressed(Input.Key.LeftShift) == true
            || input.Keyboard?.IsKeyPressed(Input.Key.RightShift) == true;
        bool redo, undo;
        // inline dash fields suppress action bindings too, but Ctrl+Z still goes to this history
        if (input.Actions.TextFocusHeld && input.Keyboard is { } keyboard
            && (keyboard.IsKeyPressed(Input.Key.LeftControl) || keyboard.IsKeyPressed(Input.Key.RightControl))
            && !keyboard.IsKeyPressed(Input.Key.LeftAlt) && !keyboard.IsKeyPressed(Input.Key.RightAlt))
        {
            redo = keyboard.IsKeyJustPressed(Input.Key.Y) || shift && keyboard.IsKeyJustPressed(Input.Key.Z);
            undo = !redo && keyboard.IsKeyJustPressed(Input.Key.Z);
        }
        else
        {
            redo = actions.Redo.Pressed || actions.Undo.Pressed && shift;
            undo = !redo && actions.Undo.Pressed;
        }
        // the walk to the users own history goes through the whole avatar first, so only on a key that wants it
        if ((!redo && !undo) || !ReferenceEquals(this, ForLocalUser(World)))
            return;
        if (redo) Redo();
        else Undo();
    }

    public const int DefaultMaxSteps = 100;

    private readonly List<IUndoBatch> _steps = new();
    private int _performed;

    // stack of open scopes. records land in the innermost, only closing the outermost commits, so a gesture across
    // three helper layers is still one step
    private readonly List<Scope> _open = new();
    private readonly List<Scope> _scopePool = new();

    private int _maxSteps = DefaultMaxSteps;

    public int MaxSteps
    {
        get => _maxSteps;
        set
        {
            _maxSteps = global::System.Math.Max(1, value);
            TrimExcessSteps();
        }
    }

    public bool CanUndo => _performed > 0;
    public bool CanRedo => _performed < _steps.Count;
    public int StepCount => _steps.Count;
    public int OpenBatchDepth => _open.Count;

    public LocaleText NextUndoDescription => CanUndo ? _steps[_performed - 1].LocalizedDescription : LocaleText.Empty;
    public LocaleText NextRedoDescription => CanRedo ? _steps[_performed].LocalizedDescription : LocaleText.Empty;

    // for merging consecutive edits of one target. inside an open batch it's that batch's last record, else the last applied step
    public IUndoBatch? CurrentBatch
    {
        get
        {
            for (int i = _open.Count - 1; i >= 0; i--)
            {
                var records = _open[i].Records;
                if (records != null && records.Count > 0)
                    return records[^1];
            }
            return _performed > 0 ? _steps[_performed - 1] : null;
        }
    }

    public void Record(IUndoBatch? batch)
    {
        if (batch == null)
            return;

        if (_open.Count > 0)
        {
            if (_open[0].OpenedAt != CurrentUpdateIndex)
                CloseLeakedBatches();
            else
            {
                _open[^1].Add(batch);
                return;
            }
        }

        // a new action drops the redo branch
        TrimReversedActions();
        _steps.Add(batch);
        _performed = _steps.Count;
        TrimExcessSteps();
    }

    public UndoBatchScope BeginBatch(LocaleText description = default)
    {
        Scope scope;
        if (_scopePool.Count > 0)
        {
            scope = _scopePool[^1];
            _scopePool.RemoveAt(_scopePool.Count - 1);
        }
        else
        {
            scope = new Scope();
        }
        scope.Description = description;
        scope.OpenedAt = CurrentUpdateIndex;
        _open.Add(scope);
        return new UndoBatchScope(this);
    }

    // closing the outermost scope commits, an inner one folds its records into the parent so the whole nest is one
    // step. unbalanced calls log and do nothing
    public void EndBatch()
    {
        if (_open.Count == 0)
        {
            Logging.Logger.Warn("UndoManager: EndBatch with no batch open; ignoring.");
            return;
        }

        var scope = _open[^1];
        _open.RemoveAt(_open.Count - 1);

        var records = scope.Records;
        if (records == null || records.Count == 0)
        {
            Release(scope);
            return;
        }

        if (_open.Count > 0)
        {
            var parent = _open[^1];
            for (int i = 0; i < records.Count; i++)
                parent.Add(records[i]);
            Release(scope);
            return;
        }

        // a lone record keeps its own description unless the scope named itself
        IUndoBatch? combined = records.Count == 1 && scope.Description.IsEmpty
            ? records[0]
            : CompositeUndoBatch.Combine(scope.Description, records);
        Release(scope);
        Record(combined);
    }

    // fires after an undo/redo on the machine that did it, so a panel listing what it touched can refresh
    public static event Action<UndoManager, IUndoBatch>? Replayed;

    private void TellReplayed(IUndoBatch batch)
    {
        try
        {
            Replayed?.Invoke(this, batch);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UndoManager: a replay listener threw: {ex.Message}");
        }
    }

    public bool Undo()
    {
        CloseLeakedBatches();
        SlotExistenceUndoBatch.FinishLoads(World);
        while (_performed > 0)
        {
            var batch = _steps[_performed - 1];
            if (SafeApply(batch, undo: true))
            {
                _performed--;
                TellReplayed(batch);
                return true;
            }
            _performed--;
            _steps.RemoveAt(_performed);
            Discard(batch, "undo");
        }
        return false;
    }

    public bool Redo()
    {
        CloseLeakedBatches();
        SlotExistenceUndoBatch.FinishLoads(World);
        while (_performed < _steps.Count)
        {
            var batch = _steps[_performed];
            if (SafeApply(batch, undo: false))
            {
                _performed++;
                TellReplayed(batch);
                return true;
            }
            _steps.RemoveAt(_performed);
            Discard(batch, "redo");
        }
        return false;
    }

    public void TrimReversedActions()
    {
        while (_steps.Count > _performed)
        {
            var stale = _steps[^1];
            _steps.RemoveAt(_steps.Count - 1);
            SafeEvict(stale);
        }
    }

    public void TrimExcessSteps()
    {
        while (_steps.Count > _maxSteps)
        {
            var oldest = _steps[0];
            _steps.RemoveAt(0);
            if (_performed > 0)
                _performed--;
            SafeEvict(oldest);
        }
    }

    // evicting a still-applied destroy step makes that destroy permanent
    public int ClearUndoPoints(Predicate<IUndoBatch> filter)
    {
        if (filter == null)
            return 0;

        int removed = 0;
        for (int i = _steps.Count - 1; i >= 0; i--)
        {
            var batch = _steps[i];
            bool match;
            try
            {
                match = filter(batch);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"UndoManager: undo-point filter threw on '{batch.Description}': {ex.Message}");
                continue;
            }
            if (!match)
                continue;

            _steps.RemoveAt(i);
            if (i < _performed)
                _performed--;
            SafeEvict(batch);
            removed++;
        }
        return removed;
    }

    // for something destroyed with no way back, drop every step that touches it so no later undo puts a piece back
    // into a hierarchy thats gone
    public int ClearUndoPointsFor(IWorldElement? element)
    {
        if (element == null)
            return 0;
        return ClearUndoPoints(batch => batch is IUndoTargetQuery query && Touches(query, element));
    }

    // an undo rebuilt deleted objects under fresh ids, re-point every step that holds the old ones
    internal void Retarget(UndoForward forward)
    {
        for (int i = 0; i < _steps.Count; i++)
            Retarget(_steps[i], forward);
        foreach (var scope in _open)
        {
            if (scope.Records == null)
                continue;
            foreach (var record in scope.Records)
                Retarget(record, forward);
        }
    }

    private static void Retarget(IUndoBatch batch, UndoForward forward)
    {
        if (batch is not IUndoRetarget retarget)
            return;
        try
        {
            retarget.Retarget(forward);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UndoManager: '{batch.Description}' could not follow a rebuilt object: {ex.Message}");
        }
    }

    public void Clear()
    {
        CloseLeakedBatches();
        for (int i = 0; i < _steps.Count; i++)
            SafeEvict(_steps[i]);
        _steps.Clear();
        _performed = 0;
    }

    public override void OnDestroy()
    {
        // every step is evicted, snapshots go with the history and anything a step still holds parked is finished
        var world = World;
        // an undo still loading lands now, on leaving it would stay half built in the pen for everyone else
        SlotExistenceUndoBatch.FinishLoads(world);
        _open.Clear();
        _scopePool.Clear();
        for (int i = 0; i < _steps.Count; i++)
            SafeEvict(_steps[i]);
        _steps.Clear();
        _performed = 0;
        UndoGraveyard.DisposeIfEmpty(world);
        base.OnDestroy();
    }

    private static bool Touches(IUndoTargetQuery query, IWorldElement element)
    {
        try
        {
            return query.ReferencesElement(element);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UndoManager: target query threw: {ex.Message}");
            return false;
        }
    }

    private ulong CurrentUpdateIndex => World?.Time?.UpdateIndex ?? 0UL;

    private void CloseLeakedBatches()
    {
        if (_open.Count == 0)
            return;
        Logging.Logger.Warn($"UndoManager: {_open.Count} undo batch(es) were opened and never ended; closing them.");
        while (_open.Count > 0)
            EndBatch();
    }

    private void Release(Scope scope)
    {
        scope.Reset();
        if (_scopePool.Count < 8)
            _scopePool.Add(scope);
    }

    private static void Discard(IUndoBatch batch, string direction)
    {
        Logging.Logger.Log($"UndoManager: dropping '{batch.Description}' - it can no longer {direction} (targets gone).");
        SafeEvict(batch);
    }

    // a throwing record is dropped like one returning false, otherwise the press handler and its callers go down with it -xlinka
    private static bool SafeApply(IUndoBatch batch, bool undo)
    {
        // a delete step played on its own may go through the undo pen, see SlotExistenceUndoBatch.Alone
        var alone = batch as SlotExistenceUndoBatch;
        if (alone != null)
            alone.Alone = true;
        try
        {
            return undo ? batch.Undo() : batch.Redo();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UndoManager: '{batch.Description}' threw during {(undo ? "undo" : "redo")}: {ex.Message}");
            return false;
        }
        finally
        {
            if (alone != null)
                alone.Alone = false;
        }
    }

    private static void SafeEvict(IUndoBatch batch)
    {
        try
        {
            batch.OnEvicted();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UndoManager: batch eviction failed: {ex.Message}");
        }
    }

    private sealed class Scope
    {
        public LocaleText Description;
        public ulong OpenedAt;
        public List<IUndoBatch>? Records;

        public void Add(IUndoBatch batch)
        {
            Records ??= new List<IUndoBatch>();
            Records.Add(batch);
        }

        public void Reset()
        {
            Description = default;
            Records?.Clear();
        }
    }
}
