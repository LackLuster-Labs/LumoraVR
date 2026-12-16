// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

internal enum PagePart
{
    None,
    Day,
    Colour,
    Who,
    Move,
    More,
}

// only one part unfolds at a time and always above its button, so nothing that is being pressed moves - xlinka
internal sealed class EntryPage
{
    private const float TitleHeight = 42f;
    private const float TitleSize = 22f;
    private const float MetaHeight = 26f;
    private const float Swatch = 34f;
    private const float LeastSheet = 70f;

    private readonly WritingSurface _surface;
    private readonly BoardParts _parts;
    private readonly IEntryPageHost _host;
    private readonly Slot _slot;
    private readonly float _width;
    private readonly float _height;
    private readonly float _titleTop;
    private float _titleHeight = TitleHeight;
    private readonly SharedField _title;
    private readonly LineSheet _sheet;
    private readonly Text _meta;
    private readonly BoardChip _hide;
    private readonly List<User> _here = new();
    private readonly List<Action> _live = new();
    private Slot? _foot;
    private DayGrid? _days;
    private TextInput? _name;
    private string _built = string.Empty;
    private PagePart _open;
    private string _key = string.Empty;
    private bool _marked;
    private bool _typing;

    public WrittenEntry? Entry { get; private set; }

    public Slot Slot => _slot;

    public bool Typing => _title.Focused || _sheet.Focused;

    public PagePart Open => _open;

    public LineSheet Sheet => _sheet;

    public SharedField Title => _title;

    public EntryPage(WritingSurface surface, BoardParts parts, IEntryPageHost host, Slot on, float x, float top, float width, float height)
    {
        _surface = surface;
        _parts = parts;
        _host = host;
        _width = width;
        _height = height;
        _slot = BoardParts.Box(on, "Page", x, top, width, height);
        float y = 0f;
        if (host.BackWords is { IsEmpty: false } back)
        {
            float wide = MathF.Min(width, BoardChip.Wide(parts, back.Resolve(), icon: true) + 8f);
            parts.Chip(_slot, back, host.ClosePage, 0f, y, MathF.Max(84f, wide), 34f).With(host.BackIcon);
            y += 34f + BoardParts.Gap;
        }
        _titleTop = y;
        var title = BoardParts.Box(_slot, "Title", 0f, y, width, TitleHeight);
        _title = new SharedField(surface, title, parts, TitleSize, host.TitleHint.Resolve(), strong: true, boxed: false);
        _title.Text.WordWrap.Value = true;
        y += TitleHeight + 4f;
        _sheet = new LineSheet(surface, parts, _slot, 0f, y, width, height - y - MetaHeight - BoardParts.Gap) { Hint = host.WordsHint.Resolve() };
        _title.Onward = _sheet.FocusStart;
        _sheet.Before = () =>
        {
            _title.Input.Focus();
        };
        float hideWidth = MathF.Min(MathF.Max(BoardChip.Wide(parts, BoardLocale.HideDone(99).Resolve(), icon: true),
            BoardChip.Wide(parts, BoardLocale.ShowDone(99).Resolve(), icon: true)), width * 0.6f);
        _meta = parts.Label(_slot, "Meta", BoardParts.FontSmall, DashTheme.TextMuted, 2f, height - MetaHeight, width - hideWidth - 10f, MetaHeight);
        _hide = parts.Chip(_slot, "HideDone", string.Empty, () => { _sheet.HideDone = !_sheet.HideDone; }, width - hideWidth, height - MetaHeight, hideWidth, MetaHeight).With("eye");
    }

    public void Show(WrittenEntry? entry)
    {
        if (ReferenceEquals(entry, Entry))
            return;
        if (entry != null && entry.Key.Value == _key)
        {
            // same key but a new component, made again by an undo or by the host
            Entry = entry;
            _marked = _typing = false;
            _title.Swap(entry, entry.Title);
            _sheet.Swap(entry, entry.Text);
            return;
        }
        Mark(false);
        Entry = entry;
        _key = entry?.Key.Value ?? string.Empty;
        _title.Bind(entry, entry?.Title, _host.EditStep);
        _sheet.Bind(entry, entry?.Text, _host.EditStep);
        _open = PagePart.None;
        _slot.ActiveSelf.Value = entry != null;
        _built = string.Empty;
        Refresh();
    }

