// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

internal sealed class DayGrid
{
    private const float Quick = 34f;
    private const float Head = 30f;
    private const float Names = 20f;
    private const float Cell = 30f;
    private const float Between = 3f;

    public const float Height = Quick + BoardParts.Gap + Head + Names + (Cell + Between) * 6f;

    private readonly BoardParts _parts;
    private readonly Action<string> _pick;
    private readonly DateOnly[] _days = new DateOnly[42];
    private readonly List<(BoardChip Chip, Func<string> Day)> _quick = new();
    private readonly Text _month;
    private readonly Text[] _names = new Text[7];
    private readonly BoardChip[] _cells = new BoardChip[42];
    private DateOnly _shown;
    private string _picked = string.Empty;

    public DayGrid(BoardParts parts, Slot host, float x, float top, float width, string picked, Action<string> pick)
    {
        _parts = parts;
        _pick = pick;
        _picked = picked;
        _shown = BoardDay.Read(picked, out var day) ? day : BoardDay.Today;

        (LocaleText Words, Func<string> Day)[] quick =
        {
            (BoardLocale.Today, () => BoardDay.Write(BoardDay.Today)),
            (BoardLocale.Tomorrow, () => BoardDay.Write(BoardDay.Today.AddDays(1))),
            (BoardLocale.NextWeek, () => BoardDay.Write(BoardDay.Today.AddDays(7))),
            (BoardLocale.NoDay, () => string.Empty),
        };
        var widths = BoardChip.Split(width, quick.Length, quick.Length, (i, _) => BoardChip.Need(parts, quick[i].Words.Resolve(), icon: false));
        float left = x;
        for (int i = 0; i < quick.Length; i++)
        {
            var (words, when) = quick[i];
            _quick.Add((parts.Chip(host, words, () => _pick(when()), left, top, widths[i], Quick), when));
            left += widths[i] + BoardParts.Gap;
        }
        top += Quick + BoardParts.Gap;

        TurnChip(host, "EarlierMonth", "back", -1, BoardLocale.EarlierMonth, x, top);
        TurnChip(host, "LaterMonth", "forward", 1, BoardLocale.LaterMonth, x + width - 44f, top);
        _month = parts.Label(host, "Month", BoardParts.FontNote, DashTheme.Text, x + 44f, top, width - 88f, Head - 2f, TextHorizontalAlignment.Center, strong: true);
        top += Head;

        float cell = (width - Between * 6f) / 7f;
        for (int i = 0; i < 7; i++)
            _names[i] = parts.Label(host, "Weekday", 12f, DashTheme.TextMuted, x + i * (cell + Between), top, cell, Names, TextHorizontalAlignment.Center);
        top += Names;
        for (int i = 0; i < 42; i++)
        {
            int at = i;
            _cells[i] = parts.Chip(host, "Day", string.Empty, () => Press(at), x + i % 7 * (cell + Between), top + i / 7 * (Cell + Between), cell, Cell);
        }
        Show();
    }

    private void TurnChip(Slot host, string name, string icon, int by, LocaleText tip, float x, float top)
    {
        var chip = _parts.Chip(host, name, string.Empty, () => Turn(by), x, top, 44f, Head - 2f);
        chip.Inner.Button.Tip.Value = tip.Resolve();
        _parts.Icon(chip.Slot, icon, DashTheme.Text, 14f).HitTarget.Value = false;
    }

    private void Press(int at) => _pick(BoardDay.Write(_days[at]));

    private void Turn(int by)
    {
        _shown = new DateOnly(_shown.Year, _shown.Month, 1).AddMonths(by);
        Show();
    }

    public void Pick(string day)
    {
        if (_picked == day)
            return;
        _picked = day;
        if (BoardDay.Read(day, out var to))
            _shown = to;
        Show();
    }

    private void Show()
    {
        var culture = BoardDay.Culture.DateTimeFormat;
        _month.Content.Value = BoardDay.Month(_shown);
        for (int i = 0; i < 7; i++)
            _names[i].Content.Value = culture.AbbreviatedDayNames[((int)culture.FirstDayOfWeek + i) % 7];
        var first = new DateOnly(_shown.Year, _shown.Month, 1);
        var start = first.AddDays(-(((int)first.DayOfWeek - (int)culture.FirstDayOfWeek + 7) % 7));
        var today = BoardDay.Today;
        for (int i = 0; i < 42; i++)
        {
            var day = start.AddDays(i);
            var chip = _cells[i];
            _days[i] = day;
            chip.Say(day.Day.ToString(BoardDay.Culture));
            bool here = day.Month == _shown.Month;
            bool on = BoardDay.Write(day) == _picked;
            if (on)
                chip.Inner.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
            else
                chip.Inner.SetPaint(here ? DashTheme.Surface : color.Transparent, DashTheme.SurfaceHover,
                    day == today ? DashTheme.Accent : color.Transparent, here ? DashTheme.Text : DashTheme.TextMuted, day == today ? 1.5f : 1f);
        }
        foreach (var (chip, day) in _quick)
            chip.Paint(on: day() == _picked, can: true);
    }
}
