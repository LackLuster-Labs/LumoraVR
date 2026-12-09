// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.Variables;

public sealed class VariableBinding<T> : IDisposable
{
    private readonly List<Slot> _watched = new();
    private readonly Action _markDirty;
    private readonly Func<T> _readLocal;

    private Slot? _root;
    private IVariableParticipant<T>? _owner;
    private VariableScope? _scope;
    private VariableManager<T>? _manager;

    private T _lastValue;
    private bool _scopeDirty = true;
    private string? _appliedPath;
    private string? _scopeName;
    private string? _variableName;
    private bool _resolvedOnce;

    public VariableBinding(Slot root, IVariableParticipant<T> owner, Action markDirty, Func<T> readLocal)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        _readLocal = readLocal ?? throw new ArgumentNullException(nameof(readLocal));
        _lastValue = Networking.Sync.SyncCoder.GetDefault<T>();
        WatchAncestors();
    }

    // a ref to a destroyed target reads back as null
    public T LastValue
    {
        get
        {
            if (_lastValue is IWorldElement { IsDestroyed: true })
                return default!;
            return _lastValue;
        }
        set => _lastValue = value;
    }

    public bool HasVariable => (_manager?.ReadableCount ?? 0) > 0;

    public VariableScope? Scope => _scope;

    public VariableManager<T>? Manager => _manager;

    // null when the path had no scope prefix
    public string? BoundScopeName => _scopeName;

    public string? BoundVariableName => _variableName;

    public void MarkScopeDirty()
    {
        if (_owner == null || _owner.IsDestroyed)
            return;
        _scopeDirty = true;
        _markDirty();
    }

    public bool Refresh(string? path, bool hasLocalValue)
    {
        if (_root == null || _root.IsDestroyed || _owner == null || _owner.IsDestroyed)
            return false;

        bool rebound = false;

        if (!string.Equals(path, _appliedPath, StringComparison.Ordinal) || !_resolvedOnce)
        {
            _appliedPath = path;
            Variables.ParsePath(path, out _scopeName, out _variableName);
            _scopeDirty = true;
        }

        if (_manager is { IsDisposed: true })
        {
            _manager = null;
            _scopeDirty = true;
        }

        if (_scopeDirty || !_resolvedOnce || (_scope != null && _scope.IsDestroyed))
        {
            _scopeDirty = false;
            _resolvedOnce = true;
            var found = _root.FindScope(_scopeName);
            if (!ReferenceEquals(found, _scope))
            {
                Unbind();
                _scope = found;
            }
        }

        if (!string.Equals(_variableName, _manager?.Name, StringComparison.Ordinal))
        {
            Unbind();
            if (!string.IsNullOrWhiteSpace(_variableName) && _scope != null)
                _manager = _scope.Register(_variableName!, _owner);
            rebound = true;
        }

        // local value changed while bound, publish it. the LastValue guard stops a just-received broadcast echoing
        // back into the manager. what was published is remembered here too, a holder its drive keeps never gets the
        // broadcast that would note it - xlinka
        if (_manager != null && hasLocalValue)
        {
            var local = _readLocal();
            if (!EqualityComparer<T>.Default.Equals(local, _lastValue))
            {
                _lastValue = local;
                _manager.SetValue(local);
            }
        }

        return rebound;
    }

    // keeps watching the hierarchy so a disabled participant comes back without rebuilding subscriptions
    public void Unbind()
    {
        if (_manager != null && _owner != null)
            _manager.Unregister(_owner);
        _manager = null;
        _lastValue = Networking.Sync.SyncCoder.GetDefault<T>();
    }

    public void Dispose()
    {
        UnwatchAncestors();
        Unbind();
        _scope = null;
        _root = null;
        _owner = null;
    }

    // rebuilt whole, after a reparent the chain above is all different and working out survivors costs more than
    // re-walking a few parents
    private void WatchAncestors()
    {
        UnwatchAncestors();
        for (var slot = _root; slot != null; slot = slot.Parent)
        {
            slot.ParentChanged += OnAncestorMoved;
            _watched.Add(slot);
        }
    }

    private void UnwatchAncestors()
    {
        for (int i = 0; i < _watched.Count; i++)
            _watched[i].ParentChanged -= OnAncestorMoved;
        _watched.Clear();
    }

    private void OnAncestorMoved(Slot slot)
    {
        if (_owner == null || _owner.IsDestroyed)
            return;
        WatchAncestors();
        MarkScopeDirty();
    }
}
