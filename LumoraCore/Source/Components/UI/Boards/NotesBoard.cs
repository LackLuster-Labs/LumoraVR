// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// which note is open, the search and the list on show are all local - xlinka
[ComponentCategory("UI/Boards")]
public sealed class NotesBoard : WritingSurface, IEntryPageHost
{
    private const float WideFrom = 700f;
    private const float RowHeight = 62f;
    private const float HeadHeight = 28f;

    private static readonly DayGroup[] Groups = { DayGroup.Today, DayGroup.Tomorrow, DayGroup.ThisWeek, DayGroup.Later, DayGroup.Past };

    private readonly List<PageAction> _actions = new();
    private RowStrip? _list;
    private EntryPage? _page;
    private Slot? _listPane;
    private Text? _empty;
    private Text? _pick;
    private BoardChip? _new, _all, _planned;
    private bool _wide = true;
    private bool _days;
    private string _search = string.Empty;
    private string _open = string.Empty;
    private string _fresh = string.Empty;
    private double _clock;
    private int _goOn = -1;
    private int _goOnTitle;

    internal override float2 StartSize => new(980f, 680f);
    internal override float2 LeastSize => new(380f, 440f);
    protected override string StoreName => "Notes";
    protected override LocaleText KindName => BoardLocale.Notes;

    internal string OpenKey => _open;
    internal EntryPage? Page => _page;
    internal RowStrip? List => _list;

    protected override void BuildFace(Slot content, float2 size)
    {
        BuildBar(content, size);
        float top = BarRoom, height = size.y - top - BoardParts.Pad;
        _wide = size.x >= WideFrom;
        float list = _wide ? System.Math.Clamp(size.x * 0.36f, 260f, 400f) : size.x - BoardParts.Pad * 2f;

        _listPane = BoardParts.Box(content, "List", BoardParts.Pad, top, list, height);
        float y = 0f;
        _new = Parts.Chip(_listPane, BoardLocale.NewNote, NewNote, 0f, y, list, 44f, primary: true).With("plus");
        y += 44f + BoardParts.Gap;
        var search = DashTextField.Attach(BoardParts.Box(_listPane, "Search", 0f, y, list, 36f), Parts.Regular, BoardParts.FontSmall, BoardLocale.Search.Resolve(), 0);
        search.Text.Value = _search;
        search.EditingChanged += (_, words) => { _search = words; _list?.ToTop(); Dirty(); };
        y += 36f + BoardParts.Gap;
        float half = (list - BoardParts.Gap) * 0.5f;
        _all = Parts.Chip(_listPane, BoardLocale.AllNotes, () => ByDay(false), 0f, y, half, 34f);
        _planned = Parts.Chip(_listPane, BoardLocale.Planned, () => ByDay(true), half + BoardParts.Gap, y, half, 34f);
        y += 34f + BoardParts.Gap;
        _list = new RowStrip(_listPane, 0f, y, list, height - y, 6f, (kind, slot) => kind == 0 ? new NoteRow(this, slot) : new HeadRow(this, slot));
        _empty = Parts.Words(_listPane, "Empty", BoardParts.FontSmall, DashTheme.TextDim, 4f, y + 10f, list - 30f, 90f);

        float left = _wide ? BoardParts.Pad + list + BoardParts.Pad : BoardParts.Pad;
        float width = size.x - left - BoardParts.Pad;
        if (_wide)
        {
            var line = BoardParts.Box(content, "Line", left - BoardParts.Pad * 0.5f - 0.5f, top, 1f, height);
            line.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;
            _pick = Parts.Words(content, "Pick", BoardParts.FontNote, DashTheme.TextDim, left + 6f, top + 12f, width - 12f, 80f);
        }
        _page = new EntryPage(this, Parts, this, content, left, top, width, height);
    }

    protected override void DropFace()
    {
        if (_page != null)
            (_goOn, _goOnTitle) = (_page.Place, _page.Place == -2 ? _page.TitleCaret : 0);
        _page?.Drop();
        _page = null;
        _list = null;
        _pick = null;
        base.DropFace();
    }

