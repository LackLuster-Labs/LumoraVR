// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the worn avatar, builder tools are in the studio
internal sealed class BigAvatarWorn
{
    private const float LeftWidth = 270f;
    private const float Gap = 14f;
    private const float Space = 8f;
    private const float ArtInset = 6f;
    private const float WordsHeight = 62f;
    private const float FitRow = 54f;
    private const float HintLine = 15f;
    private const float FoldUnder = 620f;
    private const float FoldedControls = 300f;

    public readonly Slot Slot;
    private readonly BigAvatarsPage _page;
    private readonly Dashboard _dash;
    private readonly BigPane _pane;
    private readonly Slot _card;
    private readonly Slot _artSlot;
    private readonly BigAvatarArt _art;
    private readonly Text _name;
    private readonly Text _line;
    private readonly BigAction _first;
    private readonly BigAction _save;
    private readonly BigAction _takeOff;
    private readonly Slot _fit;
    private readonly Text _heightWords;
    private readonly Text _sizeWords;
    private readonly BigAction _heightSet;
    private readonly BigAction _sizeReset;
    private readonly Slot _controls;
    private readonly Text _noControls;
    private readonly Slot _rowsHost;
    private readonly ListingView _rows;
    private readonly ListingItemSource _items = new();
    private readonly DashScrollbar _bar;
    private readonly BigAvatarControlTemplate _cells;
    private readonly List<Component> _found = new();
    private readonly List<(Slot Row, Text Hint)> _fitLines = new();
    private Slot? _worn;
    private AvatarShelf.Avatar? _avatar;
    private BigAvatarPictures.Picture? _picture;
    private string? _heldHash;
    private float2 _room;
    private float _artShape = 1f;
    private bool _busy;
    private bool _read;

    public string NameShown => _name.Content.Value;
    public string LineShown => _line.Content.Value;
    public string HeightShown => _heightWords.Content.Value;
    public string SizeShown => _sizeWords.Content.Value;
    public string NoControlsShown => _noControls.Slot.ActiveSelf.Value ? _noControls.Content.Value : string.Empty;
    public int ControlCount => _found.Count;
    public BigAction FirstButton => _first;
    public BigAction SaveButton => _save;
    public BigAction TakeOffButton => _takeOff;
    public BigAction HeightButton => _heightSet;
    public BigAction SizeButton => _sizeReset;
    public ListingView Controls => _rows;

    public BigAvatarWorn(BigAvatarsPage page, Dashboard dash, Slot host)
    {
        Slot = host;
        _page = page;
        _dash = dash;
        _pane = new BigPane(host);
        var root = _pane.Content;
        var regular = dash.Font.Target;
        var semibold = dash.FontSemibold.Target ?? regular;
        var bold = dash.FontBold.Target ?? semibold;
        var hue = BigAvatarsPage.Hue;

        _card = Card(root, "Worn");
        _artSlot = SettingsUI.Fill(_card, "Art", ArtInset, WordsHeight, ArtInset, ArtInset);
        _art = new BigAvatarArt(_artSlot, bold, DashTheme.RadiusCard - 2f, 64f);
        _name = SettingsUI.Label(_card, "Name", bold, 19f, DashTheme.Text, TextHorizontalAlignment.Center,
            float2.Zero, new float2(1f, 0f), new float2(12f, 30f), new float2(-12f, 56f), shrinkToFit: true);
        _name.HitTarget.Value = false;
        _line = SettingsUI.Label(_card, "Line", regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
            float2.Zero, new float2(1f, 0f), new float2(12f, 10f), new float2(-12f, 30f), shrinkToFit: true);
        _line.HitTarget.Value = false;

        _first = new BigAction(dash, At(root, "First"), "avatar", BigAvatarLocale.ItsPage, hue, BigAction.Look.Plain, PressFirst);
        _save = new BigAction(dash, At(root, "Save"), "save", BigAvatarLocale.SaveChanges, hue, BigAction.Look.Plain, SaveWorn);
        _takeOff = new BigAction(dash, At(root, "TakeOff"), "undo", BigAvatarLocale.TakeOff, DashTheme.TextDim, BigAction.Look.Plain, TakeOff);

        _fit = Card(root, "Fit");
        Heading(_fit, semibold, BigAvatarLocale.Fit);
        (_heightWords, _heightSet) = FitLine(dash, "walk", BigAvatarLocale.HeightLine, BigAvatarLocale.HeightSet, SetHeight);
        (_sizeWords, _sizeReset) = FitLine(dash, "scale", BigAvatarLocale.SizeLine, BigAvatarLocale.SizeReset, ResetSize);

        _controls = Card(root, "Controls");
        Heading(_controls, semibold, BigAvatarLocale.Controls);
        _noControls = SettingsUI.Label(_controls, "None", regular, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(18f, -86f), new float2(-18f, -38f));
        _noControls.WordWrap.Value = true;
        _noControls.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _noControls.HitTarget.Value = false;
        _rowsHost = SettingsUI.Fill(_controls, "Rows", 18f, 12f, 18f, 40f);
        var viewport = SettingsUI.Fill(_rowsHost, "Viewport");
        _cells = new BigAvatarControlTemplate(dash);
        var style = new ListingStyle { Font = regular, RowSpacing = 8f, RowPadding = 0f };
        _rows = ListingView.Attach(viewport, style, new ListingTemplateMapper().Map<BigAvatarControlItem>(_cells).Map<BigAvatarGroupItem>(new BigAvatarGroupTemplate(dash)), _items);
        viewport.GetComponent<Mask>()!.ShowShape.Value = false;
        _rows.Scroll!.RowsActOnRelease.Value = true;
        _bar = BigPane.SlimBar(_rowsHost, 4.5f);
        _bar.Bind(_rows.Scroll, SettingsUI.Rect(viewport), _rows.ContentSlot!.GetComponent<RectTransform>());
    }

