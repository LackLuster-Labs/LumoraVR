// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
public class VariableScope : Component, ICustomInspectorUI
{
    public readonly Sync<string> ScopeName;

    // only serves variables that name it, unprefixed variables skip to the next scope up
    public readonly Sync<bool> DirectBindingOnly;

    private readonly Dictionary<VariableIdentity, VariableManager> _managers = new();
    private string? _activeName;
    private bool _appliedDirectOnly;
    private bool _stateApplied;

    public VariableScope()
    {
        ScopeName = new Sync<string>(this, "");
        DirectBindingOnly = new Sync<bool>(this, false);
        // lookups read the live flag, not the last applied one, so bump the epoch right away
        DirectBindingOnly.OnChanged += _ => ScopesMoved();
    }

    // bumped when any scope is added, removed, renamed or changes its binding rule
    // cached scope lookups check this plus the hierarchy's own before trusting the hit
    private static int s_scopeEpoch;

    internal static int ScopeEpoch => System.Threading.Volatile.Read(ref s_scopeEpoch);

    private static void ScopesMoved() => System.Threading.Interlocked.Increment(ref s_scopeEpoch);

    public override void OnAwake()
    {
        base.OnAwake();
        ScopesMoved();
    }

    // null when ScopeName has chars no variable path can contain, so a bad name binds nothing
    public string? ActiveName => _activeName;

    public int VariableCount => _managers.Count;

    public IEnumerable<VariableManager> LiveVariables => _managers.Values;

    // bumped when a variable here changes, is added or removed, or the scope name or binding rule changes
    // watchers skip a scope whose revision hasn't moved
    internal int Revision { get; private set; }

    internal void Touch() => Revision++;

    public override void OnStart()
    {
        base.OnStart();
        RefreshScopeState();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        RefreshScopeState();
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        RefreshScopeState();

        // a clones variables bound against the SOURCE trees scopes, so rebind the whole bloody subtree onto the clones scope
        Slot?.ForeachComponentInChildren<Component>(component =>
        {
            if (component is IVariableParticipant participant)
                participant.RefreshBinding();
        });
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);

        // load order is scopes name 0, variables bind 5, resets write 10
        // a reset before its variable registers silently writes fuck all -xlinka
        control.OnLoaded(RefreshScopeState, VariableLoadOrder.Scope);
    }

    public override void OnDestroy()
    {
        ScopesMoved();
        foreach (var manager in _managers.Values)
            manager.DetachAll();
        _managers.Clear();
        base.OnDestroy();
    }

    public bool TryRead<T>(string? name, out T value)
    {
        var manager = GetManager<T>(name, createIfMissing: false);
        if (manager == null || manager.ReadableCount == 0)
        {
            value = Networking.Sync.SyncCoder.GetDefault<T>();
            return false;
        }
        value = manager.Value;
        return true;
    }

    public VariableWriteResult TryWrite<T>(string? name, T value)
    {
        if (string.IsNullOrWhiteSpace(name))
            return VariableWriteResult.Invalid;

        var manager = GetManager<T>(name, createIfMissing: false);
        if (manager == null || manager.ReadableCount == 0)
        {
            return HasNameUnderAnyType(name!) ? VariableWriteResult.TypeMismatch : VariableWriteResult.NotFound;
        }

        if (!manager.IsValidValue(value))
            return VariableWriteResult.Invalid;

        if (!manager.HasWritableParticipant())
            return VariableWriteResult.NotWritable;

        manager.SetValue(value);
        return VariableWriteResult.Success;
    }

    internal VariableManager<T>? Register<T>(string name, IVariableParticipant<T> participant)
    {
        var manager = GetManager<T>(name, createIfMissing: true);
        manager?.Register(participant);
        return manager;
    }

    internal VariableManager<T>? GetManager<T>(string? name, bool createIfMissing)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var identity = new VariableIdentity(typeof(T), name!);
        if (_managers.TryGetValue(identity, out var existing))
            return (VariableManager<T>)existing;
        if (!createIfMissing)
            return null;

        var created = AllocateManager<T>(name!);
        _managers.Add(identity, created);
        return created;
    }

    internal void RemoveManager(VariableManager manager)
    {
        _managers.Remove(new VariableIdentity(manager.ValueType, manager.Name));
    }

    private VariableManager<T> AllocateManager<T>(string name)
    {
        if (typeof(T) == typeof(Type))
            return (VariableManager<T>)(object)new TypeVariableManager(name, this);
        return new VariableManager<T>(name, this);
    }

    private bool HasNameUnderAnyType(string name)
    {
        foreach (var manager in _managers.Values)
        {
            if (string.Equals(manager.Name, name, StringComparison.Ordinal) && manager.ReadableCount > 0)
                return true;
        }
        return false;
    }

    private void RefreshScopeState()
    {
        var processed = Variables.ProcessName(ScopeName.Value);
        bool directOnly = DirectBindingOnly.Value;

        if (_stateApplied && string.Equals(processed, _activeName, StringComparison.Ordinal) && directOnly == _appliedDirectOnly)
            return;

        _activeName = processed;
        _appliedDirectOnly = directOnly;
        _stateApplied = true;
        ScopesMoved();
        Touch();
        MarkSubtreeDirty();
    }

    private void MarkSubtreeDirty()
    {
        Slot?.ForeachComponentInChildren<Component>(component =>
        {
            if (component is IVariableParticipant participant)
                participant.MarkScopeDirty();
        });
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, VariablesLocale.ScopeName, string.IsNullOrEmpty(_activeName) ? VariablesLocale.Unnamed : _activeName!);
        if (!Variables.IsValidName(ScopeName.Value))
            InspectorStats.AddRow(ui, VariablesLocale.Name, VariablesLocale.Rejected);
        InspectorStats.AddRow(ui, VariablesLocale.Binding, DirectBindingOnly.Value ? VariablesLocale.DirectOnly : VariablesLocale.DefaultAndDirect);
        InspectorStats.AddRow(ui, VariablesLocale.LiveVariables, _managers.Count.ToString());

        int shown = 0;
        foreach (var manager in _managers.Values)
        {
            if (shown >= 12)
            {
                InspectorStats.AddRow(ui, "", VariablesLocale.More(_managers.Count - shown));
                break;
            }
            shown++;
            InspectorStats.AddRow(ui,
                $"{manager.ValueType.Name} {manager.Name}",
                VariablesLocale.ManagerValue(manager.ValueToString(), manager.ReadableCount, manager.ParticipantCount));
        }
    }
}