    // -2 for the title, see LineSheet.Place for the rest
    public int Place => _title.Focused ? -2 : _sheet.Place;

    public int TitleCaret => _title.Input.CaretIndex;

    public void GoOn(int place, int titleCaret)
    {
        if (Entry == null || place == -1)
            return;
        if (place >= 0)
        {
            _sheet.FocusAt(place);
            return;
        }
        _title.Input.Focus();
        _title.Input.SelectRange(titleCaret, titleCaret);
    }

    public void LetGo()
    {
        _title.LetGo();
        _sheet.LetGo();
    }

    public void Drop()
    {
        Mark(false);
        _title.Drop();
        _sheet.Drop();
    }

    public void Fold(PagePart part)
    {
        _open = _open == part ? PagePart.None : part;
        _surface.Dirty();
    }

    public void Update()
    {
        if (Entry is not { IsDestroyed: false })
            return;
        _title.Update();
        _sheet.Update();
        bool typing = Typing;
        if (typing != _typing)
        {
            _typing = typing;
            Mark(typing);
        }
        bool done = _sheet.Done > 0;
        if (_hide.Slot.ActiveSelf.Value != done)
            _hide.Slot.ActiveSelf.Value = done;
        if (done)
            _hide.Say((_sheet.HideDone ? BoardLocale.ShowDone(_sheet.Done) : BoardLocale.HideDone(_sheet.Done)).Resolve());
    }

    private void Mark(bool on)
    {
        if (Entry is not { IsDestroyed: false } entry || _marked == on)
            return;
        _marked = on;
        var me = _surface.World!.LocalUser!;
        _surface.Mark(entry, () =>
        {
            if (on)
                entry.WritingBy.Target = me;
            else if (ReferenceEquals(entry.WritingBy.Target, me))
                entry.WritingBy.Target = null!;
        });
    }

    public void Refresh()
    {
        if (Entry is not { IsDestroyed: false } entry)
            return;
        bool write = _surface.MayWrite;
        _title.Let(write);
        _sheet.Let(write);
        _titleHeight = TitleRoom();
        SettingsUI.Place(_title.Input.Slot, 0f, _titleTop, _width, _titleHeight);
        string built = Layout();
        if (built != _built)
        {
            _built = built;
            LayFoot();
        }
        foreach (var refresh in _live)
            refresh();
        string meta = entry.WritingBy.Target is { IsDestroyed: false, IsLocal: false } other
            ? BoardLocale.IsWriting(other.UserName.Value ?? string.Empty).Resolve()
            : BoardWords.Edited(entry);
        if (_meta.Content.Value != meta)
            _meta.Content.Value = meta;
    }

    private float SheetTop => _titleTop + _titleHeight + 4f;

    private float TitleRoom()
        => MathF.Max(TitleHeight, _parts.Height(_title.Input.Text.Value ?? string.Empty, TitleSize, _width - 4f, most: 3, strong: true) + 10f);

    private string Layout()
    {
        string built = $"{(int)_open}/{_parts.Generation}/{_titleHeight}";
        switch (_open)
        {
            case PagePart.Who:
                _here.Clear();
                _surface.World!.GetAllUsers(_here);
                foreach (var user in _here)
                    built += "/" + user.UserName.Value;
                built += "/" + ((Entry as KanbanCard)?.Who.Value ?? string.Empty);
                break;
            case PagePart.Move:
                foreach (var (key, name) in _host.Places)
                    built += "/" + key + name;
                break;
        }
        return built;
    }

