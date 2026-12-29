// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Feedback;

// every change of step, kind, picture or size builds the view again from the draft. positions count down from the top
// left of the column, the body spans the window so it scrolls from anywhere and its bar sits on the window's edge
public sealed partial class FeedbackScreen
{
    private sealed record Chip(string Field, string Value, Button Button, StateTint Tint, Text Words);

    private readonly List<(string Field, TextInput Input)> _inputs = new();
    private readonly List<Chip> _chips = new();
    private readonly List<(Func<bool> On, ToggleFace Face)> _ticks = new();
    // fields a press of Next or Send found empty, "" = the title. outlined red till something goes in them
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    // set by a refused Next or Send: the body scrolls so the first marked field shows, when it's out of sight
    private bool _showMissing;
    private float? _missingTop, _missingBottom, _scrollTo;
    private Slot? _rows;
    private Text? _progressText;
    private DashScrollbar? _scrollbar;
    private DashScrollbar? _logScrollbar;
    private float _y;
    private float _bodyTop;

    private void Show()
    {
        if (_content == null || IsDestroyed)
            return;
        // text under an inactive slot never gets laid out, so a hidden or not yet sized window builds when it shows
        if (!Slot.IsActive || _size.x <= 0f)
        {
            _relayout = true;
            return;
        }
        Collect();
        if (_page is { IsDestroyed: false } old)
            old.Destroy();
        _page = SettingsUI.Fill(_content, "View");
        _view = SettingsUI.Child(_page, "Column", new float2(0.5f, 0f), new float2(0.5f, 1f), new float2(-_wide * 0.5f, 0f),
            new float2(_wide * 0.5f, 0f));
        _inputs.Clear();
        _chips.Clear();
        _ticks.Clear();
        _rows = null;
        _missingTop = _missingBottom = null;
        _progressText = null;
        _scrollbar = null;
        _logScrollbar = null;
        switch (_step)
        {
            case Step.Write:
            case Step.Sending when _before == Step.Write:
                ShowWrite();
                break;
            case Step.Extras:
            case Step.Sending:
                ShowExtras();
                break;
            case Step.Sent:
                ShowSent();
                break;
            case Step.Log:
                ShowLog();
                break;
            case Step.Pick:
                ShowPick();
                break;
            default:
                ShowGate();
                break;
        }
        PaintChips();
        ShowClose();
        _showMissing = false;
    }

    // where a marked field sits in the body, the first one counts
    private void Seen(string id, float top, float bottom)
    {
        if (_missingTop == null && _missing.Contains(id))
        {
            _missingTop = top;
            _missingBottom = bottom;
        }
    }

    // the log page leaves by Back, the window's close there would bin the whole draft with it -xlinka
    private void ShowClose()
    {
        if (InMenu)
            return;
        bool shown = _step != Step.Log;
        Dashboard.Of(Slot)?.WindowOf(this)?.SetCloseShown(shown);
        DashWindowPanel.Of(Slot)?.SetCloseShown(shown);
    }

    // what the fields hold goes into the draft before the view they live in goes
    private void Collect()
    {
        foreach (var (field, input) in _inputs)
        {
            if (input.IsDestroyed)
                continue;
            string text = input.Text.Value ?? string.Empty;
            if (field.Length == 0)
                _draft.Title = text;
            else
                _draft.SetText(field, text);
        }
    }

    // HEAD

    private static (string Icon, color Hue) Look(string kind) => kind switch
    {
        FeedbackKinds.Feature => ("star", ActionColour.Of(ActionColour.Feature)),
        FeedbackKinds.Proposal => ("chat", ActionColour.Of(ActionColour.Proposal)),
        FeedbackKinds.Security => ("shield", ActionColour.Of(ActionColour.SecurityProblem)),
        _ => ("debug", ActionColour.Of(ActionColour.Bug)),
    };

