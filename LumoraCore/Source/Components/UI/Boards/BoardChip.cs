// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// solid is the one press that matters, outlined means on. stacked buttons start their pictures and words at one place
// and when there isnt room for both the words stay
internal sealed class BoardChip
{
    private const float Inset = 8f;
    private const float Between = 7f;

    public readonly SettingsChip Inner;
    private readonly BoardParts _parts;
    private readonly bool _primary;
    private readonly float _size;
    private Slot? _mark;
    private Image? _icon;
    private RoundedPanel? _dot;
    private color _hue;
    private IReadOnlyList<BoardChip>? _with;
    private bool _stacked;
    private float _width;

    public BoardChip(BoardParts parts, SettingsChip inner, bool primary, float size, float width)
    {
        _parts = parts;
        Inner = inner;
        _primary = primary;
        _size = size;
        _width = width;
    }

    public Slot Slot => Inner.Slot;

    public bool HasMark => _mark is { ActiveSelf.Value: true };

    private float MarkSize => _size + 2f;

    private float MarkRoom => _mark == null ? 0f : MarkSize + Between;

    private float WordsWidth => MathF.Ceiling(_parts.Width(Inner.Text.Content.Value ?? string.Empty, _size, _primary)) + 1f;

    public static float Need(BoardParts parts, string words, bool icon)
        => MathF.Ceiling(parts.Width(words, BoardParts.FontSmall)) + 1f + Inset * 2f + (icon ? BoardParts.FontSmall + 2f + Between : 0f);

    public static float Wide(BoardParts parts, string words, bool icon) => Need(parts, words, icon) + 6f;

    // all the same width while that fits every word, otherwise the long ones get more. need runs with the pictures first
    // and without them when those dont fit
    public static float[] Split(float room, int across, int count, Func<int, bool, float> need, float gap = BoardParts.Gap)
    {
        room -= gap * (across - 1);
        var widths = new float[across];
        for (int round = 0; ; round++)
        {
            Array.Clear(widths);
            for (int i = 0; i < count; i++)
                widths[i % across] = MathF.Max(widths[i % across], need(i, round == 0));
            float most = 0f, sum = 0f;
            foreach (float width in widths)
            {
                most = MathF.Max(most, width);
                sum += width;
            }
            if (sum > room && round == 0)
                continue;
            for (int i = 0; i < across; i++)
                widths[i] = most * across <= room ? room / across : sum <= room ? widths[i] + (room - sum) / across : widths[i] * room / sum;
            return widths;
        }
    }

    public BoardChip With(string icon)
    {
        if (_icon == null)
        {
            _icon = _parts.Icon(Slot, icon, Inner.Text.Color.Value, MarkSize);
            _icon.HitTarget.Value = false;
            _mark = _icon.Slot;
        }
        else
            _parts.Draw(_icon, icon);
        Lay();
        return this;
    }

    public BoardChip WithDot()
    {
        _mark = SettingsUI.Child(Slot, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), float2.Zero, float2.Zero);
        // inset by 2 because the icons have empty space round them and the dot should match
        _dot = SettingsUI.Panel(SettingsUI.Child(_mark, "Colour", float2.Zero, float2.One, new float2(2f, 2f), new float2(-2f, -2f)),
            _hue, color.Transparent, MarkSize * 0.5f - 2f);
        Lay();
        return this;
    }

    public void Dot(in color hue)
    {
        _hue = hue;
        if (_dot != null)
            SettingsUI.SetFill(_dot, hue);
    }

    public void Say(string words)
    {
        if (Inner.Text.Content.Value == words)
            return;
        Inner.Text.Content.Value = words;
        Lay();
    }

    public void Place(float x, float top, float width, float height)
    {
        SettingsUI.Place(Slot, x, top, width, height);
        if (MathF.Abs(width - _width) < 0.01f)
            return;
        _width = width;
        Lay();
    }

    // stacked chips share one left edge for pictures and words. chips in a row only agree on all having pictures or none
    public static void Group(IReadOnlyList<BoardChip> chips, bool stacked)
    {
        foreach (var chip in chips)
        {
            chip._with = chips;
            chip._stacked = stacked;
        }
        if (chips.Count > 0)
            chips[0].Lay();
    }

    private bool Fits => _mark != null && MarkRoom + WordsWidth <= _width - Inset * 2f;

    public void Lay()
    {
        if (_with == null)
        {
            Put(Fits, MathF.Max(Inset, (_width - MarkRoom - WordsWidth) * 0.5f));
            return;
        }
        if (!_stacked)
        {
            bool all = true;
            foreach (var chip in _with)
                all &= chip.Fits;
            foreach (var chip in _with)
                chip.Put(all, MathF.Max(Inset, (chip._width - chip.MarkRoom - chip.WordsWidth) * 0.5f));
            return;
        }
        float start = float.MaxValue;
        foreach (var chip in _with)
        {
            if (chip.Fits)
                start = MathF.Min(start, (chip._width - chip.MarkRoom - chip.WordsWidth) * 0.5f);
        }
        foreach (var chip in _with)
            chip.Put(chip.Fits, start, stacked: start < float.MaxValue);
    }

    private void Put(bool marked, float start, bool stacked = false)
    {
        if (_mark != null && _mark.ActiveSelf.Value != marked)
            _mark.ActiveSelf.Value = marked;
        var rect = Inner.Text.RectTransform!;
        // words only. in a stack they still start at the shared edge if they fit there
        if (!marked)
        {
            float left = stacked ? System.Math.Clamp(_width - Inset - WordsWidth, Inset, start) : Inset;
            Side(stacked ? TextHorizontalAlignment.Left : TextHorizontalAlignment.Center);
            SettingsUI.SetOffsets(rect, new float2(left, 0f), new float2(-Inset, 0f));
            return;
        }
        float half = MarkSize * 0.5f;
        var mark = SettingsUI.Rect(_mark!);
        SettingsUI.SetAnchors(mark, new float2(0f, 0.5f), new float2(0f, 0.5f));
        SettingsUI.SetOffsets(mark, new float2(start, -half), new float2(start + MarkSize, half));
        Side(TextHorizontalAlignment.Left);
        SettingsUI.SetOffsets(rect, new float2(start + MarkRoom, 0f), new float2(-Inset * 0.5f, 0f));
    }

    private void Side(TextHorizontalAlignment side)
    {
        if (Inner.Text.HorizontalAlignment.Value != side)
            Inner.Text.HorizontalAlignment.Value = side;
    }

    public void Paint(bool on, bool can, bool warns = false)
    {
        Inner.SetInteractable(can);
        if (!can)
            Inner.SetPaint(DashTheme.Surface.WithAlpha(0.45f), DashTheme.Surface, color.Transparent, DashTheme.TextMuted);
        else if (_primary)
            Inner.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Outline, DashTheme.OnAccent);
        else if (on)
            Inner.SetPaint(DashTheme.AccentSoft, DashTheme.AccentSoft, DashTheme.Accent, DashTheme.Text, 1.5f);
        else
            Inner.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, warns ? DashTheme.Negative : DashTheme.Text);
        if (_icon != null)
            SettingsUI.SetTint(_icon, Inner.Text.Color.Value);
    }
}
