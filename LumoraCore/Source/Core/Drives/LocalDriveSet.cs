// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

// local drives suppress incoming displayed values without becoming saved or replicated elements
// dispose with the owner - xlinka
public sealed class LocalDriveSet : IDisposable
{
    private readonly IWorldElement _owner;
    private readonly Dictionary<SyncElement, SyncElement> _drives = new(ReferenceEqualityComparer.Instance);

    public LocalDriveSet(IWorldElement owner)
    {
        _owner = owner;
    }

    // false while another granted drive holds the field, that one keeps it and gets asked again on the next call
    public bool Set<T>(SyncField<T>? field, T value)
    {
        if (field == null || field.IsDestroyed || _owner.IsDestroyed || _owner.World == null)
            return false;
        if (!_drives.TryGetValue(field, out var held) || held is not FieldDrive<T> drive || drive.IsDestroyed)
        {
            held?.Dispose();
            drive = FieldDrive<T>.CreateLocal(_owner);
            drive.LocalValueOnly = true;
            drive.DriveTarget(field);
            _drives[field] = drive;
        }
        if (!drive.IsLinkValid)
            return false;
        drive.SetValue(value);
        return true;
    }

    // hands the field back holding value
    public void Release<T>(SyncField<T>? field, T value)
    {
        if (field == null || !_drives.Remove(field, out var held))
            return;
        if (held is FieldDrive<T> { IsDestroyed: false } drive && drive.IsLinkValid)
            drive.SetValue(value);
        held.Dispose();
    }

    // drops the drives on fields that are gone, a row rebuilt for one
    public void Prune()
    {
        List<SyncElement>? gone = null;
        foreach (var field in _drives.Keys)
        {
            if (field.IsDestroyed)
                (gone ??= new List<SyncElement>()).Add(field);
        }
        if (gone == null)
            return;
        foreach (var field in gone)
        {
            if (_drives.Remove(field, out var held))
                held.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var drive in _drives.Values)
            drive.Dispose();
        _drives.Clear();
    }
}
