// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
public class ColorVariableDriver : VariableBase<colorHDR>
{
    public readonly FieldDrive<color> Target;

    // written to the target when the variable doesn't exist
    public readonly Sync<colorHDR> DefaultValue;

    public ColorVariableDriver()
    {
        Target = new FieldDrive<color>(this);
        DefaultValue = new Sync<colorHDR>(this, colorHDR.White);
    }

    public override bool IsWriteOnly => true;

    public override bool OverridesOnBind => false;

    protected override bool HasLocalValue => false;

    protected override colorHDR LocalValue
    {
        get => default;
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
        PushToTarget(binding != null ? binding.LastValue : DefaultValue.Value);
    }

    private void PushToTarget(colorHDR value)
    {
        if (binding == null || !binding.HasVariable)
            value = DefaultValue.Value;
        Target.SetValue(new color(value.r, value.g, value.b, value.a));
    }

    protected override void BuildExtraInspectorRows(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, VariablesLocale.Target, Target.Field == null
            ? VariablesLocale.None
            : Target.IsLinkValid ? Target.Field.ParentHierarchyToString() : VariablesLocale.NotGranted);
        InspectorStats.AddRow(ui, VariablesLocale.Source, HasVariable ? VariablesLocale.FromVariable : VariablesLocale.DefaultValue);
    }
}
