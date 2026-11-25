// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Variables;

// drivers supply no value so a variable with only drivers counts as absent and each falls back to its DefaultValue -xlinka
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueVariableDriver<T> : VariableBase<T>
{
    public readonly FieldDrive<T> Target;

    // written to the target when the variable doesn't exist
    public readonly Sync<T> DefaultValue;

    public ValueVariableDriver()
    {
        Target = new FieldDrive<T>(this);
        DefaultValue = new Sync<T>(this, SyncCoder.GetDefault<T>());
    }

    public static bool IsValidGenericType => Variables.IsSupportedValueType(typeof(T));

    public override bool IsWriteOnly => true;

    public override bool OverridesOnBind => false;

    protected override bool HasLocalValue => false;

    protected override T LocalValue
    {
        get => default!;
        set => PushToTarget(value);
    }

    public override void OnStart()
    {
        base.OnStart();
        PushToTarget(binding != null ? binding.LastValue : DefaultValue.Value);
    }

    public override void OnChanges()
    {
        base.OnChanges();

        // push every time, changes only runs when the bound value, the target link or the default moved
        PushToTarget(binding != null ? binding.LastValue : DefaultValue.Value);
    }

    private void PushToTarget(T value)
    {
        if (binding == null || !binding.HasVariable)
            value = DefaultValue.Value;

        // no-op unless the drive link was granted, no need to check first
        Target.SetValue(value);
    }

    protected override void BuildExtraInspectorRows(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, VariablesLocale.Target, Target.Field == null
            ? VariablesLocale.None
            : Target.IsLinkValid ? Target.Field.ParentHierarchyToString() : VariablesLocale.NotGranted);
        InspectorStats.AddRow(ui, VariablesLocale.Source, HasVariable ? VariablesLocale.FromVariable : VariablesLocale.DefaultValue);
    }
}
