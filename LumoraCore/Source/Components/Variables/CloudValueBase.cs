// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.Variables;

// One updater publishes the synced value. External field edits write back only when allowed; the cloud cache retains its last applied value.
public abstract class CloudValueBase<T> : CloudVariableLink<T>
{
    // the variable is read here and its value is in the field
    public readonly Sync<bool> Linked;

    private T _last = default!;
    private bool _lastSet;

    protected CloudValueBase()
    {
        Linked = new Sync<bool>(this, false);
    }

    protected abstract Sync<T> TargetField { get; }

    protected abstract bool WritesBack { get; }

    protected override void ValueUpdated(in CloudVariableView view)
    {
        T value = CloudVariableValues.Read<T>(view.Definition!.VariableType, view.Text);
        var field = TargetField;
        var same = EqualityComparer<T>.Default;
        if (CanWrite(view) && field.CanWrite && WritesBack && _lastSet && same.Equals(value, _last) && !same.Equals(field.Value, value))
            Push(field.Value);
        else if (!same.Equals(field.Value, value))
            field.Value = value;
        _last = value;
        _lastSet = true;
        if (!Linked.Value)
            Linked.Value = true;
    }

    protected override void ValueReset(bool soft)
    {
        _last = default!;
        _lastSet = false;
        if (!soft && !EqualityComparer<T>.Default.Equals(TargetField.Value, SyncCoder.GetDefault<T>()))
            TargetField.Value = SyncCoder.GetDefault<T>();
        // every machine lets go of its old key, only one that may change this writes it. everyone else showed the
        // updater's flag anyway and their try on someone's worn value was refused - xlinka
        if (Linked.Value && Linked.IsWriteAllowedQuietly())
            Linked.Value = false;
    }
}
