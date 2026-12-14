// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Variables;

public abstract class VariableBase<T> : Component, IVariableParticipant<T>, ICustomInspectorUI
{
    // "Scope/Name", or "Name" for the nearest scope that accepts it. empty binds nothing
    public readonly Sync<string> VariableName;

    protected VariableBinding<T>? binding;

    protected VariableBase()
    {
        VariableName = new Sync<string>(this, "");
    }

    public abstract bool IsWriteOnly { get; }

    // true replaces an existing value on bind, false adopts it
    public abstract bool OverridesOnBind { get; }

    public virtual bool AcceptsWrites => !IsWriteOnly;

    // false for drivers and field bindings with no target yet
    protected abstract bool HasLocalValue { get; }

    // the manager's broadcast lands in the setter
    protected abstract T LocalValue { get; set; }

    string? IVariableParticipant.VariablePath => VariableName.Value;

    public T VariableValue
    {
        get => HasLocalValue ? LocalValue : (binding != null ? binding.LastValue : default!);
        set
        {
            LocalValue = value;
            if (binding != null)
                binding.LastValue = value;
        }
    }

    public VariableScope? BoundScope => binding?.Scope;

    public bool HasVariable => binding?.HasVariable ?? false;

    public override void OnAwake()
    {
        base.OnAwake();
        binding = new VariableBinding<T>(Slot, this, MarkChangeDirty, () => LocalValue);
    }

    public override void OnStart()
    {
        base.OnStart();
        RefreshBinding();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        RefreshBinding();
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        RefreshBinding();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        MarkScopeDirty();
        RefreshBinding();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        binding?.Unbind();
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);

        control.OnLoaded(() => RefreshBinding(), VariableLoadOrder.Binding);
    }

    public override void OnDestroy()
    {
        binding?.Dispose();
        binding = null;
        base.OnDestroy();
    }

    public void MarkScopeDirty() => binding?.MarkScopeDirty();

    public virtual bool RefreshBinding()
    {
        if (binding == null)
            return false;

        // disabled = unbind fully, so disabling one takes its value out of the identity
        if (IsDestroyed || !Enabled.Value)
        {
            binding.Unbind();
            return false;
        }

        return binding.Refresh(VariableName.Value, HasLocalValue);
    }

    public virtual void BuildInspectorBody(UIBuilder ui)
    {
        string path = VariableName.Value ?? "";
        InspectorStats.AddRow(ui, VariablesLocale.Path, string.IsNullOrWhiteSpace(path) ? VariablesLocale.Unbound : path);

        Variables.ParsePath(path, out var parsedScope, out var parsedName);
        if (!string.IsNullOrWhiteSpace(path) && parsedName == null)
            InspectorStats.AddRow(ui, VariablesLocale.Path, VariablesLocale.Rejected);
        else if (path.Contains('/') && parsedScope == null)
            InspectorStats.AddRow(ui, VariablesLocale.ScopeName, VariablesLocale.Rejected);

        var scope = binding?.Scope;
        InspectorStats.AddRow(ui, VariablesLocale.Scope, scope == null
            ? VariablesLocale.NoneFound
            : string.IsNullOrEmpty(scope.ActiveName) ? VariablesLocale.Unnamed : scope.ActiveName!);

        InspectorStats.AddRow(ui, VariablesLocale.Identity, $"{typeof(T).Name} \"{binding?.BoundVariableName ?? ""}\"");
        InspectorStats.AddRow(ui, VariablesLocale.Role, IsWriteOnly ? VariablesLocale.WriteOnly : VariablesLocale.Provides);

        var manager = binding?.Manager;
        InspectorStats.AddRow(ui, VariablesLocale.Participants, manager == null
            ? VariablesLocale.NotRegistered
            : VariablesLocale.ReadableOf(manager.ReadableCount, manager.ParticipantCount));
        InspectorStats.AddRow(ui, VariablesLocale.CurrentValue, manager == null ? "-" : manager.ValueToString());

        BuildExtraInspectorRows(ui);
    }

    protected virtual void BuildExtraInspectorRows(UIBuilder ui)
    {
    }
}
