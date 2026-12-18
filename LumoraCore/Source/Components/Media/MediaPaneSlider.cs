// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// the volumes slider lying down. the travel is the knobs centre so a press lands where the knob goes
internal sealed class MediaPaneSlider
{
    public const float Knob = 20f;
    private const float Line = 6f;

    public readonly Slider Slider;

    private readonly RoundedPanel _fill;
    private readonly RoundedPanel _knob;
    private bool _writing;

    public bool Held => Slider.Pushed.Value;

    public MediaPaneSlider(Slot host, float value, in color hue, Action<Slider, float>? changed)
    {
        var travel = SettingsUI.Fill(host, "Slider", Knob * 0.5f, 0f, Knob * 0.5f, 0f);
        Slider = travel.AttachComponent<Slider>();
        Slider.Value.Value = Clamp01(value);
        Slider.HitOutset.Value = 8f;
        var track = SettingsUI.Child(travel, "Track", new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(-Knob * 0.5f, -Line * 0.5f), new float2(Knob * 0.5f, Line * 0.5f));
        SettingsUI.Panel(track, MediaLook.Track, color.Transparent, Line * 0.5f);
        var reach = SettingsUI.Child(travel, "Reach", new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(0f, -Line * 0.5f), new float2(0f, Line * 0.5f));
        var filled = SettingsUI.Child(reach, "Fill", float2.Zero, new float2(Clamp01(value), 1f), new float2(-Knob * 0.5f, 0f), float2.Zero);
        _fill = SettingsUI.Panel(filled, hue, color.Transparent, Line * 0.5f);
        Slider.FillMaxAnchor.DriveTarget(SettingsUI.Rect(filled).AnchorMax);
        var knob = SettingsUI.Child(travel, "Knob", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(-Knob, -Knob) * 0.5f, new float2(Knob, Knob) * 0.5f);
        _knob = SettingsUI.Panel(knob, color.White, hue, Knob * 0.5f);
        _knob.OutlineThickness.Value = 5f;
        Slider.HandleMinAnchor.DriveTarget(SettingsUI.Rect(knob).AnchorMin);
        Slider.HandleMaxAnchor.DriveTarget(SettingsUI.Rect(knob).AnchorMax);
        Slider.UpdateHandleDrives();
        if (changed != null)
            Slider.ValueChanged += (slider, at) =>
            {
                if (!_writing)
                    changed(slider, at);
            };
    }

    // for a sync method the press has to reach, the slider keeps it by name
    public void Bind(Action<Slider, float> action) => Slider.SetAction(action);

    public void Show(float value)
    {
        value = Clamp01(value);
        if (Held || MathF.Abs(Slider.Value.Value - value) <= 0.005f)
            return;
        _writing = true;
        Slider.Value.Value = value;
        Slider.UpdateHandleDrives();
        _writing = false;
    }

    public void Paint(in color hue, bool can)
    {
        if (Slider.Interactable.Value != can)
            Slider.Interactable.Value = can;
        var ink = can ? hue : MediaLook.Faint;
        SettingsUI.SetFill(_fill, ink);
        if (!_knob.OutlineColor.Value.Equals(ink))
            _knob.OutlineColor.Value = ink;
        SettingsUI.SetFill(_knob, can ? color.White : MediaLook.Dim);
    }

    private static float Clamp01(float value)
        => float.IsNaN(value) ? 0f : value < 0f ? 0f : value > 1f ? 1f : value;
}
