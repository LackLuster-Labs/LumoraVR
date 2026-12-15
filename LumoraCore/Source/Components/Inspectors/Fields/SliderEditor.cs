// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Helio.UI;
using Lumora.Core;

namespace Lumora.Core.Components;

// typed values take math, Enter or focus loss commits and Escape reverts, integer sliders use the range text
// format and whole values
// clamped to the range unless Soft lets a typed value past it
[ComponentCategory("Utility/Inspectors")]
public class SliderEditor : EditorRow
{
    public readonly Sync<float> Min;
    public readonly Sync<float> Max;
    public readonly Sync<bool> WholeNumbers;
    public readonly Sync<string> Format;
    // a typed number may go past the slider's ends, the handle just rests at the nearer end
    public readonly Sync<bool> Soft;

    private readonly SyncRef<Slider> _slider;
    private readonly SyncRef<TextInput> _valueInput;
    // box text and slider place are driven per machine, a field a drive moves every frame like a face part on a shape
    // shows on each machine from its own copy and sends nothing -xlinka
    private readonly FieldDrive<string> _valueText;
    private readonly FieldDrive<float> _sliderValue;

    private IField? _quantityOf;
    private FieldQuantity? _quantity;
    private const int WeightPreviewHz = 20;
    private long _lastWeightPreview = -1;
    private bool _weightQueued;

    private const float ValueWidth = 64f;
    private const float QuantityValueWidth = 84f;

    public SliderEditor()
    {
        Min = new Sync<float>(this, 0f);
        Max = new Sync<float>(this, 1f);
        WholeNumbers = new Sync<bool>(this, false);
        Format = new Sync<string>(this, "");
        Soft = new Sync<bool>(this, false);
        _slider = new SyncRef<Slider>(this);
        _valueInput = new SyncRef<TextInput>(this);
        _valueText = new FieldDrive<string>(this) { LocalValueOnly = true };
        _sliderValue = new FieldDrive<float>(this) { LocalValueOnly = true };
    }

    protected override bool ShowsLocally => true;

    protected override void BuildUI(UIBuilder ui)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        _slider.Target = ui.Slider(ReadFloat(), Min.Value, Max.Value, OnSlid);
        _sliderValue.DriveTarget(_slider.Target.Value);
        ui.PopStyle();

