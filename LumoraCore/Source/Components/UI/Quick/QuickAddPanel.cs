// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class QuickAddPanel
{
    private const float Wide = 520f;
    private const float Narrowest = 330f;
    private const float Between = 20f;
    private const float Pad = 18f;
    private const float PadTop = 16f;
    private const float TitleHeight = 30f;
    private const float ChipHeight = 38f;
    private const float ChipGap = 7f;
    // only used when the normal sizes dont fit without scrolling
    private const float ChipHeightTight = 36f;
    private const float ChipGapTight = 5f;
    private const float HeadingHeight = 16f;
    private const float FieldHeight = 34f;
    private const float LeastText = 11.5f;

    private sealed class Chip
    {
        public MenuEntry? Entry;
        public QuickPins.Kind Kind;
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Image Mark = null!;
        public bool Hovered;
    }

    private readonly Dashboard _dash;
    private readonly QuickMenu _menu;
    private readonly Slot _slot;
    private readonly RectTransform _rect;
    private readonly StackLayer _sheet;
    private readonly Text _title;
    private readonly Slot _back;
    private readonly Slot _allView;
    private readonly ScrollRect _scroll;
    private readonly DashScrollbar _bar;
    private readonly Slot _all;
    private readonly RectTransform _allRect;
    private readonly Text[] _headings = new Text[3];
    private readonly List<Chip> _chips = new();
    private readonly Slot _pickView;
    private readonly Slot _listHost;
    private readonly RectTransform _listRect;
    private readonly TextInput _find;
    private readonly Text _full;
    private QuickWorldFeed? _feed;
    private QuickPickList? _list;
    private QuickPins.Kind? _picking;
    private string _text = string.Empty;
    private int _seenWorlds = -1;
    private AvatarShelf.Reading? _seenAvatars;
    private bool _dirty;
    private float2 _laidCanvas;
    private float2 _laidPanel;

    public bool Open => !_slot.IsDestroyed && _slot.ActiveSelf.Value;
    public Slot Slot => _slot;
    public QuickPins.Kind? Picking => _picking;
    public QuickPickList? List => _list;
    public TextInput Find => _find;
    public Slot CloseSlot { get; }
    public Slot BackSlot => _back;
    public bool Beside { get; private set; }
    public Slot? ChipOf(string id) => _chips.Find(c => c.Entry?.Id == id)?.Slot;
    public Slot? ChipOf(QuickPins.Kind kind) => _chips.Find(c => c.Entry == null && c.Kind == kind)?.Slot;

    public QuickAddPanel(Dashboard dash, QuickMenu menu, Action close)
    {
        _dash = dash;
        _menu = menu;
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        _slot = SettingsUI.Child(menu.Slot, "AddPanel", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        _slot.AttachComponent<DrawBatchRoot>();
        // needs a layer of its own, on a small canvas it lies over the menu and all of the
        // menu has to stay under it - xlinka
        _slot.OrderOffset.Value = 90;
        _sheet = _slot.AttachComponent<StackLayer>();
        _rect = SettingsUI.Rect(_slot);
        SettingsUI.Panel(_slot, DashTheme.Panel, BigPaint.CardRim, 18f).Material.Target = dash.BackingMaterial!;
        _slot.AttachComponent<PointerElement>();

        _title = SettingsUI.Label(_slot, "Title", dash.FontBold.Target ?? semibold, 18f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero, shrinkToFit: true);
        _title.HitTarget.Value = false;
        _title.AutoSizeFloor.Value = LeastText;
        _back = SettingsUI.Child(_slot, "Back", new float2(0f, 1f), new float2(0f, 1f), new float2(Pad, -(PadTop + TitleHeight)), new float2(Pad + TitleHeight, -PadTop));
        BigTitleRow.IconButton(dash, _back, "back", 14f, QuickLocale.Back, () => Pick(null), plated: true);
        CloseSlot = SettingsUI.Child(_slot, "Close", new float2(1f, 1f), new float2(1f, 1f), new float2(-(Pad + TitleHeight), -(PadTop + TitleHeight)), new float2(-Pad, -PadTop));
        BigTitleRow.IconButton(dash, CloseSlot, "close", 12f, QuickLocale.Close, close, plated: true);

        _allView = SettingsUI.Fill(_slot, "All", Pad - 4f, 4f, Pad - 4f, PadTop + TitleHeight + 4f);
        var view = SettingsUI.Fill(_allView, "Viewport");
        view.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = view.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _all = SettingsUI.Child(view, "Content", new float2(0f, 1f), new float2(1f, 1f), new float2(4f, -100f), new float2(-4f, 0f));
        _allRect = SettingsUI.Rect(_all);
        if (Canvas.ScrollRenderOffset)
            _all.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _allRect;
        _bar = BigPane.SlimBar(_allView, 0f);
        _bar.Bind(_scroll, SettingsUI.Rect(view), _allRect);
        for (int i = 0; i < 3; i++)
        {
            _headings[i] = SettingsUI.Label(_all, "Heading" + i, semibold, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            _headings[i].HitTarget.Value = false;
            LocaleTextRegistry.Bind(_headings[i], i switch { 0 => QuickEditLocale.GoTo, 1 => QuickEditLocale.AddDo, _ => QuickEditLocale.AddYours });
        }
        foreach (var entry in MenuEntries.All)
            AddChip(new Chip { Entry = entry }, entry.Icon, entry.Hue, entry.Label, entry.Hint, () => Toggle(entry));
        AddOpener(QuickPins.Kind.World, QuickEditLocale.AWorld);
        AddOpener(QuickPins.Kind.Avatar, QuickEditLocale.AnAvatar);
        AddOpener(QuickPins.Kind.Friend, QuickEditLocale.AFriend);

        _pickView = SettingsUI.Fill(_slot, "Pick", Pad, 14f, Pad, PadTop + TitleHeight + 12f);
        var field = SettingsUI.Child(_pickView, "Find", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -FieldHeight), float2.Zero);
        field.AttachComponent<DrawBatchRoot>();
        _find = DashTextField.Attach(field, dash.Font.Target, DashTheme.FontSmall, string.Empty, 64);
        _find.EditingChanged += (_, value) => Typed(value);
        _find.Text.OnChanged += _ => Typed(_find.Text.Value ?? string.Empty);
        _find.EditingFinished += (_, value) =>
        {
            Typed(value);
            _feed?.SearchNow();
        };
        _listHost = SettingsUI.Fill(_pickView, "List", 0f, 0f, 0f, FieldHeight + 10f);
        _listRect = SettingsUI.Rect(_listHost);
        _pickView.ActiveSelf.Value = false;

        _full = SettingsUI.Label(_slot, "Full", semibold, LeastText, DashTheme.Warning, TextHorizontalAlignment.Center,
            float2.Zero, new float2(1f, 0f), new float2(Pad, 2f), new float2(-Pad, 18f), shrinkToFit: true);
        _full.AutoSizeFloor.Value = LeastText;
        _full.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_full, QuickEditLocale.Full);
        _full.Slot.ActiveSelf.Value = false;
        _slot.ActiveSelf.Value = false;
    }

    private void AddOpener(QuickPins.Kind kind, in LocaleText label)
        => AddChip(new Chip { Kind = kind }, QuickHomePage.IconOf(kind), QuickHomePage.HueOf(kind), label, default, () => Pick(kind));

    private void AddChip(Chip chip, string icon, in color hue, in LocaleText label, in LocaleText hint, Action press)
    {
        var slot = chip.Slot = SettingsUI.Child(_all, "Chip " + (chip.Entry?.Id ?? chip.Kind.ToString()), new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        chip.Plate = SettingsUI.Panel(slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        Glyph(SettingsUI.Child(slot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(11f, -8.5f), new float2(28f, 8.5f)), icon, hue);
        var text = SettingsUI.Label(slot, "Text", _dash.FontSemibold.Target ?? _dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(37f, 0f), new float2(-28f, 0f), shrinkToFit: true);
        text.AutoSizeFloor.Value = LeastText;
        text.HitTarget.Value = false;
        LocaleTextRegistry.Bind(text, label);
        chip.Mark = Glyph(SettingsUI.Child(slot, "Mark", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-22f, -5.5f), new float2(-11f, 5.5f)), "plus", DashTheme.TextDim);
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => press();
        if (!hint.IsEmpty)
            LocaleTextRegistry.Bind(button.Tip, hint);
        button.HoverEntered += _ => { chip.Hovered = true; Paint(chip); };
        button.HoverExited += _ => { chip.Hovered = false; Paint(chip); };
        _chips.Add(chip);
    }

    private Image Glyph(Slot slot, string icon, in color tint)
    {
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = _dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = tint;
        return image;
    }

    public void Show()
    {
        if (Open)
            return;
        _slot.ActiveSelf.Value = true;
        _laidCanvas = default;
        Pick(null);
        _scroll.AbsolutePosition = float2.Zero;
        Poll();
    }

    public void Hide()
    {
        if (!Open)
            return;
        Pick(null);
        _slot.ActiveSelf.Value = false;
        _menu.PanelShift = 0f;
        if (!Beside)
            _dash.SetStackHeight(0);
    }

    // true = went back from a pick list to everything, false = there was no list open
    public bool Back()
    {
        if (_picking == null)
            return false;
        Pick(null);
        return true;
    }

    public void Poll()
    {
        if (!Open)
            return;
        Layout();
        foreach (var chip in _chips)
            Paint(chip);
        if (_picking != null)
            PollList();
        else
            _bar.Refresh();
    }

    private void Layout()
    {
        var canvas = _dash.Size.Value;
        var panel = _menu.PanelSize;
        if (canvas == _laidCanvas && panel == _laidPanel)
            return;
        _laidCanvas = canvas;
        _laidPanel = panel;
        float room = canvas.x - Dashboard.Outer * 2f - panel.x - Between;
        Beside = room >= Narrowest;
        _sheet.Lift.Value = Beside ? 0f : DashWorkspace.LiftStep;
        _dash.SetStackHeight(Beside ? 0 : 1);
        float width = Beside ? MathF.Min(Wide, room) : panel.x;
        const float Around = PadTop + TitleHeight + 4f + 4f;
        float height = Around + LayAll(width - Pad * 2f, ChipHeight, ChipGap);
        if (height > panel.y)
            height = Around + LayAll(width - Pad * 2f, ChipHeightTight, ChipGapTight);
        height = Beside ? MathF.Min(height, panel.y) : panel.y;
        // the menu and this panel are centred as a pair, so the menu moves over by half of what was added beside it
        float shift = Beside ? (width + Between) * 0.5f : 0f;
        _menu.PanelShift = shift;
        float left = Beside ? panel.x * 0.5f - shift + Between : -panel.x * 0.5f;
        SettingsUI.SetOffsets(_rect, new float2(left, panel.y * 0.5f - height), new float2(left + width, panel.y * 0.5f));
    }

    private float LayAll(float width, float chipHeight, float gap)
    {
        int across = width >= 440f ? 3 : width >= 260f ? 2 : 1;
        float cell = (width - gap * (across - 1)) / across;
        float top = 4f;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0)
                top += 12f;
            SettingsUI.SetOffsets(SettingsUI.Rect(_headings[i].Slot), new float2(0f, -(top + HeadingHeight)), new float2(0f, -top));
            top += HeadingHeight + 7f;
            int at = 0;
            foreach (var chip in _chips)
            {
                if ((chip.Entry == null ? 2 : chip.Entry.Group == QuickLayout.Group.Go ? 0 : 1) != i)
                    continue;
                bool offered = chip.Entry?.IsOffered != false;
                ListingStyle.SetActive(chip.Slot, offered);
                if (!offered)
                    continue;
                SettingsUI.Place(chip.Slot, at % across * (cell + gap), top + at / across * (chipHeight + gap), cell, chipHeight);
                at++;
            }
            top += (at + across - 1) / across * (chipHeight + gap) - gap;
        }
        top += 12f;
        SettingsUI.SetOffsets(_allRect, new float2(4f, -top), new float2(-4f, 0f));
        _scroll.SetContentExtent(top);
        return top;
    }

    private void Paint(Chip chip)
    {
        SettingsUI.SetFill(chip.Plate, chip.Hovered ? DashTheme.SurfaceHover : DashTheme.Surface);
        bool on = chip.Entry != null && QuickLayout.Has(chip.Entry.Id);
        var texture = _dash.IconProvider(on ? "check" : "plus");
        if (!ReferenceEquals(chip.Mark.Texture.Target, texture))
            chip.Mark.Texture.Target = texture;
        SettingsUI.SetTint(chip.Mark, on ? DashTheme.Positive : DashTheme.TextDim);
    }

    private void Toggle(MenuEntry entry)
    {
        bool held = true;
        if (QuickLayout.Has(entry.Id))
            QuickLayout.Remove(entry.Id);
        else
            held = QuickLayout.Add(entry.Id, entry.Group);
        ListingStyle.SetActive(_full.Slot, !held);
        foreach (var chip in _chips)
            Paint(chip);
    }

    private void Pick(QuickPins.Kind? kind)
    {
        bool listed = kind != null;
        _picking = kind;
        ListingStyle.SetActive(_allView, !listed);
        ListingStyle.SetActive(_pickView, listed);
        ListingStyle.SetActive(_back, listed);
        ListingStyle.SetActive(_full.Slot, false);
        SettingsUI.SetOffsets(SettingsUI.Rect(_title.Slot), new float2(listed ? Pad + TitleHeight + 12f : Pad, -(PadTop + TitleHeight)),
            new float2(-(Pad + TitleHeight + 10f), -PadTop));
        LocaleTextRegistry.Bind(_title, kind switch
        {
            QuickPins.Kind.World => QuickEditLocale.PickWorld,
            QuickPins.Kind.Avatar => QuickEditLocale.PickAvatar,
            QuickPins.Kind.Friend => QuickEditLocale.PickFriend,
            _ => QuickEditLocale.AddTitle,
        });
        if (!listed)
            return;
        LocaleTextRegistry.Bind(_find.Placeholder, kind switch
        {
            QuickPins.Kind.World => QuickEditLocale.FindWorld,
            QuickPins.Kind.Avatar => QuickEditLocale.FindAvatar,
            _ => QuickEditLocale.FindFriend,
        });
        // its own feed so a search typed here doesnt change the worlds page
        _feed ??= new QuickWorldFeed(_slot.AddSlot("Pictures"));
        _list ??= new QuickPickList(_dash, _listHost, _feed, Press, NearEnd);
        if (!string.IsNullOrEmpty(_find.Text.Value))
            _find.Text.Value = string.Empty;
        Typed(string.Empty);
        if (kind == QuickPins.Kind.World)
        {
            _feed.Wake();
            _feed.Show(QuickWorldFeed.List.Saved);
            _feed.Show(QuickWorldFeed.List.Mine);
        }
        _dirty = true;
        _list.ToTop();
        PollList();
    }

    private void Typed(string text)
    {
        text = text.Trim();
        if (text == _text)
            return;
        _text = text;
        _feed?.Type(_picking == QuickPins.Kind.World ? text : string.Empty);
        _dirty = true;
        _list?.ToTop();
    }

    private void NearEnd()
    {
        if (_picking != QuickPins.Kind.World || _feed == null)
            return;
        if (_text.Length > 0)
        {
            _feed.Further(QuickWorldFeed.List.Found);
            return;
        }
        _feed.Further(QuickWorldFeed.List.Saved);
        _feed.Further(QuickWorldFeed.List.Mine);
    }

    private void Press(QuickPickList.Choice choice)
    {
        bool held = true;
        if (QuickPins.Has(choice.Kind, choice.Id))
            QuickPins.Remove(choice.Kind, choice.Id);
        else
            held = QuickPins.Add(choice.Kind, choice.Id, choice.Name, choice.Picture);
        ListingStyle.SetActive(_full.Slot, !held);
        _list?.Refresh(_listRect.ArrangedRect.height);
    }

    private void PollList()
    {
        if (_list == null || _feed == null)
            return;
        bool changed = _dirty;
        int worlds = _feed.Version;
        switch (_picking)
        {
            case QuickPins.Kind.World:
                changed |= worlds != _seenWorlds;
                _seenWorlds = worlds;
                break;
            case QuickPins.Kind.Avatar:
                AvatarShelf.Want();
                changed |= !ReferenceEquals(_seenAvatars, AvatarShelf.Current);
                _seenAvatars = AvatarShelf.Current;
                break;
            default:
                // friends change by themselves, always read again since its only a walk over a list in memory
                changed = true;
                break;
        }
        _dirty = false;
        if (changed)
        {
            var (choices, note) = _picking switch
            {
                QuickPins.Kind.World => Worlds(_feed),
                QuickPins.Kind.Avatar => Avatars(),
                _ => Friends(),
            };
            _list.Set(choices, note.Resolve());
        }
        _list.Refresh(_listRect.ArrangedRect.height);
    }

    private LocaleText Nothing(in LocaleText own) => _text.Length > 0 ? QuickEditLocale.NoMatch(_text) : own;

    private (List<QuickPickList.Choice>, LocaleText) Worlds(QuickWorldFeed feed)
    {
        var choices = new List<QuickPickList.Choice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Take(QuickWorldFeed.List list)
        {
            foreach (var world in feed.Entries(list))
            {
                // an unpublished session just ends and would leave a dead button on the menu - xlinka
                if ((world.Published || world.IsSave) && seen.Add(world.Key))
                    choices.Add(new QuickPickList.Choice(QuickPins.Kind.World, world.Key, world.Name, QuickWorldWords.CreatorLine(world), world.PictureHash) { World = world });
            }
        }
        if (_text.Length > 0)
        {
            Take(QuickWorldFeed.List.Found);
            return (choices, StateNote(feed.StateOf(QuickWorldFeed.List.Found)));
        }
        Take(QuickWorldFeed.List.Been);
        Take(QuickWorldFeed.List.Saved);
        Take(QuickWorldFeed.List.Mine);
        return (choices, StateNote(feed.StateOf(QuickWorldFeed.List.Been)));
    }

    private LocaleText StateNote(QuickWorldFeed.State state) => state switch
    {
        QuickWorldFeed.State.Loading => QuickEditLocale.Looking,
        QuickWorldFeed.State.Offline => QuickEditLocale.CantReach,
        _ => Nothing(QuickEditLocale.NoWorlds),
    };

    private (List<QuickPickList.Choice>, LocaleText) Avatars()
    {
        var choices = new List<QuickPickList.Choice>();
        var shelf = AvatarShelf.Current;
        foreach (var avatar in shelf.All)
        {
            if (Matches(avatar.Name))
                choices.Add(new QuickPickList.Choice(QuickPins.Kind.Avatar, avatar.Id, avatar.Name, string.Empty, avatar.Entry.ThumbnailHash));
        }
        choices.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return (choices, shelf.State switch
        {
            AvatarShelf.Progress.SignedOut => QuickEditLocale.SignInFirst,
            AvatarShelf.Progress.Loading => QuickEditLocale.Looking,
            AvatarShelf.Progress.Unreachable => QuickEditLocale.CantReach,
            _ => Nothing(QuickEditLocale.NoAvatars),
        });
    }

    private (List<QuickPickList.Choice>, LocaleText) Friends()
    {
        var choices = new List<QuickPickList.Choice>();
        var social = Engine.Current?.Social;
        if (social?.SelfId == null)
            return (choices, QuickEditLocale.SignInFirst);
        if (!social.IsReady)
            return (choices, QuickEditLocale.Looking);
        foreach (var friend in social.Friends)
        {
            if (Matches(friend.Username))
            {
                choices.Add(new QuickPickList.Choice(QuickPins.Kind.Friend, friend.UserId, friend.Username, PeopleFormat.WhereLine(friend.Presence), friend.AvatarHash)
                {
                    Moving = friend.AnimatedPictures,
                    Mode = friend.Presence.Mode,
                });
            }
        }
        choices.Sort(static (a, b) =>
        {
            int online = PeopleFormat.IsOnline(b.Mode).CompareTo(PeopleFormat.IsOnline(a.Mode));
            return online != 0 ? online : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        });
        return (choices, Nothing(QuickEditLocale.NoFriends));
    }

    private bool Matches(string name) => _text.Length == 0 || name.Contains(_text, StringComparison.CurrentCultureIgnoreCase);
}