    private void LayFoot()
    {
        _live.Clear();
        _days = null;
        _name = null;
        if (_foot is { IsDestroyed: false })
            _foot.Destroy();

        var buttons = new List<(LocaleText Words, string Icon, PagePart Part, Func<string>? Says)>
        {
            (BoardLocale.TickBox, "check", PagePart.None, null),
            (BoardLocale.Day, "calendar", PagePart.Day, () => Entry is { } e && BoardDay.Read(e.Day.Value, out var day) ? BoardDay.Say(day) : BoardLocale.Day.Resolve()),
            (BoardLocale.Colour, string.Empty, PagePart.Colour, null),
        };
        if (_host.HasPeople)
            buttons.Add((BoardLocale.Who, "friends", PagePart.Who, () => Entry is KanbanCard { People: { Length: > 0 } people } ? string.Join(", ", people) : BoardLocale.Who.Resolve()));
        if (_host.HasPlaces)
            buttons.Add((BoardLocale.MoveTo, "move", PagePart.Move, null));
        buttons.Add((BoardLocale.More, "more", PagePart.More, null));

        int across = buttons.Count > 4 ? 3 : _width < 420f ? 2 : buttons.Count;
        int rows = (buttons.Count + across - 1) / across;
        float bars = rows * BoardParts.Control + (rows - 1) * BoardParts.Gap;
        float part = PartHeight();
        float room = _height - MetaHeight - BoardParts.Gap;
        float foot = bars + (part > 0f ? part + BoardParts.Gap : 0f);
        float sheet = room - SheetTop - foot - BoardParts.Gap;
        bool covered = sheet < LeastSheet;
        if (_sheet.Strip.Slot.ActiveSelf.Value == covered)
            _sheet.Strip.Slot.ActiveSelf.Value = !covered;
        if (!covered)
            _sheet.Strip.Frame(0f, SheetTop, _width, sheet);

        _foot = BoardParts.Box(_slot, "Foot", 0f, room - foot, _width, foot);
        if (part > 0f)
            LayPart(_foot, part);
        float top = foot - bars;
        // the day button has to fit the longest day label, its picture only counts when there is room
        string longest = BoardDay.Longest(_parts);
        var widths = BoardChip.Split(_width, across, buttons.Count, (i, icons) => MathF.Max(BoardChip.Need(_parts, buttons[i].Words.Resolve(), icons),
            buttons[i].Part == PagePart.Day ? BoardChip.Need(_parts, longest, icon: false) : 0f));
        var chips = new List<BoardChip>(buttons.Count);
        for (int i = 0; i < buttons.Count; i++)
        {
            var (words, icon, opens, says) = buttons[i];
            var chip = _parts.Chip(_foot, words, opens == PagePart.None ? _sheet.ToggleTick : () => Fold(opens),
                Before(widths, i % across), top + i / across * (BoardParts.Control + BoardParts.Gap), widths[i % across]);
            bool dot = opens == PagePart.Colour;
            chips.Add(dot ? chip.WithDot() : chip.With(icon));
            // the tick box goes on the line being typed in, so this press must not nick its bloody focus
            if (opens == PagePart.None)
            {
                chip.Inner.Button.UnfocusOnPress.Value = false;
                chip.Slot.AttachComponent<KeepsTyping>();
            }
            _live.Add(() =>
            {
                chip.Paint(on: opens != PagePart.None && _open == opens, can: _surface.MayWrite || opens == PagePart.More);
                if (says != null)
                    chip.Say(says());
                if (dot && Entry is { } entry)
                    chip.Dot(BoardPaint.Dot(entry.Colour.Value).WithAlpha(_surface.MayWrite ? 1f : 0.45f));
            });
        }
        if (rows > 1)
            Stack(chips, across);
        else
            BoardChip.Group(chips, stacked: false);
    }

    private static float Before(float[] widths, int at)
    {
        float x = 0f;
        for (int i = 0; i < at; i++)
            x += widths[i] + BoardParts.Gap;
        return x;
    }