    private void Head(string icon, in color hue, string heading, string meta)
    {
        var tile = FilePanelKit.Box(_view!, "Tile", Pad, Pad, 56f, 56f);
        SettingsUI.Panel(tile, hue.WithAlpha(0.18f), hue.WithAlpha(0.45f), DashTheme.RadiusCard);
        FilePanelKit.Icon(tile, icon, 28f, DashTheme.GlyphInk(hue));
        FilePanelKit.Label(_view!, "Heading", _strong, DashTheme.FontHeading, DashTheme.Text, Pad + 70f, Pad + 5f, Inner - 70f, 24f).Content.Value = heading;
        var line = FilePanelKit.Label(_view!, "Meta", _regular, DashTheme.FontSmall, DashTheme.TextDim, Pad + 70f, Pad + 30f, Inner - 70f, 20f);
        line.Content.Value = meta;
        line.Ellipsis.Value = true;
    }

    private void KindHead()
    {
        var (icon, hue) = Look(_draft.Kind);
        string meta;
        if (IsSecurity)
            meta = FeedbackLocale.SecurityMeta.Resolve();
        else
        {
            var parts = new List<string> { FeedbackLocale.SignedInAs(Who()).Resolve() };
            if (_step is Step.Write or Step.Extras or Step.Sending)
                parts.Add(FeedbackLocale.StepOf(_step == Step.Write ? 1 : 2, 2).Resolve());
            if (_forms != null)
                parts.Add(FeedbackLocale.Left(System.Math.Max(0, _remaining), PerWindow).Resolve());
            meta = string.Join("  ·  ", parts);
        }
        Head(icon, hue, FeedbackLocale.Heading(_draft.Kind).Resolve(), meta);
    }

    private void KindStrip()
    {
        var kinds = FeedbackKinds.All;
        float gap = 6f, each = (Inner - gap * (kinds.Count - 1)) / kinds.Count, top = Pad + HeadTall;
        for (int i = 0; i < kinds.Count; i++)
        {
            string kind = kinds[i];
            bool on = kind == _draft.Kind;
            var segment = FilePanelKit.Box(_view!, "Kind " + kind, Pad + i * (each + gap), top, each, 34f);
            var fill = on ? DashTheme.Accent : DashTheme.Surface;
            var plate = SettingsUI.Panel(segment, fill, on ? DashTheme.Accent : DashTheme.Outline, DashTheme.RadiusControl);
            var button = segment.AttachComponent<Button>();
            var tint = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
            tint.HoverColor.Value = on ? DashTheme.AccentHover : DashTheme.SurfaceHover;
            tint.PushedColor.Value = on ? DashTheme.AccentPressed : DashTheme.SurfacePressed;
            button.Clicked += (_, _) => SwitchKind(kind);
            SettingsUI.FillLabel(SettingsUI.Fill(segment, "Words", 6f, 0f, 6f, 0f), "Label", _strong, DashTheme.FontSmall,
                on ? DashTheme.OnAccent : DashTheme.TextDim, TextHorizontalAlignment.Center, shrinkToFit: true).Content.Value = FeedbackLocale.KindName(kind).Resolve();
        }
    }

    // BODY

    private void Body(float top)
    {
        _bodyTop = top;
        _y = 0f;
        var body = FilePanelKit.Box(_page!, "Body", 0f, top, _size.x, 10f);
        var viewport = SettingsUI.Fill(body, "Viewport");
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _rows = SettingsUI.Child(viewport, "Rows", new float2(0f, 1f), float2.One, new float2(_left, -10f), new float2(-_left, 0f));
    }

    // sizes the body to what was laid out, up to the foot. a scroll bar only when it couldn't all fit
    private void EndBody()
    {
        if (_rows == null)
            return;
        float tall = MathF.Ceiling(_y);
        float most = MathF.Max(0f, _size.y - _bodyTop - FootTall);
        float shown = MathF.Min(tall, most);
        var viewport = _rows.Parent!;
        var body = viewport.Parent!;
        SettingsUI.Place(body, 0f, _bodyTop, _size.x, shown);
        SettingsUI.SetOffsets(SettingsUI.Rect(_rows), new float2(_left, -tall), new float2(-_left, 0f));
        if (tall <= shown + 0.5f)
            return;
        if (_showMissing && _missingTop is { } top && _missingBottom > shown)
            _scrollTo = MathF.Max(0f, top - 4f);
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.Content.Target = SettingsUI.Rect(_rows);
        scroll.RowsActOnRelease.Value = true;
        _scrollbar = DashScrollbar.OnRightEdge(body, 2f, 0f, 0f, 0.8f);
        _scrollbar.Bind(scroll, SettingsUI.Rect(viewport), SettingsUI.Rect(_rows));
    }

