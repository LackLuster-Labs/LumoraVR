// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Variables;

public abstract class VariableManager
{
    public readonly string Name;

    // null once the scope tears it down
    public VariableScope? Scope { get; internal set; }

    protected VariableManager(string name, VariableScope scope)
    {
        Name = name;
        Scope = scope;
    }

    public abstract Type ValueType { get; }

    // includes drivers
    public abstract int ParticipantCount { get; }

    // zero = absent for readers, even with drivers listening
    public abstract int ReadableCount { get; }

    // stale bindings check this and rebind, never call into a dead list
    public bool IsDisposed { get; protected set; }

    public abstract string ValueToString();

    internal abstract void DetachAll();

    // boxed, for watchers that compare values without the type
    internal abstract object? BoxedValue { get; }

    // every participant except drivers
    internal abstract void CollectHolders(List<Component> into);
}

public class VariableManager<T> : VariableManager
{
    private readonly List<IVariableParticipant<T>> _participants = new();
    private readonly List<IVariableParticipant<T>> _broadcastBuffer = new();
    private int _readableCount;
    private T _value;
    private bool _broadcasting;
    private bool _pending;

    // a setter can write back into this manager, a nested write records the value and the outer loop goes again
    // the cap turns a write cycle into a dropped update instead of a fucking hung frame -xlinka
    private const int MaxBroadcastPasses = 8;

    public VariableManager(string name, VariableScope scope) : base(name, scope)
    {
        _value = SyncCoder.GetDefault<T>();
    }

    public override Type ValueType => typeof(T);

    public override int ParticipantCount => _participants.Count;

    public override int ReadableCount => _readableCount;

    // a ref to a destroyed element reads back as null, never a dead target
    public T Value
    {
        get
        {
            if (_value is IWorldElement { IsDestroyed: true })
                return default!;
            return _value;
        }
    }

    // rejects values this identity can't hold, only the type manager uses it
    public virtual bool IsValidValue(T value) => true;

    internal IReadOnlyList<IVariableParticipant<T>> Participants => _participants;

    internal override object? BoxedValue => Value;

    internal override void CollectHolders(List<Component> into)
    {
        for (int i = 0; i < _participants.Count; i++)
        {
            if (!_participants[i].IsWriteOnly && _participants[i] is Component { IsDestroyed: false } holder)
                into.Add(holder);
        }
    }

    public bool HasWritableParticipant()
    {
        for (int i = 0; i < _participants.Count; i++)
        {
            var participant = _participants[i];
            if (!participant.IsWriteOnly && !participant.IsDestroyed && participant.AcceptsWrites)
                return true;
        }
        return false;
    }

    public override string ValueToString()
    {
        var value = Value;
        if (value == null)
            return "<null>";
        if (value is IWorldElement element)
            return element.ParentHierarchyToString();
        return value.ToString() ?? "<null>";
    }

    public void SetValue(T value)
    {
        _value = value;
        Scope?.Touch();

        if (_broadcasting)
        {
            _pending = true;
            return;
        }

        _broadcasting = true;
        try
        {
            int pass = 0;
            do
            {
                _pending = false;
                Broadcast();
            }
            while (_pending && ++pass < MaxBroadcastPasses);
        }
        finally
        {
            _broadcasting = false;
        }
    }

    private void Broadcast()
    {
        _broadcastBuffer.Clear();
        _broadcastBuffer.AddRange(_participants);
        var value = _value;
        for (int i = 0; i < _broadcastBuffer.Count; i++)
        {
            var participant = _broadcastBuffer[i];
            if (participant.IsDestroyed || HeldByDrive(participant))
                continue;
            participant.VariableValue = value;
        }
        _broadcastBuffer.Clear();
    }

    // a holder whose field a drive owns keeps what the drive gives it, a write over it would only bounce back as a
    // change on the drive's next pass and undo the value everyone else was given. its own changes still come in.
    // drivers take every value, that is all they are for - xlinka
    private static bool HeldByDrive(IVariableParticipant<T> participant)
        => !participant.IsWriteOnly && !participant.AcceptsWrites;

    internal void Register(IVariableParticipant<T> participant)
    {
        bool hadValue = _readableCount > 0;
        if (!participant.IsWriteOnly)
            _readableCount++;

        if (hadValue && !participant.OverridesOnBind)
        {
            if (!HeldByDrive(participant))
                participant.VariableValue = Value;
        }
        else if (!participant.IsWriteOnly)
        {
            // first readable one in, or one that overrides on bind, sets the value
            SetValue(participant.VariableValue);
        }
        else
        {
            // a driver arriving before anything readable gets the type default, its fallback then swaps in its
            // configured default
            participant.VariableValue = SyncCoder.GetDefault<T>();
        }

        _participants.Add(participant);
        Scope?.Touch();
    }

    internal void Unregister(IVariableParticipant<T> participant)
    {
        if (IsDisposed)
            return;
        Scope?.Touch();

        bool lostLastValue = false;
        if (!participant.IsWriteOnly)
        {
            _readableCount--;
            if (_readableCount <= 0)
            {
                _readableCount = 0;
                lostLastValue = Scope?.World is { IsDisposed: false };
            }
        }

        _participants.Remove(participant);

        if (_participants.Count == 0)
        {
            IsDisposed = true;
            Scope?.RemoveManager(this);
            Scope = null;
        }
        else if (lostLastValue)
        {
            SetValue(SyncCoder.GetDefault<T>());
        }
    }

    internal override void DetachAll()
    {
        IsDisposed = true;
        for (int i = _participants.Count - 1; i >= 0; i--)
            _participants[i].MarkScopeDirty();
        _participants.Clear();
        _readableCount = 0;
        Scope = null;
    }
}

// persists and replicates as a type name, refuse anything that can't round-trip
public sealed class TypeVariableManager : VariableManager<Type>
{
    public TypeVariableManager(string name, VariableScope scope) : base(name, scope)
    {
    }

    public override bool IsValidValue(Type value) => value == null || value.FullName != null;
}
