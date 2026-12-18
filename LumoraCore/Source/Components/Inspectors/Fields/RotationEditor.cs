// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// fields are degrees, floatQ.Euler takes radians, so the conversion lives here
[ComponentCategory("Utility/Inspectors")]
public class RotationEditor : EditorRow
{
    private readonly SyncRef<TextInput> _yaw;
    private readonly SyncRef<TextInput> _pitch;
    private readonly SyncRef<TextInput> _roll;
    // each box's text, driven per machine so one machine's refresh never lands on another's typing
    private readonly FieldDrive<string> _yawText;
    private readonly FieldDrive<string> _pitchText;
    private readonly FieldDrive<string> _rollText;
    private bool _focusHooked;

    public RotationEditor()
    {
        _yaw = new SyncRef<TextInput>(this);
        _pitch = new SyncRef<TextInput>(this);
        _roll = new SyncRef<TextInput>(this);
        _yawText = new FieldDrive<string>(this) { LocalValueOnly = true };
        _pitchText = new FieldDrive<string>(this) { LocalValueOnly = true };
        _rollText = new FieldDrive<string>(this) { LocalValueOnly = true };
    }

    protected override bool ShowsLocally => true;

    protected override void BuildUI(UIBuilder ui)
    {
        // same columns as a vector's fields so Rotation's boxes line up under Position's and the axis letters
        InspectorUI.Columns(ui, "Angles");
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        // lines under the boxes follow the columns like the axis letters above them
        _yaw.Target = InspectorLook.Input(ui, "Yaw", TextHorizontalAlignment.Center, InspectorLook.Lane(InspectorUI.AxisXColor));
        _pitch.Target = InspectorLook.Input(ui, "Pitch", TextHorizontalAlignment.Center, InspectorLook.Lane(InspectorUI.AxisYColor));
        _roll.Target = InspectorLook.Input(ui, "Roll", TextHorizontalAlignment.Center, InspectorLook.Lane(InspectorUI.AxisZColor));
        ui.PopStyle();
        ui.Ascend();

        foreach (var input in new[] { _yaw.Target, _pitch.Target, _roll.Target })
        {
            input.SetSubmitAction(OnSubmitted);
            input.SubmitOnBlur.Value = true;
            input.Tip.Value = FieldMath.Tip;
            // driven reads pink on all three angles like a vector's boxes - xlinka
            BindStateTint(input.Slot?.GetComponent<LookPlate>()?.Tint, InspectorUI.RowColor);
        }
        _yawText.DriveTarget(_yaw.Target.Text);
        _pitchText.DriveTarget(_pitch.Target.Text);
        _rollText.DriveTarget(_roll.Target.Text);
        HookFocus();
    }

    public override void OnStart()
    {
        base.OnStart();
        HookFocus();
    }

    public override void OnDestroy()
    {
        if (_focusHooked)
        {
            foreach (var input in new[] { _yaw.Target, _pitch.Target, _roll.Target })
            {
                if (input != null)
                    input.FocusLost -= OnFocusLost;
            }
        }
        base.OnDestroy();
    }

    // local events so every peer hooks them, the builder only ran on the authority
    private void HookFocus()
    {
        if (_focusHooked || _yaw.Target == null || _pitch.Target == null || _roll.Target == null)
            return;
        _focusHooked = true;
        _yaw.Target.FocusLost += OnFocusLost;
        _pitch.Target.FocusLost += OnFocusLost;
        _roll.Target.FocusLost += OnFocusLost;
    }

    // escape or an empty blur shows the angle again, a kept edit lands in OnSubmitted next
    private void OnFocusLost(TextInput input, string text) => RefreshDisplay();