    private float FieldLabel(string label, string? aside, bool required = false)
    {
        FilePanelKit.Label(_rows!, "Label", _strong, DashTheme.FontSmall, DashTheme.Text, Pad, _y, Inner, 20f).Content.Value = label;
        if (required)
            Star(Pad, label, _y);
        if (!string.IsNullOrEmpty(aside))
        {
            var words = FilePanelKit.Label(_rows!, "Aside", _regular, DashTheme.FontLabel, DashTheme.TextMuted, Pad, _y + 1f, Inner, 20f);
            words.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
            words.Content.Value = aside;
        }
        return _y += 22f;
    }

    // a field that has to be filled in, the same red its outline turns when it's left empty
    private void Star(float x, string label, float y)
    {
        float at = x + _fit.MeasureWidth(_strong, label, DashTheme.FontSmall) + 3f;
        FilePanelKit.Label(_rows!, "Needed", _strong, DashTheme.FontSmall, DashTheme.Negative, at, y, 12f, 20f).Content.Value = "*";
    }

    private Func<TextInput, color> Rim(string id)
        => input => _missing.Contains(id) && string.IsNullOrWhiteSpace(input?.Text.Value) ? DashTheme.Negative : DashTheme.Outline;

    private TextInput Line(string id, string label, string? aside, string hint, string text, int most, bool readOnly = false, float? width = null,
        bool required = false)
    {
        float top = _y;
        FieldLabel(label, aside, required && !readOnly);
        var input = DashTextField.Attach(FilePanelKit.Box(_rows!, "Field " + id, Pad, _y, width ?? Inner, FilePanelKit.FieldHeight), _regular, DashTheme.FontBody, hint, most,
            readOnly ? _ => DashTheme.Outline : Rim(id));
        input.Text.Value = text;
        input.ReadOnly.Value = readOnly;
        if (!readOnly)
            _inputs.Add((id, input));
        _y += FilePanelKit.FieldHeight + 12f;
        Seen(id, top, _y);
        return input;
    }

    private void Area(string id, string label, string? aside, string hint, string text, float height, bool required = false)
    {
        float top = _y;
        FieldLabel(label, aside, required);
        var input = DashTextField.AttachChat(FilePanelKit.Box(_rows!, "Field " + id, Pad, _y, Inner, height), _regular, DashTheme.FontSmall + 1f, hint, FeedbackLimits.FieldMax,
            Rim(id));
        input.SubmitOnEnter.Value = false;
        input.Text.Value = text;
        _inputs.Add((id, input));
        _y += height + 12f;
        Seen(id, top, _y);
    }

    private void Note(string text, in color tint, float after = 12f)
    {
        if (string.IsNullOrEmpty(text))
            return;
        float tall = _fit.Block(_regular, text, DashTheme.FontSmall, Inner) + 2f;
        FilePanelKit.Lines(_rows!, "Note", _regular, DashTheme.FontSmall, tint, Pad, _y, Inner, tall).Content.Value = text;
        _y += tall + after;
    }

