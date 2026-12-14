// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.Variables;

// Write-only participant. Missing variables use DefaultValue.
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements)]
public class ReferenceVariableDriver<T> : VariableBase<T> where T : class, IWorldElement
{
    public readonly DriveRef<T> Target;

    // written to the target when the variable doesn't exist
    public readonly SyncRef<T> DefaultValue;

    public ReferenceVariableDriver()
    {
        Target = new DriveRef<T>(this);
        DefaultValue = new SyncRef<T>(this);
    }

    public override bool IsWriteOnly => true;

    public override bool OverridesOnBind => false;

    protected override bool HasLocalValue => false;

    protected override T LocalValue
    {
        get => null!;
        set => PushToTarget(value);
    }

    public override void OnStart()
    {
        base.OnStart();
        PushToTarget(binding?.LastValue!);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        PushToTarget(binding?.LastValue!);
    }

    private void PushToTarget(T? value)
    {
        if (binding == null || !binding.HasVariable)
            value = DefaultValue.Target;

        if (value is { IsDestroyed: true })
            value = null;

        Target.SetValue(value);
    }

    protected override void BuildExtraInspectorRows(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, VariablesLocale.Target, Target.Target == null
            ? VariablesLocale.None
            : Target.IsLinkValid ? Target.Target.ParentHierarchyToString() : VariablesLocale.NotGranted);
        InspectorStats.AddRow(ui, VariablesLocale.Source, HasVariable ? VariablesLocale.FromVariable : VariablesLocale.DefaultTarget);
    }
}
