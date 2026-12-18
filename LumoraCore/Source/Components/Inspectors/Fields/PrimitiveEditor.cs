// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

// partial numeric input like "-" or "1e" never writes, strings write per keystroke, others commit when typing ends
// undo = one edit per typing session, captured on focus, recorded on focus loss
[ComponentCategory("Utility/Inspectors")]
public class PrimitiveEditor : EditorRow
{
    private readonly SyncRef<TextInput> _input;
    // driven on each machine from the field, a driven value is never sent so one machines refresh cant land on
    // anothers typing
    // and each machine skips its own refresh while its own user types -xlinka
    private readonly FieldDrive<string> _text;

    private bool _sessionHooked;
    private bool _sessionActive;
    private object? _sessionBefore;

    private IField? _quantityOf;
    private FieldQuantity? _quantity;

    public PrimitiveEditor()
    {
        _input = new SyncRef<TextInput>(this);
        _text = new FieldDrive<string>(this) { LocalValueOnly = true };
    }

    protected override bool ShowsLocally => true;

    private bool IsLiveString => LeafType == typeof(string);

    // a string holds line breaks like a world texts lines, a number or an address never does
    public override bool TakesLineBreaks => IsLiveString;

    private bool IsNumber => FieldMath.IsNumberType(LeafType);

    // null unless the member has a unit, recomputed when the target changes
    private FieldQuantity? Quantity
    {
        get
        {
            var field = Field;
            if (!ReferenceEquals(field, _quantityOf))
            {
                _quantityOf = field;
                _quantity = FieldQuantity.Of(field);
            }
            return IsNumber ? _quantity : null;
        }
    }