    protected override void LetGo() => _page?.LetGo();

    protected override void RefreshFace()
    {
        if (_page == null)
            return;
        RefreshBar();
        var open = Find<NoteEntry>(_open);
        if (open == null)
            _open = string.Empty;
        _page.Show(open);
        _page.Slot.ActiveSelf.Value = open != null;
        _page.Refresh();
        bool list = _wide || open == null;
        if (_listPane!.ActiveSelf.Value != list)
            _listPane.ActiveSelf.Value = list;

        var items = new List<StripItem>();
        int notes = Collect(items);
        _list!.Set(items);
        _new!.Paint(on: false, can: MayWrite);
        _all!.Paint(on: !_days, can: true);
        _planned!.Paint(on: _days, can: true);
        bool any = false;
        foreach (var _ in All<NoteEntry>())
        {
            any = true;
            break;
        }
        Show(_empty!, notes > 0 ? string.Empty : (_search.Length > 0 && any ? BoardLocale.NothingFound : _days && any ? BoardLocale.NothingPlanned : BoardLocale.NoNotes).Resolve());
        if (_pick != null)
            Show(_pick, open != null || !any ? string.Empty : (MayWrite ? BoardLocale.PickNote : BoardLocale.PickToRead).Resolve());
        if (_goOn != -1)
        {
            _page.GoOn(_goOn, _goOnTitle);
            _goOn = -1;
        }
        if (_fresh.Length > 0 && _fresh == _open)
        {
            _fresh = string.Empty;
            _page.Title.Input.Focus();
        }
    }

    protected override void TickFace()
    {
        if (_page == null)
            return;
        TickBars();
        if (_listPane!.ActiveSelf.Value)
            _list!.Update();
        _page.Update();
        // keeps the "5 min ago" ages and the day groups fresh
        double now = World!.Time.TotalTime;
        if (now >= _clock)
        {
            _clock = now + 15.0;
            Dirty();
        }
    }

    private bool Wanted(NoteEntry note)
        => _search.Length == 0 || (note.Title.Value ?? string.Empty).Contains(_search, StringComparison.CurrentCultureIgnoreCase)
            || (note.Text.Value ?? string.Empty).Contains(_search, StringComparison.CurrentCultureIgnoreCase);

    private static int Newest(NoteEntry a, NoteEntry b)
    {
        int by = b.Pinned.Value.CompareTo(a.Pinned.Value);
        if (by == 0)
            by = b.EditedAt.Value.CompareTo(a.EditedAt.Value);
        return by != 0 ? by : string.CompareOrdinal(a.Key.Value, b.Key.Value);
    }

    private int Collect(List<StripItem> into)
    {
        var notes = new List<NoteEntry>();
        foreach (var note in All<NoteEntry>())
        {
            if (Wanted(note))
                notes.Add(note);
        }
        if (!_days)
        {
            notes.Sort(Newest);
            foreach (var note in notes)
                into.Add(new StripItem(note.Key.Value, 0, RowHeight, note));
            return notes.Count;
        }
        var dated = new List<(NoteEntry Note, DateOnly Day)>();
        foreach (var note in notes)
        {
            if (BoardDay.Read(note.Day.Value, out var day))
                dated.Add((note, day));
        }
        dated.Sort((a, b) => a.Day != b.Day ? a.Day.CompareTo(b.Day) : Newest(a.Note, b.Note));
        foreach (var group in Groups)
        {
            bool headed = false;
            foreach (var (note, day) in dated)
            {
                if (BoardDay.GroupOf(day) != group)
                    continue;
                if (!headed)
                {
                    headed = true;
                    into.Add(new StripItem("group:" + group, 1, HeadHeight, group));
                }
                into.Add(new StripItem(note.Key.Value, 0, RowHeight, note));
            }
        }
        return dated.Count;
    }

    private void ByDay(bool days)
    {
        _days = days;
        _list?.ToTop();
        Dirty();
    }

