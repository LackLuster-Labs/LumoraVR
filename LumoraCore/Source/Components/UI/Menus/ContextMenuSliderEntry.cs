// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.UI;

// a ring entry that opens the value dial instead of pressing, the dial writes Value between Min and Max.
// goes anywhere a ContextMenuEntry goes, under an Opens branch or pinned to the root - xlinka
[ComponentCategory("UI/Context Menu")]
public sealed class ContextMenuSliderEntry : ContextMenuEntry
{
    public readonly Sync<float> Value;
    public readonly Sync<float> Min;
    public readonly Sync<float> Max;
    // 0 turns smooth, anything else lands on Min plus whole steps - xlinka
    public readonly Sync<float> Step;
    public readonly Sync<float> DefaultValue;

    private float _turnedTo = float.NaN;
    private float _turnedValue;
    private float _formattedValue = float.NaN;
    private float _formattedMin = float.NaN;
    private float _formattedMax = float.NaN;
    private float _formattedStep = float.NaN;
    private string? _reading;
    private (string Low, string High)? _ends;

    public ContextMenuSliderEntry()
    {
        Value = new Sync<float>(this, 0f);
        Min = new Sync<float>(this, 0f);
        Max = new Sync<float>(this, 1f);
        Step = new Sync<float>(this, 0f);
        DefaultValue = new Sync<float>(this, 0f);
    }

    public override ContextMenuItem ToMenuItem()
    {
        var item = base.ToMenuItem();
        item.OnButton = null;
        item.KeepsOpen = true;
        item.ReadValue = Read;
        item.WriteValue = Write;
        Shape(item);
        var shown = item.Refresh;
        item.Refresh = it =>
        {
            bool changed = shown?.Invoke(it) ?? false;
            // a slider has no branch of its own, an Opens left on it does nothing here - xlinka
            if (it.OpensPage)
            {
                it.OpensPage = false;
                it.OpensKey = null;
                changed = true;
            }
            bool usable = it.IsEnabled && !IsDestroyed && Enabled.Value;
            if (it.IsEnabled != usable)
            {
                it.IsEnabled = usable;
                changed = true;
            }
            if (!IsDestroyed && Shape(it))
                changed = true;
            return changed;
        };
        item.Refresh(item);
        return item;
    }

    // share of the way from Min to Max, the dial runs 0 to 1. a range with no width reads 0 - xlinka
    public float Normalised(float value)
    {
        float span = Max.Value - Min.Value;
        if (!float.IsFinite(span) || MathF.Abs(span) < 1e-9f)
            return 0f;
        float share = (value - Min.Value) / span;
        return float.IsFinite(share) ? System.Math.Clamp(share, 0f, 1f) : 0f;
    }

    public float ValueAt(float share)
    {
        float min = Min.Value;
        float max = Max.Value;
        if (!float.IsFinite(min) || !float.IsFinite(max))
            return Value.Value;
        share = float.IsFinite(share) ? System.Math.Clamp(share, 0f, 1f) : 0f;
        float value = min + (max - min) * share;
        float step = Step.Value;
        if (step > 0f && float.IsFinite(step))
        {
            value = min + MathF.Round((value - min) / step) * step;
            // whole steps in floats still come out as 0.70000005, round to what the step can show - xlinka
            int places = StepPlaces(min, step);
            if (places < MostPlaces)
                value = MathF.Round(value, places);
        }
        return System.Math.Clamp(value, MathF.Min(min, max), MathF.Max(min, max));
    }

    // the knob stays where this machine last turned it while the value is still the step that turn landed on. the
    // wheel adds 2% to what it reads, read back the snapped value and a step wider than that never moves - xlinka
    private float Read()
    {
        if (IsDestroyed)
            return 0f;
        return !float.IsNaN(_turnedTo) && Value.Value == _turnedValue ? _turnedTo : Normalised(Value.Value);
    }

    // a driven value belongs to whatever drives it, the dial leaves it be like a refused write - xlinka
    private void Write(float share)
    {
        if (IsDestroyed || !Enabled.Value || !Interactable.Value || Value.IsDriven)
            return;
        float value = ValueAt(share);
        if (value != Value.Value)
        {
            var world = World;
            using (world?.DataModelPermissions?.EnterGivenControlUse(this, world.LocalUser) ?? default)
            {
                try
                {
                    Value.Value = value;
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        if (Value.Value == value)
        {
            _turnedTo = float.IsFinite(share) ? System.Math.Clamp(share, 0f, 1f) : 0f;
            _turnedValue = value;
        }
    }

    // 0 to 1 reads as a percent like any other dial, a range of its own shows its real number and ends - xlinka
    private bool Shape(ContextMenuItem item)
    {
        float min = Min.Value, max = Max.Value, value = Value.Value, step = Step.Value;
        bool plain = min == 0f && max == 1f;
        if (plain)
        {
            _reading = null;
            _ends = null;
            _formattedValue = float.NaN;
        }
        else if (value != _formattedValue || min != _formattedMin || max != _formattedMax || step != _formattedStep)
        {
            _formattedValue = value;
            _formattedMin = min;
            _formattedMax = max;
            _formattedStep = step;
            int places = StepPlaces(min, step);
            bool stepped = step > 0f && float.IsFinite(step);
            _reading = Format(value, places, trim: !stepped);
            _ends = (Format(min, places, trim: true), Format(max, places, trim: true));
        }
        float fallback = Normalised(DefaultValue.Value);
        bool changed = item.Reading != _reading || !Equals(item.Ends, _ends) || item.DefaultValue != fallback;
        item.Reading = _reading;
        item.Ends = _ends;
        item.DefaultValue = fallback;
        return changed;
    }

    private const int MostPlaces = 4;

    private static int Places(float number)
    {
        for (int places = 0; places < MostPlaces; places++)
        {
            float scaled = number * MathF.Pow(10f, places);
            if (MathF.Abs(scaled - MathF.Round(scaled)) < 1e-3f)
                return places;
        }
        return MostPlaces;
    }

    // a range starting at 0.05 in steps of 0.1 lands on 0.15 so the start counts too. smooth shows up to two - xlinka
    private static int StepPlaces(float min, float step)
        => step > 0f && float.IsFinite(step) ? System.Math.Max(Places(step), float.IsFinite(min) ? Places(min) : 0) : 2;

    // a stepped reading keeps its decimals so it holds still while turned, ends and smooth ones drop trailing zeros - xlinka
    private static string Format(float value, int places, bool trim)
    {
        if (!float.IsFinite(value))
            return "-";
        string format = trim ? "0." + new string('#', System.Math.Max(2, places)) : "F" + places;
        string said = value.ToString(format);
        // a rounded -0 prints its sign - xlinka
        return said.TrimStart('-').Trim('0', '.', ',').Length == 0 ? 0f.ToString(format) : said;
    }
}
