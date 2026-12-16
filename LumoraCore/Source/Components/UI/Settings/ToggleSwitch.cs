// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// no state, the row is recycled as the list scrolls and a latched value would show on the next item -xlinka
internal sealed class ToggleSwitch
{
    public const float TrackWidth = 44f;
    public const float TrackHeight = 24f;
    public const float StateGap = 12f;
    public const float StateWidth = 46f;
    public const float Width = TrackWidth + StateGap + StateWidth;
    private const float KnobSize = 18f;
    private const float KnobMargin = 3f;
    private const float InheritedAlpha = 0.30f;
    private const float InheritedHoverAlpha = 0.45f;
    private const float InheritedOutlineAlpha = 0.55f;

    private readonly RoundedPanel _track;
    private readonly RoundedPanel _knob;
    private readonly RectTransform _knobRect;
    private readonly Text _state;

    private ToggleSwitch(RoundedPanel track, RoundedPanel knob, RectTransform knobRect, Text state)
    {
        _track = track;
        _knob = knob;
        _knobRect = knobRect;
        _state = state;
    }

    private static readonly color Off = DashTheme.SurfaceHover;
    private static readonly color OffKnob = BigPaint.RowWord;

    // anchors to host's left edge, vertically centred
    public static ToggleSwitch Build(Slot host, IAssetProvider<FontSet>? font, bool worded = true)
    {
        var trackSlot = SettingsUI.Child(host, "Track",
            new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(0f, -TrackHeight * 0.5f), new float2(TrackWidth, TrackHeight * 0.5f));
        // RoundedPanel clamps the radius to half the short side, so half-height is a true pill
        var track = SettingsUI.Panel(trackSlot, DashTheme.Field, DashTheme.Outline, TrackHeight * 0.5f);

        var knobSlot = SettingsUI.Child(trackSlot, "Knob",
            new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(KnobMargin, -KnobSize * 0.5f), new float2(KnobMargin + KnobSize, KnobSize * 0.5f));
        var knob = SettingsUI.Panel(knobSlot, DashTheme.OnAccent, color.Transparent, KnobSize * 0.5f);

        var state = SettingsUI.Label(host, "State", font, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(0f, 1f),
            new float2(TrackWidth + StateGap, 0f), new float2(TrackWidth + StateGap + StateWidth, 0f));

        if (!worded)
            state.Slot.ActiveSelf.Value = false;

        return new ToggleSwitch(track, knob, SettingsUI.Rect(knobSlot), state);
    }

    public void SetValue(bool on, bool interactable)
    {
        SettingsUI.SetPaint(_track, on && interactable ? DashTheme.Accent : Off, on && interactable ? DashTheme.Accent : BigPaint.CardRim);
        SettingsUI.SetFill(_knob, !interactable ? DashTheme.TextMuted : on ? DashTheme.OnAccent : OffKnob);

        float left = on ? TrackWidth - KnobMargin - KnobSize : KnobMargin;
        SettingsUI.SetOffsets(_knobRect,
            new float2(left, -KnobSize * 0.5f), new float2(left + KnobSize, KnobSize * 0.5f));

        ListingStyle.SetText(_state, (on ? "Settings.Toggle.On".AsLocale("On") : "Settings.Toggle.Off".AsLocale("Off")).Resolve());
        ListingStyle.SetTextColor(_state, interactable ? DashTheme.TextDim : DashTheme.TextMuted);
    }

    // solid = the hosts choice. faded = the world modes. forced = grey, no press can change it -xlinka
    public void SetVerdict(bool allowed, bool solid, bool forced, bool hovered, string word)
    {
        color tone = allowed ? DashTheme.Positive : DashTheme.Negative;
        color fill;
        color outline;
        color knob;
        color text;
        if (forced)
        {
            fill = DashTheme.Field;
            outline = DashTheme.Outline;
            knob = DashTheme.TextMuted;
            text = DashTheme.TextMuted;
        }
        else if (solid)
        {
            fill = hovered ? (allowed ? DashTheme.PositiveHover : DashTheme.NegativeHover) : tone;
            outline = tone;
            knob = DashTheme.OnAccent;
            text = tone;
        }
        else
        {
            fill = tone.WithAlpha(hovered ? InheritedHoverAlpha : InheritedAlpha);
            outline = tone.WithAlpha(InheritedOutlineAlpha);
            knob = DashTheme.Text;
            text = DashTheme.TextDim;
        }
        SettingsUI.SetPaint(_track, fill, outline);
        SettingsUI.SetFill(_knob, knob);

        bool right = allowed && !forced;
        float left = right ? TrackWidth - KnobMargin - KnobSize : KnobMargin;
        SettingsUI.SetOffsets(_knobRect,
            new float2(left, -KnobSize * 0.5f), new float2(left + KnobSize, KnobSize * 0.5f));

        ListingStyle.SetText(_state, word);
        ListingStyle.SetTextColor(_state, text);
    }
}
