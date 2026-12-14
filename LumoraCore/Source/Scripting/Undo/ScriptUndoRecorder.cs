// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

internal sealed class ScriptUndoRecorder
{
    public const int WarnStepsPerBatch = 64;
    public const int WarnBatchesPerSecond = 10;

    public static readonly LocaleText ScriptChange = LocaleText.Keyed("Loom.Undo.ScriptChange", "Script Change");

    private readonly ScriptContext _ctx;
    private readonly List<ScriptUndoBatch> _lone = new();
    private ScriptUndoBatch? _open;
    private int _depth;
    private double _window = double.NegativeInfinity;
    private int _inWindow;

    public ScriptUndoRecorder(ScriptContext ctx)
    {
        _ctx = ctx;
    }

    public void Begin(string? description)
    {
        if (_depth++ == 0)
            _open = new ScriptUndoBatch(_ctx, Describe(description));
    }

    public void End()
    {
        if (_depth == 0)
        {
            _ctx.Fail("no undo batch is open");
            return;
        }
        if (--_depth > 0)
            return;
        var batch = _open;
        _open = null;
        if (batch != null)
            Close(batch);
    }

    public void Field<T>(IField<T>? field)
    {
        if (field == null || field.IsDestroyed)
        {
            _ctx.Fail(field == null ? "no field" : "the field is gone");
            return;
        }
        if (ScriptWrites.Member(field) is not { } element)
            throw new UnauthorizedAccessException("scripts record only fields they could change");
        ScriptWrites.Check(_ctx, element);
        Record(new ScriptUndoFieldStep<T>(field));
    }

    // own-rule references are never set by scripts so theyre not recorded, except a slots parent which restores
    // through the Set Parent rules
    public void Reference(ISyncRef? reference)
    {
        if (reference is not SyncElement element || element.IsDestroyed)
        {
            _ctx.Fail(reference == null ? "no reference" : reference is SyncElement ? "the reference is gone" : "scripts cannot record that reference");
            return;
        }
        ScriptWrites.Check(_ctx, element);
        if (ScriptUndoReferenceStep.ChildOf(element) == null && (element.HasInboundRules || reference is ISyncDelegate))
            throw new UnauthorizedAccessException("scripts do not record a drive, a hook, an action or a reference with rules of its own");
        Record(new ScriptUndoReferenceStep(reference, element));
    }

    public void Transform(Slot? slot)
    {
        if (!ScriptReads.Reached(_ctx, slot))
            return;
        ScriptWrites.Check(_ctx, slot.LocalPosition);
        ScriptWrites.Check(_ctx, slot.LocalRotation);
        ScriptWrites.Check(_ctx, slot.LocalScale);
        Record(new ScriptUndoTransformStep(slot));
    }

    public void Spawn(Slot? slot)
    {
        if (!ScriptReads.Reached(_ctx, slot) || IsParked(slot!))
            return;
        ScriptWrites.CheckPark(_ctx, slot);
        Record(ScriptUndoSlotStep.Spawned(slot));
    }

    public void Destroy(Slot? slot)
    {
        if (!ScriptReads.Reached(_ctx, slot) || IsParked(slot!))
            return;
        ScriptWrites.CheckPark(_ctx, slot);
        Record(ScriptUndoSlotStep.Destroyed(_ctx, slot));
    }

    private bool IsParked(Slot slot)
        => slot.Parent is { } parent && (ReferenceEquals(parent, UndoGraveyard.Find(_ctx.World)) || (parent.IsLocalElement && !parent.ActiveSelf.Value
            && parent.Name.Value == ScriptUndoSlotStep.LocalPenName && ReferenceEquals(parent.Parent, _ctx.Self)));

    public void CloseAll()
    {
        if (_open != null)
        {
            var batch = _open;
            _open = null;
            _depth = 0;
            SafeClose(batch);
        }
        if (_lone.Count == 0)
            return;
        var lone = _lone.ToArray();
        _lone.Clear();
        foreach (var batch in lone)
            SafeClose(batch);
    }

    private void Record(ScriptUndoStep step)
    {
        var batch = _open;
        if (batch == null)
        {
            foreach (var alone in _lone)
            {
                if (alone.Holds(step))
                {
                    step.Evict();
                    return;
                }
            }
            batch = new ScriptUndoBatch(_ctx, step.Describe());
            _lone.Add(batch);
        }
        else if (batch.Holds(step))
        {
            step.Evict();
            return;
        }
        batch.Add(step);
        if (batch.Count == WarnStepsPerBatch + 1)
            _ctx.Warn(ScriptWarning.Undo, $"more than {WarnStepsPerBatch} steps in one undo batch");
    }

    private void SafeClose(ScriptUndoBatch batch)
    {
        try
        {
            Close(batch);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Loom: an undo batch could not be closed: {ex.Message}");
            batch.Evict();
        }
    }

    private void Close(ScriptUndoBatch batch)
    {
        if (!batch.Close())
        {
            batch.Evict();
            return;
        }
        var world = _ctx.World;
        var owner = _ctx.Cause ?? world.LocalUser;
        if (owner == null || owner.IsDestroyed || !ReferenceEquals(owner.World, world))
        {
            batch.Evict();
            return;
        }
        bool here = ReferenceEquals(owner, world.LocalUser);
        if (!here && !world.IsAuthority)
        {
            batch.Evict();
            return;
        }
        CountBatch();
        if (here)
        {
            if (ScriptUndoHub.LocalHistory(world) is not { } history)
            {
                batch.Evict();
                return;
            }
            history.Record(new ScriptUndoLocalBatch(batch));
        }
        else
        {
            world.Scripts.Undo.Offer(owner, batch);
        }
    }

    private void CountBatch()
    {
        double now = _ctx.Now;
        if (now - _window >= 1.0)
        {
            _window = now;
            _inWindow = 0;
        }
        if (++_inWindow == WarnBatchesPerSecond + 1)
            _ctx.Warn(ScriptWarning.Undo, $"more than {WarnBatchesPerSecond} undo batches in a second");
    }

    private static string Describe(string? description)
        => string.IsNullOrWhiteSpace(description) ? ScriptChange.Resolve() : description;
}