    protected override void BuildUI(UIBuilder ui)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var input = InspectorLook.Input(ui, "Input",
            IsLiveString || LeafType == typeof(Uri) ? TextHorizontalAlignment.Left : TextHorizontalAlignment.Center,
            InspectorLook.AxisRule(MemberPath.Value));
        if (IsLiveString)
        {
            input.SetChangeAction(OnTyped);
        }
        else
        {
            // a click away keeps the typed value like Enter does, Escape still drops it
            input.SetSubmitAction(OnSubmitted);
            input.SubmitOnBlur.Value = true;
        }
        if (IsNumber)
        {
            input.Tip.Value = Quantity is { } quantity ? FieldMath.Tip + "\n" + quantity.Tip() : FieldMath.Tip;
        }
        _input.Target = input;
        _text.DriveTarget(input.Text);
        // state color on the input backing, driven reads magenta so its obvious why typing does nothing, writes get
        // refused while driven
        BindStateTint(input.Slot?.GetComponent<LookPlate>()?.Tint, InspectorUI.RowColor);
        ui.PopStyle();
        HookSession();
    }

    public override void OnStart()
    {
        base.OnStart();
        // session events are local so hook them on every peer, the builder only ran on the authority
        HookSession();
    }

    public override void OnDestroy()
    {
        var input = _input.Target;
        if (_sessionHooked && input != null)
        {
            input.EditingStarted -= OnEditingStarted;
            input.FocusLost -= OnFocusLost;
        }
        base.OnDestroy();
    }

    private void HookSession()
    {
        if (_sessionHooked)
            return;
        var input = _input.Target;
        if (input == null)
            return;
        _sessionHooked = true;
        input.EditingStarted += OnEditingStarted;
        input.FocusLost += OnFocusLost;
    }

    private void OnEditingStarted(TextInput input)
    {
        if (RoundsAtRest)
            ShowExact(input);
        if (!IsLiveString)
            return;
        _sessionBefore = Field?.BoxedValue;
        _sessionActive = true;
    }

    private void OnFocusLost(TextInput input, string text)
    {
        // escape or an empty blur shows the value again. a kept edit lands in OnSubmitted right after and overwrites this
        if (!IsLiveString)
            RefreshDisplay();
        if (!_sessionActive)
            return;
        _sessionActive = false;
        var field = Field;
        if (field != null && !Equals(_sessionBefore, field.BoxedValue))
            InspectorUndo.RecordEdit(this, field, _sessionBefore, field.BoxedValue);
        _sessionBefore = null;
        RefreshDisplay();
    }

    protected override void RefreshDisplay()
    {
        var input = _input.Target;
        if (input == null || input.IsDestroyed || input.IsFocused)
            return;
        ShowText(input, _text, Shown(GetMemberValue()));
    }

    private string Shown(object? value)
        => Quantity is { } quantity && value is IConvertible and not string ? quantity.Show(FieldMath.ToDouble(value), value is float)
            : RoundsAtRest ? Rounded(value) : FormatValue(value);

    // a plain float shows 3 places while nobody types in it. typing starts from the exact value and only a changed
    // value is written, so nothing ever goes back rounded
    private bool RoundsAtRest => Quantity == null && (LeafType == typeof(float) || LeafType == typeof(double));

    // what the box holds while typing, and what a submit is held against
    private string Typed(object? value) => RoundsAtRest ? FormatValue(value) : Shown(value);

    // local to the typist's machine like the rest of the box's text
    private void ShowExact(TextInput input)
    {
        string exact = FormatValue(GetMemberValue());
        if (input.IsDestroyed || string.Equals(input.Text.Value, exact, StringComparison.Ordinal))
            return;
        if (_text.IsLinkValid && ReferenceEquals(_text.Target, input.Text))
            _text.SetValue(exact);
        else if (World?.IsAuthority == true)
            input.Text.Value = exact;
        else
            return;
        input.SelectRange(exact.Length, exact.Length);
    }

    internal static string Rounded(object? value) => value switch
    {
        float f => Round(f, f.ToString("R", CultureInfo.InvariantCulture)),
        double d => Round(d, d.ToString("R", CultureInfo.InvariantCulture)),
        _ => FormatValue(value),
    };

    // tiny values keep 3 figures so 0.0004 never reads as 0
    private static string Round(double value, string exact)
    {
        if (!double.IsFinite(value) || value == 0d)
            return exact;
        double size = System.Math.Abs(value);
        if (size >= 1e7)
            return exact;
        if (size < 0.001)
            return value.ToString("G3", CultureInfo.InvariantCulture);
        string shown = System.Math.Round(value, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.InvariantCulture);
        return shown == "-0" ? "0" : shown;
    }

    // live per-keystroke write for string members, undo is handled by the session hooks
    [SyncMethod]
    public void OnTyped(TextInput input, string text)
    {
        if (!IsLiveString)
            return;
        SetMemberValueSilent(text);
    }

    [SyncMethod]
    public void OnSubmitted(TextInput input, string text)
    {
        var leafType = LeafType;
        if (leafType == null)
            return;
        if (FieldMath.IsNumberType(leafType))
        {
            SubmitNumber(input, text, leafType);
            return;
        }
        if (TryParse(text, leafType, out object? parsed))
            SetMemberValue(parsed);
        RefreshDisplay(); // snap the text back to the canonical value either way
    }

    // text matching the shown value writes nothing, a units display can round and writing that back trims the value
    // a field marked with a quantity reads units too, 5cm or 2 min, and a plain number or math goes the usual way in
    // the unit the field stores
    private void SubmitNumber(TextInput input, string text, Type leafType)
    {
        object? current = GetMemberValue();
        if (string.Equals((text ?? "").Trim(), Typed(current), StringComparison.Ordinal))
        {
            RefreshDisplay();
            return;
        }
        var quantity = Quantity;
        bool converted = quantity != null && !IsPlainNumber(text) && quantity.TryRead(text, out double stored)
            ? FieldMath.TryFit(stored, leafType, out object? value, out var result)
            : FieldMath.TryConvert(text, leafType, current, out value, out result);
        if (!converted)
        {
            RefreshDisplay();
            if (result.Error != FieldMathError.Empty && !IsReadOnly && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text ?? "", HintFor(quantity, result, current), RefreshDisplay);
            return;
        }
        if (!Equals(value, current))
            SetMemberValue(value);
        RefreshDisplay();
    }

    private static bool IsPlainNumber(string? text)
        => double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    // an unknown name on a field with units is most likely a unit it doesn't have
    internal static string HintFor(FieldQuantity? quantity, FieldMath.Result result, object? current)
        => quantity != null && result.Error is FieldMathError.UnknownName or FieldMathError.Syntax
            ? quantity.Hint(FieldMath.ToDouble(current))
            : result.Hint;

    internal static string FormatValue(object? value)
        => value switch
        {
            null => "",
            // the shortest text that reads back as the same number, so 0.0004 never shows as 0
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };

    internal static bool TryParse(string text, Type type, out object? value)
    {
        value = null;
        text = text?.Trim() ?? "";
        try
        {
            if (type == typeof(string)) { value = text; return true; }
            if (type == typeof(Uri)) { value = string.IsNullOrEmpty(text) ? null : new Uri(text, UriKind.RelativeOrAbsolute); return true; }
            if (type.IsEnum) { return Enum.TryParse(type, text, ignoreCase: true, out value!); }
            if (FieldMath.IsNumberType(type)) { return FieldMath.TryConvert(text, type, null, out value, out _); }
            value = Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