    private static Slot At(Slot parent, string name) => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);

    private static Slot Card(Slot parent, string name)
    {
        var slot = At(parent, name);
        slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        return slot;
    }

    private static void Heading(Slot card, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, in LocaleText words)
    {
        var text = SettingsUI.Label(card, "Heading", font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(18f, -33f), new float2(-18f, -13f), shrinkToFit: true);
        text.HitTarget.Value = false;
        LocaleTextRegistry.Bind(text, words);
    }

    private (Text Words, BigAction Button) FitLine(Dashboard dash, string icon, in LocaleText hint, in LocaleText press, Action pressed)
    {
        var row = SettingsUI.Child(_fit, "Line" + _fitLines.Count, new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        var glyph = SettingsUI.Child(row, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(0f, -9f), new float2(18f, 9f)).AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider(icon);
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = BigAvatarsPage.Hue;
        var words = SettingsUI.Label(row, "Words", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(30f, -27f), new float2(-160f, -7f), shrinkToFit: true);
        words.HitTarget.Value = false;
        var line = SettingsUI.Label(row, "Hint", dash.Font.Target, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(30f, -45f), new float2(-160f, -27f));
        line.WordWrap.Value = true;
        line.VerticalAlignment.Value = TextVerticalAlignment.Top;
        LocaleTextRegistry.Bind(line, hint);
        _fitLines.Add((row, line));
        line.HitTarget.Value = false;
        var button = new BigAction(dash, SettingsUI.Child(row, "Press", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-144f, -17f), new float2(0f, 17f)),
            string.Empty, press, BigAvatarsPage.Hue, BigAction.Look.Plain, pressed, centred: true);
        return (words, button);
    }

    public void Show()
    {
        var world = AvatarWear.FocusedWorld;
        var worn = AvatarWear.WornIn(world);
        _avatar = AvatarWear.WornAvatar(world);
        if (!ReferenceEquals(worn, _worn) || !_read)
        {
            _worn = worn;
            _read = true;
            ReadControls();
        }
        string name = _avatar?.Name ?? worn?.Name ?? BigAvatarLocale.PlainName.Resolve();
        ListingStyle.SetText(_name, name);
        LocaleTextRegistry.Bind(_line, worn == null ? BigAvatarLocale.PlainLine : BigAvatarLocale.WornNow);
        string? hash = _avatar?.Entry.ThumbnailHash;
        if (_heldHash != hash)
        {
            var old = _picture;
            _picture = _avatar is { } avatar ? _page.Pictures.Hold(avatar.Entry) : null;
            _page.Pictures.Drop(old);
            _heldHash = hash;
        }
        if (worn == null)
            _first.Set(BigAvatarLocale.Pick, "avatar", BigAction.Look.Main);
        else if (_avatar != null)
            _first.Set(BigAvatarLocale.ItsPage, "avatar", BigAction.Look.Plain);
        else
            _first.Set(BigAvatarLocale.Keep, "save", BigAction.Look.Main);
        ListingStyle.SetActive(_save.Slot, _avatar != null && AvatarWear.OwnItem(world) != null);
        ListingStyle.SetActive(_takeOff.Slot, worn != null);
        LocaleTextRegistry.Bind(_noControls, worn == null ? BigAvatarLocale.PlainControls : BigAvatarLocale.NoControls);
        Lay();
        Step();
    }

    public void Step()
    {
        var world = AvatarWear.FocusedWorld;
        var root = world?.LocalUser?.Root;
        bool scaled = UserScaleContextActions.IsScaled(root);
        string height = BigAvatarLocale.Height(BodyHeight.Describe(EngineSettings.UserHeight)).Resolve();
        ListingStyle.SetText(_heightWords, height);
        float normal = root != null ? AvatarScale.DefaultFor(root) : 1f;
        string times = scaled ? (root!.GlobalScale / MathF.Max(normal, 1e-6f)).ToString("0.##") : string.Empty;
        ListingStyle.SetText(_sizeWords, !scaled ? BigAvatarLocale.SizeNormal.Resolve()
            : UserScaleContextActions.IsLocked(root) ? BigAvatarLocale.SizeLocked(times).Resolve() : BigAvatarLocale.SizeTimes(times).Resolve());
        _sizeReset.SetAvailable(scaled);
        bool free = !_busy && !_page.Coming;
        _first.SetAvailable(free && (_worn == null || _avatar != null || InventorySync.SignedIn));
        _save.SetAvailable(free && InventorySync.SignedIn);
        var refused = AvatarWear.RefusedHere(world);
        _takeOff.SetAvailable(free && refused.IsEmpty, refused.IsEmpty ? string.Empty : refused.Resolve());
        _art.Refresh();
        if (_found.Count > 0)
        {
            _rows.RefreshValues();
            _bar.Refresh();
        }
    }

    public bool Look(float seconds) => _art.Look(seconds);

    private void ReadControls()
    {
        _found.Clear();
        if (_worn is { IsDestroyed: false } worn && (worn.GetComponent<AvatarForm>() ?? OwnParts.Component<AvatarForm>(worn)) is { } form)
        {
            foreach (var part in OwnParts.Components<Component>(form.Slot))
            {
                if (part is AvatarToggle or AvatarSlider or AvatarPad && part.Enabled.Value && AvatarToggle.BelongsTo(part, form))
                    _found.Add(part);
            }
        }
        Cut();
    }

    private static string FolderOf(Component control) => string.Join("  /  ", control switch
    {
        AvatarToggle toggle => toggle.Folders,
        AvatarSlider slider => slider.Folders,
        AvatarPad pad => pad.Folders,
        _ => Array.Empty<string>(),
    });

    private void Cut()
    {
        _items.Clear(string.Empty);
        var folders = new List<string>();
        var held = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
        foreach (var control in _found)
        {
            string folder = FolderOf(control);
            if (!held.TryGetValue(folder, out var list))
            {
                held[folder] = list = new List<Component>();
                if (folder.Length > 0)
                    folders.Add(folder);
            }
            list.Add(control);
        }
        if (held.ContainsKey(string.Empty))
            folders.Insert(0, string.Empty);
        int columns = System.Math.Max(1, _cells.Columns);
        int line = 0;
        foreach (var folder in folders)
        {
            if (folder.Length > 0)
                _items.AddRoot(new BigAvatarGroupItem("group" + line, folder));
            var list = held[folder];
            for (int i = 0; i < list.Count; i += columns)
            {
                var item = new BigAvatarControlItem("line" + line++);
                for (int at = i; at < System.Math.Min(list.Count, i + columns); at++)
                    item.Controls.Add(list[at]);
                _items.AddRoot(item);
            }
        }
        ListingStyle.SetActive(_noControls.Slot, _found.Count == 0);
        ListingStyle.SetActive(_rowsHost, _found.Count > 0);
        _rows.Refresh();
        _page.World?.RunInUpdates(2, () => _bar.Refresh());
    }

    public void Layout(float width, float height)
    {
        var room = new float2(width, height);
        if (room == _room)
            return;
        _room = room;
        if (_read)
            Lay();
    }

    private void Lay()
    {
        if (_room.x <= 1f)
            return;
        _pane.SetHeight(Place(_room.x), _room.y);
        if (_worn == null)
            _art.ShowNobody(_dash);
        else
            _art.Show(_name.Content.Value, _picture, _artShape);
    }

    private float Place(float width)
    {
        bool folded = width < FoldUnder;
        var buttons = new List<BigAction> { _first };
        if (_save.Slot.ActiveSelf.Value)
            buttons.Add(_save);
        if (_takeOff.Slot.ActiveSelf.Value)
            buttons.Add(_takeOff);
        float left = folded ? width : LeftWidth;
        float stack = folded ? BigAction.Height : buttons.Count * (BigAction.Height + Space) - Space;
        float card = folded ? MathF.Min(300f, width * 0.85f) : MathF.Min(360f, MathF.Max(220f, _room.y - stack - Space));
        SettingsUI.Place(_card, 0f, 0f, left, card);
        _artShape = (left - ArtInset * 2f) / (card - WordsHeight - ArtInset);
        float y = card + Space;
        float share = (width + Space) / buttons.Count;
        for (int i = 0; i < buttons.Count; i++)
        {
            if (folded)
                SettingsUI.Place(buttons[i].Slot, i * share, y, share - Space, BigAction.Height);
            else
                SettingsUI.Place(buttons[i].Slot, 0f, y + i * (BigAction.Height + Space), left, BigAction.Height);
        }
        float foot = y + stack;
        float x = folded ? 0f : LeftWidth + Gap;
        float right = folded ? width : width - LeftWidth - Gap;
        float top = folded ? foot + Gap : 0f;
        float fit = 40f;
        foreach (var (row, hint) in _fitLines)
        {
            int lines = BigAction.LinesFor(hint.Content.Value, 12f, right - 18f - 16f - 30f - 160f);
            float tall = FitRow + (lines - 1) * HintLine;
            SettingsUI.SetOffsets(SettingsUI.Rect(row), new float2(18f, -(fit + tall)), new float2(-16f, -fit));
            SettingsUI.SetOffsets(SettingsUI.Rect(hint.Slot), new float2(30f, -(30f + lines * HintLine)), new float2(-160f, -28f));
            fit += tall;
        }
        fit += 8f;
        SettingsUI.Place(_fit, x, top, right, fit);
        top += fit + Gap - 2f;
        float controls = _found.Count == 0 ? 92f : folded ? FoldedControls : MathF.Max(200f, _room.y - top);
        SettingsUI.Place(_controls, x, top, right, controls);
        int columns = right < 480f ? 1 : 2;
        if (columns != _cells.Columns)
        {
            _cells.Columns = columns;
            Cut();
        }
        return MathF.Max(foot, top + controls);
    }

    private void PressFirst()
    {
        if (_worn == null)
        {
            _page.PickList(BigAvatarsPage.List.All);
            return;
        }
        if (_avatar is { } avatar)
        {
            _page.OpenAvatar(avatar.Id);
            return;
        }
        Keep(BigAvatarLocale.Keeping);
    }

    private void SaveWorn() => Keep(BigAvatarLocale.SavingChanges);

    private void Keep(in LocaleText words)
    {
        if (_busy || _page.World is not { } ui)
            return;
        _busy = true;
        _page.Notice.Say(words, BigAvatarNotice.Tone.Busy);
        Step();
        AvatarWear.KeepWorn(ui, result =>
        {
            if (_page.IsDestroyed)
                return;
            _busy = false;
            _page.Notice.Say(LocaleText.Plain(result.Message), result.Ok ? BigAvatarNotice.Tone.Good : BigAvatarNotice.Tone.Bad);
            AvatarShelf.Want(now: true);
            _page.Refresh();
        });
    }

    private void TakeOff()
    {
        if (_page.World is not { } ui)
            return;
        AvatarWear.TakeOff(ui, report =>
        {
            if (_page.IsDestroyed)
                return;
            _page.Notice.Say(report.Words, report.Step == AvatarWear.Step.Refused ? BigAvatarNotice.Tone.Bad : BigAvatarNotice.Tone.Good);
            _page.Refresh();
        });
    }

    private void SetHeight() => HeightPanel.Open(Slot, firstRun: false, measureAtOnce: false, _ => { if (!_page.IsDestroyed) Step(); });

    private static void ResetSize()
    {
        var world = AvatarWear.FocusedWorld;
        world?.RunSynchronously(() =>
        {
            if (world.LocalUser?.Root is { } root)
                UserScaleContextActions.ResetScale(root);
        });
    }
}