    private float PartHeight() => _open switch
    {
        PagePart.Day => DayGrid.Height,
        PagePart.Colour => Swatch + 4f,
        PagePart.Who => FlowHeight(PeopleWords()) + BoardParts.Gap + BoardParts.Control,
        PagePart.Move => FlowHeight(PlaceWords()) + BoardParts.Gap + BoardParts.Control,
        PagePart.More => (_host.Actions.Count + 1) / 2 * (BoardParts.Control + BoardParts.Gap) - BoardParts.Gap,
        _ => 0f,
    };

    private void LayPart(Slot on, float height)
    {
        switch (_open)
        {
            case PagePart.Day:
                _days = new DayGrid(_parts, on, 0f, 0f, _width, Entry!.Day.Value ?? string.Empty,
                    day => Change(BoardLocale.StepDay, entry => _surface.Set(entry, entry.Day, day)));
                _live.Add(() => _days?.Pick(Entry!.Day.Value ?? string.Empty));
                break;
            case PagePart.Colour:
                LayColours(on);
                break;
            case PagePart.Who:
                LayPeople(on);
                break;
            case PagePart.Move:
                LayPlaces(on);
                break;
            case PagePart.More:
                LayMore(on);
                break;
        }
    }

    private void Change(LocaleText step, Action<WrittenEntry> act)
    {
        if (Entry is { IsDestroyed: false } entry)
            _surface.Do(step, entry, () => act(entry));
    }

    private void LayColours(Slot on)
    {
        float each = MathF.Min(64f, (_width - BoardParts.Gap * (BoardPaint.All.Length - 1)) / BoardPaint.All.Length);
        for (int i = 0; i < BoardPaint.All.Length; i++)
        {
            var colour = BoardPaint.All[i];
            var chip = _parts.Chip(on, colour.ToString(), string.Empty, () => Change(BoardLocale.StepColour, entry => _surface.Set(entry, entry.Colour, colour)),
                i * (each + BoardParts.Gap), 2f, each, Swatch);
            chip.Inner.Button.Tip.Value = BoardPaint.Name(colour).Resolve();
            var hue = colour == BoardColour.Plain ? DashTheme.SurfacePressed : color.Lerp(DashTheme.Surface, BoardPaint.Hue(colour), 0.62f);
            _live.Add(() =>
            {
                bool picked = Entry!.Colour.Value == colour;
                chip.Inner.SetPaint(hue, hue, picked ? DashTheme.Text : DashTheme.Outline, DashTheme.Text, picked ? 2f : 1f);
            });
        }
    }

    private List<string> PeopleWords()
    {
        var names = new List<string>();
        _here.Clear();
        _surface.World!.GetAllUsers(_here);
        foreach (var user in _here)
        {
            if (user.UserName.Value is { Length: > 0 } name && !names.Contains(name))
                names.Add(name);
        }
        foreach (string name in (Entry as KanbanCard)?.People ?? Array.Empty<string>())
        {
            if (!names.Contains(name))
                names.Add(name);
        }
        return names;
    }

    private List<string> PlaceWords()
    {
        var names = new List<string>();
        foreach (var (_, name) in _host.Places)
            names.Add(name);
        return names;
    }

    private float Wide(string words) => System.Math.Clamp(_parts.Width(words, BoardParts.FontSmall) + 28f, 70f, _width);

    private float FlowHeight(List<string> names)
    {
        float x = 0f, y = 0f;
        foreach (string name in names)
        {
            float wide = Wide(name);
            if (x > 0f && x + wide > _width)
            {
                x = 0f;
                y += 34f + BoardParts.Gap;
            }
            x += wide + BoardParts.Gap;
        }
        return names.Count == 0 ? 0f : y + 34f;
    }

    private void Flow(Slot on, List<string> names, Action<int> press, Func<int, bool> isOn)
    {
        float x = 0f, y = 0f;
        for (int i = 0; i < names.Count; i++)
        {
            int at = i;
            float wide = Wide(names[i]);
            if (x > 0f && x + wide > _width)
            {
                x = 0f;
                y += 34f + BoardParts.Gap;
            }
            var chip = _parts.Chip(on, "Name", names[i], () => press(at), x, y, wide, 34f);
            _live.Add(() => chip.Paint(on: isOn(at), can: _surface.MayWrite));
            x += wide + BoardParts.Gap;
        }
    }

