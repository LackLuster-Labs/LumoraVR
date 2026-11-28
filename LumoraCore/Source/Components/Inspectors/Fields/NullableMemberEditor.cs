// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

// the value's own editor sits beside it at path ".value", typing there gives a null member that value
[ComponentCategory("Utility/Inspectors")]
public class NullableMemberEditor : MemberEditor
{
    private readonly SyncRef<Checkbox> _checkbox;

    public NullableMemberEditor()
    {
        _checkbox = new SyncRef<Checkbox>(this);
    }

    private Type? Held => LeafType is { } type ? Nullable.GetUnderlyingType(type) : null;

    protected override void BuildUI(UIBuilder ui)
    {
        ui.PushStyle();
        ui.MinWidth(InspectorUI.RowHeight);
        ui.PreferredWidth(InspectorUI.RowHeight);
        ui.FlexibleWidth(0f);
        _checkbox.Target = ui.Checkbox(GetMemberValue() != null, OnToggled);
        ui.PopStyle();
    }

    protected override void RefreshDisplay()
    {
        var checkbox = _checkbox.Target;
        if (checkbox == null || checkbox.IsDestroyed)
            return;
        bool has = GetMemberValue() != null;
        if (checkbox.IsChecked.Value != has)
            checkbox.IsChecked.Value = has;
    }

    // ticked keeps a value already there else the held type's default, unticked is null. a refused write puts the box
    // back
    [SyncMethod]
    public void OnToggled(Checkbox checkbox, bool value)
    {
        object? current = GetMemberValue();
        if (value != (current != null) && Held is { } held)
            SetMemberValue(value ? Activator.CreateInstance(held) : null);
        RefreshDisplay();
    }
}