    internal void OpenNote(string key)
    {
        _open = key;
        Dirty();
    }

    private void NewNote()
    {
        BoardEntry? made = null;
        Do(BoardLocale.StepNewNote, Array.Empty<BoardEntry>(), () => made = Make<NoteEntry>(note =>
        {
            // the planned list only shows notes with a day, so one made there needs today or it wouldnt turn up
            if (_days)
                note.Day.Value = BoardDay.Write(BoardDay.Today);
        }));
        if (made == null)
            return;
        _open = _fresh = made.Key.Value;
        _search = string.Empty;
        _list?.ToTop();
        Dirty();
    }

    LocaleText IEntryPageHost.TitleHint => BoardLocale.TitleHint;
    LocaleText IEntryPageHost.WordsHint => BoardLocale.WordsHint;
    LocaleText IEntryPageHost.EditStep => BoardLocale.StepEditNote;
    LocaleText IEntryPageHost.BackWords => _wide ? LocaleText.Empty : BoardLocale.BackToNotes;
    string IEntryPageHost.BackIcon => "back";
    bool IEntryPageHost.HasPeople => false;
    bool IEntryPageHost.HasPlaces => false;
    IReadOnlyList<(string Key, string Name)> IEntryPageHost.Places => Array.Empty<(string, string)>();

    IReadOnlyList<PageAction> IEntryPageHost.Actions
    {
        get
        {
            if (_actions.Count > 0)
                return _actions;
            _actions.Add(new PageAction
            {
                Words = BoardLocale.Pin,
                WordsOn = BoardLocale.Unpin,
                Icon = "pin",
                On = entry => ((NoteEntry)entry).Pinned.Value,
                Press = entry => Do(BoardLocale.StepPin, entry, () => Set(entry, ((NoteEntry)entry).Pinned, !((NoteEntry)entry).Pinned.Value)),
            });
            _actions.Add(new PageAction { Words = BoardLocale.TakeOut, Icon = "pop-out", Press = entry => StickyNote.TakeOut(this, (NoteEntry)entry) });
            _actions.Add(new PageAction { Words = BoardLocale.Duplicate, Icon = "copy", Press = Copy });
            _actions.Add(new PageAction { Words = BoardLocale.CopyText, Icon = "paste", Press = CopyText, Reads = true });
            _actions.Add(new PageAction { Words = BoardLocale.DeleteNote, Icon = "trash", Press = Delete, Warns = true });
            return _actions;
        }
    }

    string IEntryPageHost.PlaceOf(WrittenEntry entry) => string.Empty;

    void IEntryPageHost.MoveTo(WrittenEntry entry, string place, bool atEnd) { }

    void IEntryPageHost.ClosePage()
    {
        _open = string.Empty;
        Dirty();
    }

    private void Copy(WrittenEntry entry)
    {
        BoardEntry? made = null;
        Do(BoardLocale.StepDuplicate, Array.Empty<BoardEntry>(), () => made = Make<NoteEntry>(note => CopyOnto(entry, note)));
        if (made != null)
            OpenNote(made.Key.Value);
    }

    private void Delete(WrittenEntry entry)
    {
        var step = Do(BoardLocale.StepDeleteNote, new[] { entry }, () => { Remove(entry); return null; });
        if (step == null)
            return;
        _open = string.Empty;
        Offer(BoardLocale.NoteDeleted, step);
    }

    private sealed class HeadRow : StripRow
    {
        private readonly Text _words;

        public HeadRow(NotesBoard board, Slot slot)
        {
            _words = board.Parts.Label(slot, "Group", BoardParts.FontSmall, DashTheme.TextDim, 4f, 4f, 300f, HeadHeight - 4f, strong: true);
        }

        public override void Show()
        {
            WritingSurface.Show(_words, ((DayGroup)Item! switch
            {
                DayGroup.Today => BoardLocale.Today,
                DayGroup.Tomorrow => BoardLocale.Tomorrow,
                DayGroup.ThisWeek => BoardLocale.ThisWeek,
                DayGroup.Later => BoardLocale.Later,
                _ => BoardLocale.Past,
            }).Resolve());
        }
    }

