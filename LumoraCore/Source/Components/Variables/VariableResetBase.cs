// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Variables;

public abstract class VariableResetBase<T> : Component, ICustomInspectorUI
{
    // "Scope/Name" of the variable to write
    public readonly Sync<string> VariableName;

    // after a world load, spawn or paste
    public readonly Sync<bool> ResetOnLoad;

    // writes into the copy after a duplicate
    public readonly Sync<bool> ResetOnDuplicate;

    private VariableWriteResult _lastResult = VariableWriteResult.NotFound;
    private bool _everRan;

    protected VariableResetBase()
    {
        VariableName = new Sync<string>(this, "");
        ResetOnLoad = new Sync<bool>(this, true);
        ResetOnDuplicate = new Sync<bool>(this, true);
    }

    protected abstract T ResetVariableValue { get; }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);

        if (ResetOnLoad.Value)
            control.OnLoaded(RunReset, VariableLoadOrder.Reset);
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        if (!ResetOnDuplicate.Value)
            return;

        // deferred to end of update, OnDuplicate runs per copied component in attach order and the variable
        // might not have rebound to the clones scope yet, piss easy to break
        World?.RunSynchronously(RunReset);
    }

    public void RunReset()
    {
        if (IsDestroyed || Slot == null || Slot.IsDestroyed)
            return;

        _lastResult = Slot.WriteVariable(VariableName.Value, ResetVariableValue);
        _everRan = true;
        MarkChangeDirty();
    }

    public virtual void BuildInspectorBody(UIBuilder ui)
    {
        string path = VariableName.Value ?? "";
        InspectorStats.AddRow(ui, VariablesLocale.Path, string.IsNullOrWhiteSpace(path) ? VariablesLocale.Unbound : path);
        InspectorStats.AddRow(ui, VariablesLocale.Triggers, VariablesLocale.TriggersValue(ResetOnLoad.Value, ResetOnDuplicate.Value));
        InspectorStats.AddRow(ui, VariablesLocale.LastReset, _everRan ? _lastResult.ToString() : VariablesLocale.NotRun);
    }
}
