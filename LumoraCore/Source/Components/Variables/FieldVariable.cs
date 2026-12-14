// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class FieldVariable<T> : VariableBase<T>
{
    public readonly SyncRef<IField<T>> TargetField;

    // false adopts the identity's existing value on bind, true pushes the field's own value into it
    public readonly Sync<bool> OverrideOnBind;

    private IField<T>? _watched;

    public FieldVariable()
    {
        TargetField = new SyncRef<IField<T>>(this);
        OverrideOnBind = new Sync<bool>(this, false);
    }

    public static bool IsValidGenericType => Variables.IsSupportedValueType(typeof(T));

    public override bool IsWriteOnly => false;

    public override bool OverridesOnBind => OverrideOnBind.Value;

    // read-only or already driven fields won't take the write, the scope reports it refused
    public override bool AcceptsWrites
    {
        get
        {
            var field = TargetField.Target;
            return field != null && field.CanWrite && Variables.TakesWrites(field);
        }
    }

    // no target = nothing to publish, the variable exists but contributes nothing until the ref resolves
    protected override bool HasLocalValue => TargetField.Target != null;

    protected override T LocalValue
    {
        get => TargetField.Target is { } field ? field.Value : default!;
        set
        {
            if (AcceptsWrites)
                TargetField.Target!.Value = value;
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        TargetField.OnTargetChange += OnTargetReferenceChanged;
    }

    public override void OnStart()
    {
        // watch before the first bind so the field's current value is what gets published
        RewatchTarget();
        base.OnStart();
    }

    public override void OnDestroy()
    {
        TargetField.OnTargetChange -= OnTargetReferenceChanged;
        Unwatch();
        base.OnDestroy();
    }

    protected override void BuildExtraInspectorRows(UIBuilder ui)
    {
        var field = TargetField.Target;
        InspectorStats.AddRow(ui, VariablesLocale.BackingField, field == null ? VariablesLocale.None : field.ParentHierarchyToString());
        if (field != null && !AcceptsWrites)
            InspectorStats.AddRow(ui, VariablesLocale.Writes, field.IsDriven ? VariablesLocale.FieldDriven : VariablesLocale.ReadOnly);
    }

    private void OnTargetReferenceChanged(SyncRef<IField<T>> reference) => RewatchTarget();

    private void RewatchTarget()
    {
        var next = TargetField.Target;
        if (ReferenceEquals(next, _watched))
            return;

        Unwatch();
        _watched = next;
        if (_watched != null)
            _watched.Changed += OnTargetValueChanged;

        MarkChangeDirty();
    }

    private void Unwatch()
    {
        if (_watched != null)
            _watched.Changed -= OnTargetValueChanged;
        _watched = null;
    }

    private void OnTargetValueChanged(IChangeable element) => MarkChangeDirty();
}
