// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public delegate void HookFieldSetter<T>(SyncField<T> field, T value);

// declare as a readonly member on the worker. the target ref replicates and persists, the intercept delegate gets
// wired in code on each peer
public class FieldHook<T> : LinkBase<IField<T>>
{
    private HookFieldSetter<T>? _fieldHook;

    public FieldHook()
    {
    }

    public FieldHook(IWorldElement? owner) : base(owner)
    {
    }

    public override bool IsDriving => false;

    public override bool IsHooking => HookSetup;

    public HookFieldSetter<T>? ValueSetHook => _fieldHook;

    public bool HookSetup => _fieldHook != null;

    public SyncField<T>? TargetField => Target as SyncField<T>;

    public bool IsActive => IsLinkValid;

    // once only
    public void SetupValueSetHook(HookFieldSetter<T> hook)
    {
        if (HookSetup)
        {
            throw new InvalidOperationException("Hook method can be setup only once!");
        }
        _fieldHook = hook;
    }

    public void HookTarget(IField<T>? target)
    {
        Target = target!;
    }

    // only drops the link, the member is disposed with its owner
    public void Release()
    {
        ReleaseLink();
    }
}
