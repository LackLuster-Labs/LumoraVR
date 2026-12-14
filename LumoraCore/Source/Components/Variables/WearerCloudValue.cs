// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Variables;

// Updates on the containing user machine. No containing user means Fallback.
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class WearerCloudValue<T> : CloudValueBase<T>
{
    // a change to Value on the wearer's machine goes to the variable
    public readonly Sync<bool> WriteBack;

    public readonly Sync<T> Fallback;

    public readonly Sync<T> Value;

    private Action<Slot>? _rootChanged;

    public WearerCloudValue()
    {
        WriteBack = new Sync<bool>(this, true);
        Fallback = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Value = new Sync<T>(this, SyncCoder.GetDefault<T>());
    }

    protected override Sync<T> TargetField => Value;

    protected override string? OwnerId => Slot?.ActiveUser?.AccountId.Value is { Length: > 0 } account ? account : null;

    protected override bool ShouldUpdate => Slot?.IsUnderLocalUser == true;

    protected override bool WritesBack => WriteBack.Value;

    public override void OnAwake()
    {
        base.OnAwake();
        _rootChanged = _ => MarkChangeDirty();
        Slot.ActiveUserRootChanged += _rootChanged;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (Slot?.ActiveUserRoot == null && World?.IsAuthority == true && !EqualityComparer<T>.Default.Equals(Value.Value, Fallback.Value))
            Value.Value = Fallback.Value;
    }

    public override void OnDestroy()
    {
        if (_rootChanged != null && Slot != null)
            Slot.ActiveUserRootChanged -= _rootChanged;
        _rootChanged = null;
        base.OnDestroy();
    }
}