    protected override void RefreshDisplay()
    {
        if (GetMemberValue() is not floatQ rotation)
            return;
        // radians, x pitch y yaw z roll. submit passes them back to Euler as yaw, pitch, roll, ffs
        var euler = rotation.ToEuler();
        ShowText(_yaw.Target, _yawText, Degrees(euler.y));
        ShowText(_pitch.Target, _pitchText, Degrees(euler.x));
        ShowText(_roll.Target, _rollText, Degrees(euler.z));
    }

    private int InputAxis(TextInput? input)
        => input == null ? -1 : ReferenceEquals(input, _yaw.Target) ? 0 : ReferenceEquals(input, _pitch.Target) ? 1 : ReferenceEquals(input, _roll.Target) ? 2 : -1;

    // an angle box copies degrees, a card from the row label copies the whole rotation -xlinka
    public override IGrabbable? CopyValue(TextInput input, in float3 spawnPoint)
    {
        int axis = InputAxis(input);
        if (axis < 0 || GetMemberValue() is not floatQ rotation)
            return base.CopyValue(input, spawnPoint);
        var euler = rotation.ToEuler();
        float angle = (axis == 0 ? euler.y : axis == 1 ? euler.x : euler.z) * (180f / MathF.PI);
        return ValueGrip.Spawn(World, typeof(float), angle, spawnPoint);
    }

    protected override bool TryFit(IField field, object? value, Type type, TextInput? input,
        out string path, out object? fitted, out LocaleText refusal)
    {
        int axis = InputAxis(input);
        if (axis >= 0 && FieldMath.IsNumberType(type) && GetMemberValue() is floatQ rotation)
        {
            path = MemberPath.Value ?? "";
            fitted = null;
            if (!ValueCardConversion.TryConvert(value, type, typeof(float), out var converted, out refusal))
                return false;
            var euler = rotation.ToEuler();
            float degrees = (float)converted!;
            if (!float.IsFinite(degrees))
            {
                refusal = ValueCardConversion.NotFinite;
                return false;
            }
            float angle = degrees * (MathF.PI / 180f);
            fitted = floatQ.Euler(axis == 0 ? angle : euler.y, axis == 1 ? angle : euler.x, axis == 2 ? angle : euler.z);
            return true;
        }
        return base.TryFit(field, value, type, input, out path, out fitted, out refusal);
    }

    private static string Degrees(float radians)
        => (radians * (180f / MathF.PI)).ToString("0.##", CultureInfo.InvariantCulture);

    // one angle changes, the other two come from the current rotation, not their boxes
    [SyncMethod]
    public void OnSubmitted(TextInput input, string text)
    {
        if (GetMemberValue() is not floatQ rotation)
            return;
        var euler = rotation.ToEuler();
        int axis = ReferenceEquals(input, _yaw.Target) ? 0 : ReferenceEquals(input, _pitch.Target) ? 1 : ReferenceEquals(input, _roll.Target) ? 2 : -1;
        if (axis < 0)
            return;
        float shownRadians = axis == 0 ? euler.y : axis == 1 ? euler.x : euler.z;
        float shown = shownRadians * (180f / MathF.PI);
        if (string.Equals((text ?? "").Trim(), Degrees(shownRadians), StringComparison.Ordinal))
        {
            RefreshDisplay();
            return;
        }
        var result = FieldMath.Evaluate(text, shown);
        if (!result.Ok || !float.IsFinite((float)result.Value))
        {
            RefreshDisplay();
            if (result.Error != FieldMathError.Empty && !IsReadOnly && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text ?? "", result.Ok ? new FieldMath.Result(0d, FieldMathError.NotFinite).Hint : result.Hint, RefreshDisplay);
            return;
        }
        const float DegToRad = MathF.PI / 180f;
        float yaw = euler.y, pitch = euler.x, roll = euler.z;
        float typed = (float)result.Value * DegToRad;
        if (axis == 0) yaw = typed; else if (axis == 1) pitch = typed; else roll = typed;
        SetMemberValue(floatQ.Euler(yaw, pitch, roll));
        RefreshDisplay();
    }
}