        var quantity = Quantity;
        float width = quantity != null ? QuantityValueWidth : ValueWidth;
        ui.PushStyle();
        ui.MinWidth(width);
        ui.PreferredWidth(width);
        ui.FlexibleWidth(0f);
        var input = InspectorUI.CreateTextInput(ui, "Value", TextHorizontalAlignment.Center);
        input.SetSubmitAction(OnTyped);
        input.SubmitOnBlur.Value = true;
        input.Tip.Value = quantity != null ? FieldMath.Tip + "\n" + quantity.Tip() : FieldMath.Tip;
        input.FocusLost += OnFocusLost;
        _valueInput.Target = input;
        _valueText.DriveTarget(input.Text);
        BindStateTint(input.Slot?.GetComponent<Image>()?.Tint, InspectorUI.RowColor);
        ui.PopStyle();
    }

    public override void OnStart()
    {
        base.OnStart();
        // local event, hooked on every peer, the builder only ran on one
        if (_valueInput.Target is { IsDestroyed: false } input)
        {
            input.FocusLost -= OnFocusLost;
            input.FocusLost += OnFocusLost;
        }
    }

    public override void OnDestroy()
    {
        if (_valueInput.Target is { } input)
            input.FocusLost -= OnFocusLost;
        base.OnDestroy();
    }

    // escape or an empty blur shows the value again, a kept edit lands in OnTyped
    private void OnFocusLost(TextInput input, string text) => RefreshDisplay();

    // stagger by mesh so the rows of one face redraw together without rebuilding every face at once -xlinka
    protected override void OnFieldChanged(IChangeable element)
    {
        if (!IsDestroyed && element is Sync<float> { Parent: SyncFieldList<float> weights }
            && weights.Parent is SkinnedMeshRenderer mesh && ReferenceEquals(weights, mesh.BlendShapeWeights)
            && World is { Time.Delta: > 0 } world
            && _slider.Target?.Pushed.Value != true && _valueInput.Target?.IsFocused != true)
        {
            if (_weightQueued)
                return;
            double tick = world.Time.TotalTime * WeightPreviewHz + (mesh.ReferenceID.GetHashCode() & 255) / 256.0;
            if ((long)tick == _lastWeightPreview)
            {
                _weightQueued = true;
                world.RunInSeconds((float)((_lastWeightPreview + 1 - tick) / WeightPreviewHz), FlushWeight);
                return;
            }
            _lastWeightPreview = (long)tick;
        }
        base.OnFieldChanged(element);
    }

    private void FlushWeight()
    {
        _weightQueued = false;
        if (!IsDestroyed && TargetMember.Target is IChangeable field)
            OnFieldChanged(field);
    }

    protected override void RefreshDisplay()
    {
        float value = ReadFloat();
        var slider = _slider.Target;
        if (slider != null && !slider.IsDestroyed)
        {
            if (_sliderValue.IsLinkValid && ReferenceEquals(_sliderValue.Target, slider.Value))
                _sliderValue.SetValue(value);
            else if (World?.IsAuthority == true && MathF.Abs(slider.Value.Value - value) > 1e-5f)
                slider.Value.Value = value;
        }
        ShowText(_valueInput.Target, _valueText, Shown(value));
    }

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
            return FieldMath.IsNumberType(LeafType) ? _quantity : null;
        }
    }

    private string Shown(float value)
    {
        if (Quantity is { } quantity)
            return quantity.Show(value, single: true);
        string format = string.IsNullOrEmpty(Format.Value) ? (WholeNumbers.Value ? "0" : "R") : Format.Value;
        try { return value.ToString(format, CultureInfo.InvariantCulture); }
        catch (FormatException) { return value.ToString("R", CultureInfo.InvariantCulture); }
    }

    private float ReadFloat()
    {
        var value = GetMemberValue();
        try { return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture); }
        catch { return 0f; }
    }

    [SyncMethod]
    public void OnSlid(Slider slider, float value)
    {
        var leafType = LeafType;
        if (leafType == null)
            return;
        // a held field doesn't follow the hand, the handle goes back to what holds it
        if (IsReadOnly)
        {
            RefreshDisplay();
            return;
        }
        if (WholeNumbers.Value)
            value = MathF.Round(value);
        try { SetMemberValue(Convert.ChangeType(value, leafType, CultureInfo.InvariantCulture)); }
        catch { }
    }

    // text that still matches the shown value writes nothing, visiting a field never trims it
    [SyncMethod]
    public void OnTyped(TextInput input, string text)
    {
        var leafType = LeafType;
        if (leafType == null || !FieldMath.IsNumberType(leafType))
            return;
        object? current = GetMemberValue();
        if (string.Equals((text ?? "").Trim(), Shown(ReadFloat()), StringComparison.Ordinal))
        {
            RefreshDisplay();
            return;
        }
        var quantity = Quantity;
        bool plain = double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        bool converted = quantity != null && !plain && quantity.TryRead(text, out double stored)
            ? FieldMath.TryFit(stored, leafType, out object? typed, out var result)
            : FieldMath.TryConvert(text, leafType, current, out typed, out result);
        if (!converted)
        {
            RefreshDisplay();
            if (result.Error != FieldMathError.Empty && !IsReadOnly && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text ?? "", PrimitiveEditor.HintFor(quantity, result, current), RefreshDisplay);
            return;
        }
        float value;
        try { value = Convert.ToSingle(typed, CultureInfo.InvariantCulture); }
        catch { RefreshDisplay(); return; }
        if (!Soft.Value)
            value = System.Math.Clamp(value, MathF.Min(Min.Value, Max.Value), MathF.Max(Min.Value, Max.Value));
        if (WholeNumbers.Value)
            value = MathF.Round(value);
        try
        {
            var written = Convert.ChangeType(value, leafType, CultureInfo.InvariantCulture);
            if (!Equals(written, current))
                SetMemberValue(written);
        }
        catch { }
        RefreshDisplay();
    }
}