    private sealed class NoteRow : StripRow
    {
        private readonly NotesBoard _board;
        private readonly RoundedPanel _panel;
        private readonly RoundedPanel _edge;
        private readonly Text _title;
        private readonly Text _more;
        private readonly Text _pin;
        private bool _hovered;

        public NoteRow(NotesBoard board, Slot slot)
        {
            _board = board;
            _panel = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
            var edge = SettingsUI.Child(slot, "Colour", float2.Zero, new float2(0f, 1f), new float2(6f, 8f), new float2(11f, -8f));
            _edge = SettingsUI.Panel(edge, DashTheme.TextMuted, color.Transparent, 2.5f);
            _title = Line(slot, "Title", 16f, DashTheme.Text, 8f, 24f, 74f, strong: true);
            _more = Line(slot, "More", BoardParts.FontSmall, DashTheme.TextDim, 33f, 20f, 12f, strong: false);
            var pin = SettingsUI.Child(slot, "Pinned", new float2(1f, 1f), new float2(1f, 1f), new float2(-76f, -32f), new float2(-12f, -8f));
            _pin = SettingsUI.FillLabel(pin, "Text", board.Parts.Regular, 12f, DashTheme.Accent, TextHorizontalAlignment.Right, shrinkToFit: true);
            var press = slot.AttachComponent<PointerElement>();
            press.HoverEntered += _ => { _hovered = true; Paint(); };
            press.HoverExited += _ => { _hovered = false; Paint(); };
            press.Submitted += _ => { if (Item is NoteEntry note) _board.OpenNote(note.Key.Value); };
        }

        private Text Line(Slot slot, string name, float size, in color ink, float top, float height, float right, bool strong)
        {
            var text = SettingsUI.Label(slot, name, strong ? _board.Parts.Strong : _board.Parts.Regular, size, ink, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(1f, 1f), new float2(20f, -(top + height)), new float2(-right, -top));
            text.HitTarget.Value = false;
            text.RichText.Value = false;
            return text;
        }

        public override void Show()
        {
            var note = (NoteEntry)Item!;
            WritingSurface.Show(_title, BoardWords.Title(note));
            var (done, all) = TickText.Count(note.Text.Value);
            var parts = new List<string>(3);
            if (BoardDay.Say(note.Day.Value) is { Length: > 0 } day)
                parts.Add(day);
            if (all > 0)
                parts.Add(BoardLocale.DoneOf(done, all).Resolve());
            string gist = string.IsNullOrWhiteSpace(note.Title.Value) ? string.Empty : TickText.Gist(note.Text.Value, 80);
            if (gist.Length > 0)
                parts.Add(gist);
            if (parts.Count == 0)
                parts.Add(BoardWords.Edited(note));
            WritingSurface.Show(_more, string.Join("  ·  ", parts));
            WritingSurface.Show(_pin, note.Pinned.Value ? BoardLocale.Pinned.Resolve() : string.Empty);
            var title = _title.RectTransform!;
            SettingsUI.SetOffsets(title, title.OffsetMin.Value, new float2(note.Pinned.Value ? -80f : -12f, title.OffsetMax.Value.y));
            Paint();
        }

        private void Paint()
        {
            if (Item is not NoteEntry note)
                return;
            bool open = note.Key.Value == _board._open;
            SettingsUI.SetPaint(_panel, _hovered || open ? BoardPaint.CardHover(note.Colour.Value) : BoardPaint.Card(note.Colour.Value),
                open ? DashTheme.Accent : DashTheme.Outline, open ? 1.5f : 1f);
            SettingsUI.SetFill(_edge, note.Colour.Value == BoardColour.Plain ? color.Transparent : BoardPaint.Hue(note.Colour.Value));
        }

        public override void Away() => _hovered = false;
    }
}