    private void LayPeople(Slot on)
    {
        var names = PeopleWords();
        Flow(on, names, i => Toggle(names[i]), i => Entry is KanbanCard card && Array.IndexOf(card.People, names[i]) >= 0);
        float top = FlowHeight(names) + BoardParts.Gap;
        const float add = 90f;
        var field = BoardParts.Box(on, "TypedName", 0f, top, _width - add - BoardParts.Gap, BoardParts.Control);
        _name = DashTextField.Attach(field, _parts.Regular, BoardParts.FontSmall, BoardLocale.TypeName.Resolve(), 0);
        _name.EditingFinished += (_, name) => AddTyped(name);
        _parts.Chip(on, BoardLocale.Add, () => AddTyped(_name?.Text.Value), _width - add, top, add).With("plus");
    }

    private void AddTyped(string? name)
    {
        name = (name ?? string.Empty).Replace('\n', ' ').Trim();
        if (name.Length == 0 || Entry is not KanbanCard card || Array.IndexOf(card.People, name) >= 0)
            return;
        Toggle(name);
    }

    private void Toggle(string name) => Change(BoardLocale.StepWho, entry =>
    {
        var card = (KanbanCard)entry;
        var people = new List<string>(card.People);
        if (!people.Remove(name))
            people.Add(name);
        _surface.Set(card, card.Who, string.Join('\n', people));
    });

    private void LayPlaces(Slot on)
    {
        var places = new List<(string Key, string Name)>(_host.Places);
        Flow(on, PlaceWords(), i => _host.MoveTo(Entry!, places[i].Key, atEnd: true), i => _host.PlaceOf(Entry!) == places[i].Key);
        float top = FlowHeight(PlaceWords()) + BoardParts.Gap;
        float half = (_width - BoardParts.Gap) * 0.5f;
        var first = _parts.Chip(on, BoardLocale.ToTop, () => _host.MoveTo(Entry!, _host.PlaceOf(Entry!), atEnd: false), 0f, top, half);
        var last = _parts.Chip(on, BoardLocale.ToBottom, () => _host.MoveTo(Entry!, _host.PlaceOf(Entry!), atEnd: true), half + BoardParts.Gap, top, half);
        _live.Add(() => { first.Paint(on: false, can: _surface.MayWrite); last.Paint(on: false, can: _surface.MayWrite); });
    }

    private void LayMore(Slot on)
    {
        var chips = new List<BoardChip>(_host.Actions.Count);
        var widths = BoardChip.Split(_width, 2, _host.Actions.Count, (i, icons) => MathF.Max(BoardChip.Need(_parts, _host.Actions[i].Words.Resolve(), icons),
            _host.Actions[i].WordsOn.IsEmpty ? 0f : BoardChip.Need(_parts, _host.Actions[i].WordsOn.Resolve(), icons)));
        for (int i = 0; i < _host.Actions.Count; i++)
        {
            var action = _host.Actions[i];
            var chip = _parts.Chip(on, action.Words, () => { if (Entry is { IsDestroyed: false } entry) action.Press(entry); },
                Before(widths, i % 2), i / 2 * (BoardParts.Control + BoardParts.Gap), widths[i % 2]).With(action.Icon);
            chips.Add(chip);
            _live.Add(() =>
            {
                bool on = action.On?.Invoke(Entry!) == true;
                chip.Paint(on, can: _surface.MayWrite || action.Reads, warns: action.Warns);
                if (!action.WordsOn.IsEmpty)
                    chip.Say((on ? action.WordsOn : action.Words).Resolve());
            });
        }
        Stack(chips, 2);
    }

    private static void Stack(List<BoardChip> chips, int across)
    {
        for (int column = 0; column < across; column++)
        {
            var over = new List<BoardChip>();
            for (int i = column; i < chips.Count; i += across)
                over.Add(chips[i]);
            BoardChip.Group(over, stacked: true);
        }
    }
}
