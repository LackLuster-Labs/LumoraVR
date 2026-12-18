// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class BoolEditor : EditorRow
{
    private readonly SyncRef<Checkbox> _checkbox;

    // a tick box in the hierarchy, a switch everywhere else. read once while building, the builder sets it first
    internal bool TickBox { get; set; }

    public BoolEditor()
    {
        _checkbox = new SyncRef<Checkbox>(this);
    }

    protected override void BuildUI(UIBuilder ui)
    {
        var checkbox = BuildToggle(ui, GetMemberValue() is true, TickBox);
        checkbox.SetAction(OnToggled);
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

    // the same slots a builder checkbox has, Box and Check under it, so the tick drive finds its target after a load.
    // the box draws the off look, the check the on look over it
    private static Checkbox BuildToggle(UIBuilder ui, bool isChecked, bool tick)
    {
        float2 shape = tick ? new float2(22f, 22f) : new float2(38f, 21f);
        float2 room = tick ? new float2(28f, 28f) : new float2(44f, 30f);
        ui.PushStyle().MinWidth(room.x).PreferredWidth(room.x).FlexibleWidth(0f);
        var slot = ui.Next("Checkbox");
        ui.PopStyle();
        // a host with no row layout of its own is the toggle's cell, it fills it
        if (slot.GetComponent<Helio.UI.Layout.LayoutElement>() == null)
            InspectorUI.FillParent(slot.GetComponent<RectTransform>()!);
        var checkbox = slot.AttachComponent<Checkbox>();
        checkbox.IsChecked.Value = isChecked;

        var box = slot.AddSlot("Box");
        var rect = box.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0f, 0.5f);
        rect.OffsetMin.Value = new float2(0f, -room.y * 0.5f);
        rect.OffsetMax.Value = new float2(room.x, room.y * 0.5f);
        var off = box.AttachComponent<ToggleFace>();
        off.Shape.Value = tick ? ToggleFace.Kind.Tick : ToggleFace.Kind.Switch;
        off.Size.Value = shape;
        off.Tint.Value = tick ? color.Transparent : InspectorLook.Well;
        off.Rim.Value = tick ? InspectorLook.Faded : InspectorLook.SwitchOffRim;
        off.Mark.Value = InspectorLook.Ink;
        var driver = checkbox.AddStateTint(off.Tint, off.Tint.Value);
        InspectorLook.Shades(driver, off.Tint.Value, tick ? InspectorLook.Hover : DashTheme.SurfaceHover, tick ? InspectorLook.Pressed : DashTheme.SurfacePressed);

        var check = box.AddSlot("Check");
        InspectorUI.FillParent(check.AttachComponent<RectTransform>());
        var on = check.AttachComponent<ToggleFace>();
        on.Shape.Value = off.Shape.Value;
        on.On.Value = true;
        on.Size.Value = shape;
        on.Tint.Value = DashTheme.Accent;
        on.Rim.Value = tick ? color.Transparent : InspectorLook.SwitchOnRim;
        on.Mark.Value = color.White;
        check.ActiveSelf.Value = isChecked;
        checkbox.SetCheckVisual(check.ActiveSelf);
        return checkbox;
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
