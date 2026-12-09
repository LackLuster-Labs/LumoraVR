// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class BoolEditor : EditorRow
{
    private readonly SyncRef<Checkbox> _checkbox;

    public BoolEditor()
    {
        _checkbox = new SyncRef<Checkbox>(this);
    }

    protected override void BuildUI(UIBuilder ui)
    {
        ui.PushStyle();
        ui.MinWidth(InspectorUI.RowHeight);
        var checkbox = ui.Checkbox(GetMemberValue() is true, OnToggled);
        ui.PopStyle();
        _checkbox.Target = checkbox;
        // driven or linked shows on the box like every other field, the box's own driver holds its colours - xlinka
        foreach (var driver in checkbox.StateTints)
        {
            if (driver.Target.Target is { } box)
            {
                BindStateTint(box, driver.RestColor.Value);
                break;
            }
        }
    }

    protected override void RefreshDisplay()
    {
        var checkbox = _checkbox.Target;
        if (checkbox == null || checkbox.IsDestroyed)
            return;
        bool value = GetMemberValue() is true;
        if (checkbox.IsChecked.Value != value)
            checkbox.IsChecked.Value = value;
    }

    // the box flips before the field is asked. a refused press has to flip it back or everyone sees the wrong value
    // and the next press writes what the field already holds, lovely -xlinka
    [SyncMethod]
    public void OnToggled(Checkbox checkbox, bool value)
    {
        SetMemberValue(value);
        RefreshDisplay();
    }
}
