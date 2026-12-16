// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class PoseModeWidgetPreset : ToggleWidgetPreset
{
    public const float CardHeight = 54f;

    // title line strip, the first two cells are the balls and the keep button, then one cell per pose - xlinka
    private const float ChipWidth = 22f;
    private const float ChipGap = 3f;
    private const int Lead = 2;
    // a narrower card keeps the title and the line under it only -xlinka
    private const float StripFrom = 270f;
    private const long NoteMs = 2500;

    private readonly SettingsChip?[] _numbers = new SettingsChip?[PoseMemory.Count];
    private SettingsChip? _keep;
    private Image? _keepGlyph;
    private SettingsChip? _eye;
    private Image? _eyeGlyph;
    private Slot? _strip;
    private bool _choosing;
    private int _painted = -1;

    protected override string Title => "Widget.PoseMode.Title".AsLocale("Pose mode").Resolve();
    protected override string? Icon => "pose";
    protected override color IconTint => ActionColour.Of(ActionColour.Pose);
    protected override bool StateLine => true;

    private static bool Noting => PoseMode.NotedNumber > 0 && Environment.TickCount64 - PoseMode.NotedAtMs < NoteMs;

    protected override int StateRevision
        => (int)PoseMode.Refusal | ((Engine.Current?.InputInterface?.IsVRActive == true) ? 16 : 0) | (_choosing ? 32 : 0)
           | (Noting ? 64 | (PoseMode.NotedNumber << 8) | (PoseMode.NotedKeep ? 1 << 7 : 0) : 0)
           | (PoseMode.BallsHidden ? 1 << 12 : 0);

    protected override bool Value
    {
        get => PoseMode.Enabled;
        set => PoseMode.SetEnabled(value);
    }

    protected override string StateText(bool on)
    {
        if (on && _choosing)
            return "Widget.PoseMode.PickNumber".AsLocale("Pick a number to save this pose to").Resolve();
        if (Noting)
        {
            int number = PoseMode.NotedNumber;
            return (PoseMode.NotedKeep
                ? "Widget.PoseMode.Kept".AsLocale("Saved as pose {0}", number)
                : "Widget.PoseMode.Recalled".AsLocale("Pose {0} on", number)).Resolve();
        }
        if (on && PoseMode.BallsHidden)
            return "Widget.PoseMode.BallsHidden".AsLocale("Balls hidden, the eye shows them again").Resolve();
        if (on)
        {
            return (Engine.Current?.InputInterface?.IsVRActive == true
                ? "Widget.PoseMode.GrabBalls".AsLocale("Grab the balls to move your legs")
                : "Widget.PoseMode.DragBalls".AsLocale("Drag the balls, hold E to turn one")).Resolve();
        }
        return Words(PoseMode.Refusal).Resolve();
    }

    internal static LocaleText Words(PoseRefusal refusal) => refusal switch
    {
        PoseRefusal.NoWorld => WidgetLocale.NoWorld,
        PoseRefusal.NoAvatar => "Widget.PoseMode.NoAvatar".AsLocale("Wear an avatar first"),
        PoseRefusal.NotHumanoid => "Widget.PoseMode.NotHumanoid".AsLocale("This body can't be posed yet"),
        PoseRefusal.Seated => "Widget.PoseMode.Seated".AsLocale("Stand up first"),
        PoseRefusal.Calibrating => "Widget.PoseMode.Calibrating".AsLocale("Finish calibration first"),
        _ => "Widget.PoseMode.TurnOn".AsLocale("Lie down, sit or kneel anywhere"),
    };

    protected override void Build(Widget widget, Slot root)
    {
        base.Build(widget, root);
        _strip = null;
        _keep = null;
        _keepGlyph = null;
        _eye = null;
        _eyeGlyph = null;
        Array.Clear(_numbers);
        _painted = -1;
        if (IconOnly)
            return;
        int cells = PoseMemory.Count + Lead;
        float width = cells * ChipWidth + (cells - 1) * ChipGap;
        _strip = SettingsUI.Child(root, "Memory", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-Pad - width, -1f), new float2(-Pad, 21f));
        for (int i = 0; i < cells; i++)
        {
            float left = i * (ChipWidth + ChipGap);
            var cell = SettingsUI.Child(_strip, i == 0 ? "Balls" : i == 1 ? "Keep" : "Pose" + (i - Lead + 1), float2.Zero, new float2(0f, 1f),
                new float2(left, 0f), new float2(left + ChipWidth, 0f));
            var chip = SettingsChip.Build(cell, SemiboldFont, DashTheme.FontSmall, DashTheme.RadiusControl);
            if (i == 0)
            {
                chip.Text.Content.Value = string.Empty;
                _eyeGlyph = Glyph(cell, "eye");
                chip.Button.Clicked += (_, _) =>
                {
                    if (PoseMode.Enabled)
                        PoseMode.HideBalls(!PoseMode.BallsHidden);
                    _painted = -1;
                    Poll();
                };
                _eye = chip;
                continue;
            }
            if (i == 1)
            {
                chip.Text.Content.Value = string.Empty;
                _keepGlyph = Glyph(cell, "save");
                chip.Button.Clicked += (_, _) =>
                {
                    _choosing = PoseMode.Enabled && !_choosing;
                    _painted = -1;
                    Poll();
                };
                _keep = chip;
                continue;
            }
            int number = i - Lead + 1;
            chip.Text.Content.Value = number.ToString(CultureInfo.InvariantCulture);
            chip.Button.Clicked += (_, _) => Pick(number);
            _numbers[number - 1] = chip;
        }
        PaintStrip();
    }

    private static Image Glyph(Slot cell, string icon)
    {
        var slot = SettingsUI.Child(cell, "Glyph", float2.Zero, float2.One, new float2(5f, 4f), new float2(-5f, -4f));
        var picture = slot.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        return image;
    }

    // a number keeps the pose while choosing, otherwise puts its pose on, pose mode and all -xlinka
    private void Pick(int number)
    {
        if (_choosing)
        {
            _choosing = false;
            if (PoseMode.Enabled)
                PoseMode.Keep(number);
        }
        else if (PoseMemory.Has(number))
        {
            PoseMode.Recall(number);
        }
        _painted = -1;
        Poll();
    }

    protected override void Poll()
    {
        if (_choosing && !PoseMode.Enabled)
            _choosing = false;
        base.Poll();
        PaintStrip();
    }

    private void PaintStrip()
    {
        if (_strip == null || _strip.IsDestroyed || _keep == null)
            return;
        float width = Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        bool roomy = width <= 1f || width >= StripFrom;
        bool on = PoseMode.Enabled;
        bool editing = WidgetPanel.EditMode;
        int filled = 0;
        for (int i = 0; i < PoseMemory.Count; i++)
        {
            if (PoseMemory.Has(i + 1))
                filled |= 1 << i;
        }
        bool away = on && PoseMode.BallsHidden;
        int revision = (roomy ? 1 : 0) | (on ? 2 : 0) | (_choosing ? 4 : 0) | (editing ? 8 : 0) | (filled << 4) | (away ? 1 << 12 : 0);
        if (revision == _painted)
            return;
        _painted = revision;
        SetActive(_strip, roomy);

        if (_eye != null)
        {
            var hue = ActionColour.Of(ActionColour.Pose);
            if (!on)
                _eye.SetPaint(DashTheme.Field, DashTheme.Field, DashTheme.Outline, DashTheme.TextMuted);
            else if (away)
                _eye.SetPaint(DashTheme.Field, DashTheme.SurfaceHover, hue, DashTheme.TextMuted, DashTheme.OutlineWidth * 2f);
            else
                _eye.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.Text);
            _eye.SetInteractable(!editing);
            if (_eyeGlyph != null && !_eyeGlyph.IsDestroyed)
            {
                var look = !on || away ? DashTheme.TextMuted.WithAlpha(0.5f) : DashTheme.GlyphInk(hue);
                if (!_eyeGlyph.Tint.Value.Equals(look))
                    _eyeGlyph.Tint.Value = look;
            }
        }

        var keepHue = ActionColour.Of(ActionColour.Keep);
        if (!on)
            _keep.SetPaint(DashTheme.Field, DashTheme.Field, DashTheme.Outline, DashTheme.TextMuted);
        else if (_choosing)
            _keep.SetPaint(keepHue, keepHue, keepHue, WidgetScreen.OnFill(keepHue));
        else
            _keep.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.Text);
        // a dead chip still takes its click, it would fall through to the card and turn pose mode off -xlinka
        _keep.SetInteractable(!editing);
        if (_keepGlyph != null && !_keepGlyph.IsDestroyed)
        {
            var ink = !on ? DashTheme.TextMuted.WithAlpha(0.5f) : _choosing ? WidgetScreen.OnFill(keepHue) : DashTheme.GlyphInk(keepHue);
            if (!_keepGlyph.Tint.Value.Equals(ink))
                _keepGlyph.Tint.Value = ink;
        }

        for (int i = 0; i < PoseMemory.Count; i++)
        {
            var chip = _numbers[i];
            if (chip == null)
                continue;
            bool has = (filled & (1 << i)) != 0;
            if (_choosing)
                chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, keepHue, DashTheme.Text, DashTheme.OutlineWidth * 2f);
            else if (has)
                chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.Text);
            else
                chip.SetPaint(DashTheme.Field, DashTheme.Field, DashTheme.Outline, DashTheme.TextMuted);
            chip.SetInteractable(!editing);
        }
        Repaint();
    }
}
