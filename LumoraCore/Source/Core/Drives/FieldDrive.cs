// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

// each peer grants its own copy of the link against its own target, see LinkManager
// driven field = no value sync either way, see SyncElement.InvalidateSyncElement and
// ConflictingSyncElement.Validate -xlinka
public class FieldDrive<T> : FieldHook<T>
{
    private Func<T>? _valueSource;

    public FieldDrive()
    {
    }

    public FieldDrive(IWorldElement? owner) : base(owner)
    {
    }

    public override bool IsDriving => true;

    // driven fields still take direct writes on purpose, reparenting writes LocalPosition on driven avatar slots and
    // refusing it breaks equip to shit. the drive wins again next pass
    public override bool IsModificationAllowed => true;

    // true when the inputs replicate and the drive runs on every peer, broadcasting doubles traffic and fights the
    // remote result. false for drives on a single peer
    public bool LocalValueOnly { get; set; }

    public IField<T>? Field => Target;

    // not Value, on a link member Value is the targets RefID. this is the driven fields value
    public T DrivenValue
    {
        get => Target is { } field ? field.Value : default!;
        set => SetValue(value);
    }

    public void DriveFrom(Func<T> source)
    {
        _valueSource = source;
    }

    // null releases the current target
    public void DriveTarget(IField<T>? target)
    {
        Target = target!;
    }

    public void UpdateDrive()
    {
        if (!IsLinkValid || _valueSource == null)
        {
            return;
        }

        try
        {
            SetValue(_valueSource());
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"FieldDrive UpdateDrive error: {ex.Message}");
        }
    }

    // silent no-op unless the link was granted
    public void SetValue(T value)
    {
        if (!IsLinkValid || Target is not SyncField<T> syncTarget)
        {
            return;
        }

        if (LocalValueOnly)
        {
            syncTarget.SetDrivenValueLocal(value);
        }
        else
        {
            syncTarget.SetDrivenValue(value);
        }
    }

    // drive thats NOT a member of anything, local allocation element so it never replicates or saves
    // for drives found per peer at runtime that make no sense to replicate like a rigs finger bones. dispose it when done -xlinka
    public static FieldDrive<T> CreateLocal(IWorldElement owner)
    {
        var world = owner?.World ?? throw new ArgumentNullException(nameof(owner));
        var controller = world.ReferenceController
            ?? throw new InvalidOperationException("World has no reference controller");

        using (controller.LocalAllocationScope())
        {
            var drive = new FieldDrive<T>();
            drive.MarkNonPersistent();
            drive.Initialize(world, owner);
            drive.EndInitPhase();
            return drive;
        }
    }
}

public static class FieldDriveExtensions
{
    // local only. a drive that should replicate goes on a worker as a declared member
    public static FieldDrive<T> CreateDrive<T>(this SyncField<T> target, Func<T> source)
    {
        var drive = FieldDrive<T>.CreateLocal(target);
        drive.DriveFrom(source);
        drive.DriveTarget(target);
        return drive;
    }
}