    // a wrapped run of chips, dotted ones carry a label's own colour
    private void Chips(FeedbackField field, IReadOnlyList<(string Value, color? Dot)> options, float x0, float room)
    {
        const float tall = 30f, gap = 6f, size = DashTheme.FontSmall;
        float x = x0, right = x0 + room;
        foreach (var (value, dot) in options)
        {
            float lead = dot.HasValue ? 27f : 14f;
            float wide = MathF.Ceiling(lead + _fit.MeasureWidth(_regular, value, size) + 14f);
            if (x > x0 && x + wide > right)
            {
                x = x0;
                _y += tall + gap;
            }
            var slot = FilePanelKit.Box(_rows!, "Chip " + value, x, _y, MathF.Min(wide, room), tall);
            var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusChip);
            var button = slot.AttachComponent<Button>();
            var tint = button.AddStateTint(plate.Color, DashTheme.Surface, TintBlend.Replace);
            if (dot is { } hue)
            {
                var mark = FilePanelKit.Box(slot, "Dot", 12f, 11f, 8f, 8f);
                SettingsUI.Panel(mark, hue, DashTheme.Text.WithAlpha(0.3f), 4f);
            }
            var words = SettingsUI.FillLabel(SettingsUI.Fill(slot, "Words", lead, 0f, 8f, 0f), "Label", _regular, size, DashTheme.TextDim,
                TextHorizontalAlignment.Left, shrinkToFit: true);
            words.Content.Value = value;
            var chip = new Chip(field.Id, value, button, tint, words);
            button.Clicked += (_, _) => Toggle(field, value);
            _chips.Add(chip);
            x += wide + gap;
        }
        _y += tall + 12f;
    }

    private void Toggle(FeedbackField field, string value)
    {
        if (_step == Step.Sending)
            return;
        _draft.Toggle(field, value);
        PaintChips();
    }

    private void PaintChips()
    {
        foreach (var chip in _chips)
        {
            if (chip.Button.IsDestroyed)
                continue;
            bool on = _draft.IsPicked(chip.Field, chip.Value);
            var fill = on ? DashTheme.AccentSoft : DashTheme.Surface;
            chip.Tint.RestColor.Value = fill;
            chip.Tint.HoverColor.Value = on ? DashTheme.Accent.WithAlpha(0.26f) : DashTheme.SurfaceHover;
            chip.Tint.PushedColor.Value = on ? DashTheme.Accent.WithAlpha(0.34f) : DashTheme.SurfacePressed;
            chip.Tint.Apply(chip.Button);
            bool missing = !on && _missing.Contains(chip.Field) && _draft.Picks(chip.Field).Count == 0;
            if (chip.Button.Slot.GetComponent<RoundedPanel>() is { } plate)
                plate.OutlineColor.Value = on ? DashTheme.Accent.WithAlpha(0.7f) : missing ? DashTheme.Negative.WithAlpha(0.85f) : DashTheme.Outline;
            chip.Words.Color.Value = on ? DashTheme.Text : DashTheme.TextDim;
        }
        foreach (var (on, face) in _ticks)
        {
            if (face.IsDestroyed)
                continue;
            bool yes = on();
            face.On.Value = yes;
            face.Tint.Value = yes ? DashTheme.Accent : DashTheme.Field;
            face.Rim.Value = yes ? DashTheme.Accent : DashTheme.TextMuted;
        }
    }

    private Slot Card(string name, float height)
    {
        var card = FilePanelKit.Box(_rows!, name, Pad, _y, Inner, height);
        SettingsUI.Panel(card, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        _y += height + 8f;
        return card;
    }

    // the whole row ticks it
    private void TickRow(Slot card, float top, string label, string hint, Func<bool> on, Action flip)
    {
        var row = FilePanelKit.Box(card, "Tick " + label, 0f, top, Inner, 52f);
        var button = row.AttachComponent<Button>();
        button.Clicked += (_, _) =>
        {
            if (_step == Step.Sending)
                return;
            flip();
            PaintChips();
        };
        var box = FilePanelKit.Box(row, "Box", 14f, 10f, 22f, 22f);
        var face = box.AttachComponent<ToggleFace>();
        face.Shape.Value = ToggleFace.Kind.Tick;
        face.Size.Value = new float2(22f, 22f);
        face.Mark.Value = DashTheme.OnAccent;
        _ticks.Add((on, face));
        FilePanelKit.Label(row, "Label", _strong, DashTheme.FontBody, DashTheme.Text, 50f, 6f, Inner - 64f, 22f).Content.Value = label;
        if (hint.Length > 0)
            FilePanelKit.Label(row, "Hint", _regular, DashTheme.FontSmall, DashTheme.TextDim, 50f, 29f, Inner - 64f, 20f).Content.Value = hint;
    }

    // icon and words share one left column across a stack of these
    private void SmallButton(Slot parent, string label, string icon, float x, float top, float width, Action pressed, bool live = true)
    {
        var slot = FilePanelKit.Box(parent, label, x, top, width, 30f);
        var plate = SettingsUI.Panel(slot, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        var tint = button.AddStateTint(plate.Color, DashTheme.Field, TintBlend.Replace);
        tint.HoverColor.Value = DashTheme.SurfaceHover;
        tint.PushedColor.Value = DashTheme.SurfacePressed;
        button.Interactable.Value = live;
        button.Clicked += (_, _) => pressed();
        var ink = live ? DashTheme.Text : DashTheme.TextMuted;
        FilePanelKit.Icon(FilePanelKit.Box(slot, "Mark", 9f, 7f, 16f, 16f), icon, 15f, live ? DashTheme.TextDim : DashTheme.TextMuted);
        SettingsUI.FillLabel(SettingsUI.Fill(slot, "Words", 32f, 0f, 8f, 0f), "Label", _strong, DashTheme.FontSmall, ink,
            TextHorizontalAlignment.Left, shrinkToFit: true).Content.Value = label;
    }

    // FOOT

    private void Foot(LocaleText first, Action firstPressed, LocaleText? second = null, Action? secondPressed = null, bool firstLive = true)
    {
        var row = FilePanelKit.BottomRow(_view!, "Foot", Inner);
        float half = second == null ? Inner : (Inner - 10f) * 0.5f;
        var go = FilePanelKit.Bottom(row, _strong, first, 0f, half, primary: firstLive && second != null, firstPressed);
        if (!firstLive)
        {
            go.Interactable.Value = false;
            if (go.Slot.GetComponent<StateTint>() is { } tint)
            {
                tint.DisabledColor.Value = DashTheme.Surface;
                tint.Apply(go);
            }
            if (go.Slot.FindChild("Label", recursive: false)?.GetComponent<Text>() is { } words)
                words.Color.Value = DashTheme.TextMuted;
        }
        if (second is { } other)
            FilePanelKit.Bottom(row, _strong, other, half + 10f, half, primary: false, secondPressed ?? (() => { }));
    }

    private void SendingFoot()
    {
        var row = FilePanelKit.BottomRow(_view!, "Foot", Inner);
        const float cancel = 140f;
        var band = SettingsUI.Child(row, "Progress", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(Inner - cancel - 10f, 0f));
        SettingsUI.Panel(band, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        var fill = SettingsUI.Child(band, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(fill, DashTheme.AccentSoft, DashTheme.Accent.WithAlpha(0.5f), DashTheme.RadiusControl);
        _progressText = SettingsUI.FillLabel(band, "Label", _strong, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center);
        FilePanelKit.Bottom(row, _strong, FeedbackLocale.Cancel, Inner - cancel, cancel, primary: false, CancelSending);
        ShowProgress(_progress);
    }

    private void ShowProgress(float share)
    {
        _progress = System.Math.Clamp(share, 0f, 1f);
        if (_progressText is not { IsDestroyed: false } words)
            return;
        words.Content.Value = FeedbackLocale.Sending((int)MathF.Round(_progress * 100f)).Resolve();
        if (words.Slot.Parent?.FindChild("Fill", recursive: false) is { } fill)
            SettingsUI.SetOffsets(SettingsUI.Rect(fill), float2.Zero, new float2((Inner - 150f) * _progress, 0f));
    }

    private static string Size(long bytes)
        => bytes >= 1_000_000 ? $"{bytes / 1_000_000.0:0.0} MB" : $"{System.Math.Max(1, bytes / 1000)} KB";

    private string NextAt()
        => (_resetAt ?? DateTime.UtcNow).ToLocalTime().ToString("HH:mm");
}
