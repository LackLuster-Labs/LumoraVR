// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class EnumEditor : EditorRow
{
    private readonly SyncRef<Text> _valueText;

    public EnumEditor()
    {
        _valueText = new SyncRef<Text>(this);
    }

    protected override void BuildUI(UIBuilder ui)
    {
        // children go straight into the editor areas HorizontalLayout, a wrapper row here double-nests and fucks up the row
        InspectorLook.Step(ui, "back", OnShiftDown);
        _valueText.Target = InspectorLook.StepValue(ui);
        InspectorLook.Step(ui, "forward", OnShiftUp);
    }

    protected override void RefreshDisplay()
    {
        var text = _valueText.Target;
        if (text == null || text.IsDestroyed)
            return;
        text.Content.Value = GetMemberValue()?.ToString() ?? "";
    }

    [SyncMethod]
    public void OnShiftDown(Button button, UIInteractionContext context) => Shift(-1);

    [SyncMethod]
    public void OnShiftUp(Button button, UIInteractionContext context) => Shift(1);

    private void Shift(int direction)
    {
        var type = LeafType;
        var current = GetMemberValue();
        if (type == null || !type.IsEnum || current == null)
            return;

        var values = Enum.GetValues(type);
        int index = Array.IndexOf(values, current);
        if (index < 0)
            index = 0;
        index = ((index + direction) % values.Length + values.Length) % values.Length;
        SetMemberValue(values.GetValue(index));
    }
}
