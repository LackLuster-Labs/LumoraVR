// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class InventoryScreen
{
    private const float SideRoom = 20f;
    private const float TopRoom = 16f;
    private const float FootRoom = 14f;
    private const float TitleHeight = 24f;
    private const float LineHeight = 16f;
    private const float LineSize = 12.5f;
    private const float SearchWidth = 260f;
    private const float SearchLeast = 130f;
    private static readonly color Hue = ActionColour.Of(ActionColour.Inventory);

    private Slot? _gridHost;
    private BigEmpty? _signedOut;
    private LayoutElement? _hereElement;
    private RectTransform? _lineRect;
    // what the rects were last laid out for, same values means skip
    private (float Room, float Tools, int Lines, bool Verify, bool Pages) _fitted;

    private void RebuildBar()
    {
        var bar = _bar;
        if (bar == null || bar.IsDestroyed)
            return;
        bar.DestroyChildren();
        _dropRects.Clear();
        _searchCell = null;
        FillNav(bar);
        var tools = SettingsUI.Child(bar, "Tools", float2.Zero, new float2(1f, 0f), float2.Zero, float2.Zero);
        var flow = tools.AttachComponent<WrapLayout>();
        flow.Spacing.Value = BarGap;
        flow.LineSpacing.Value = BarGap;
        _barTools = SettingsUI.Rect(tools);
        FillTools(tools);
        ShowSignedOut(!_source.SignedIn);
        ShowHead();
        RebuildPages();
        ShowSyncState();
        _fitted = default;
        FitHead();
        MarkDirty();
    }

    private void FillNav(Slot bar)
    {
        var nav = SettingsUI.Child(bar, "Nav", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _barNav = SettingsUI.Rect(nav);
        var row = nav.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 12f;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        row.CrossAlignment.Value = LayoutAlignment.Center;
        if (_chain.Count > 1)
        {
            var up = nav.AddSlot("Up");
            up.AttachComponent<RectTransform>();
            BrowserParts.Size(up, BarHeight, BarHeight);
            BigTitleRow.IconButton(_dashboard!, up, "back", 14f, InventoryScreenLocale.Up, GoUp, plated: true);
            _dropRects.Add((SettingsUI.Rect(up), _chain[_chain.Count - 2]));
        }
        var here = nav.AddSlot("Here");
        here.AttachComponent<RectTransform>();
        _hereElement = here.AttachComponent<LayoutElement>();
        _hereElement.MinWidth.Value = HereMinWidth;
        _hereElement.FlexibleWidth.Value = 1f;
        var title = SettingsUI.Label(here, "Title", _parts.FontFor(BrowserParts.Weight.Bold), 20f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(0f, -TitleHeight), float2.Zero).Shrinks();
        title.HitTarget.Value = false;
        ListingStyle.SetText(title, HeadTitle());
        _status = SettingsUI.Label(here, "Line", _parts.FontFor(BrowserParts.Weight.Regular), LineSize, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _status.WordWrap.Value = true;
        _status.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _status.HitTarget.Value = false;
        _lineRect = SettingsUI.Rect(_status.Slot);
        AddPlaceChip(nav);
        if (_source.SignedIn)
            AddSearch(nav);
    }

    // the window title and the sidebar already say Inventory, so at the top level this says what is on show
    private string HeadTitle() => _chain.Count > 1 || !Here.IsOwn ? FolderName : (_show switch
    {
        Show.Worlds => InventoryScreenLocale.ShowWorlds,
        Show.Items => InventoryScreenLocale.ShowItems,
        Show.Avatars => InventoryScreenLocale.ShowAvatars,
        _ => InventoryScreenLocale.TitleAll,
    }).Resolve();

    private void AddSearch(Slot nav)
    {
        var cell = nav.AddSlot("SearchWell");
        _searchCell = cell;
        cell.AttachComponent<RectTransform>();
        BrowserParts.Size(cell, SearchWidth, BarHeight).MinWidth.Value = SearchLeast;
        bool typing = _focus == Field.Search;
        BrowserParts.Panel(cell, DashTheme.Field, DashTheme.RadiusControl, typing ? Hue : BigPaint.CardRim);
        cell.AttachComponent<Button>().Clicked += (_, _) => { _focus = _focus == Field.Search ? Field.None : Field.Search; RebuildBar(); };
        GlyphIn(cell, "inspect", 12f, 14f, DashTheme.TextMuted);
        bool empty = _search.Length == 0;
        _parts.Label(cell, empty ? (typing ? InventoryScreenLocale.TypeToSearch : InventoryScreenLocale.Search).Resolve() : _search,
            DashTheme.FontSmall, empty ? DashTheme.TextMuted : DashTheme.Text, BrowserParts.Weight.Regular, TextHorizontalAlignment.Left, 33f, 10f);
    }

    private void ShowSignedOut(bool shown)
    {
        if (_signedOut == null)
        {
            if (!shown || _gridHost == null || _dashboard == null)
                return;
            _signedOut = new BigEmpty(_dashboard, _gridHost, Hue);
            _signedOut.Say(InventoryScreenLocale.SignedOut, "inventory", QuickLocale.SignIn, SignIn);
        }
        ListingStyle.SetActive(_signedOut.Slot, shown);
    }

    private void SignIn()
    {
        if (_dashboard?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            _dashboard?.TopBar?.Account?.OpenSignInDialog();
    }

    private void ShowHead()
    {
        if (_notice is { } said)
        {
            _notice = null;
            ShowLine(said, _noticeColor);
            return;
        }
        if (_carried is { } carried)
        {
            ShowLine(InventoryScreenLocale.Moving(BrowserParts.Truncate(carried.Name, 22)).Resolve(), Hue);
            return;
        }
        if (_mergeOffer is { } offer)
        {
            ShowLine(InventoryFolderLocale.MergeOffer(offer.Folder.Name, offer.Target.Name).Resolve(), DashTheme.Warning);
            return;
        }
        var selected = SelectedEntry();
        if (_loading)
            ShowLine(InventoryScreenLocale.Loading.Resolve(), DashTheme.TextDim);
        else if (selected is { IsBroken: true } broken)
            ShowLine(DescribeBroken(broken), DashTheme.Warning);
        else if (selected is { } entry)
            ShowLine(DescribeEntry(entry), DashTheme.TextDim);
        else
            ShowLine(DescribeListing(), PlaceWarns() ? DashTheme.Warning : DashTheme.TextDim);
    }

    private void ShowLine(string words, in color tint)
    {
        if (_status == null || _status.IsDestroyed)
            return;
        BrowserParts.SetText(_status, words);
        BrowserParts.SetColor(_status.Color, tint);
    }

    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Inventory.Action.SaveHeld"] = "save",
        ["Inventory.Action.SaveHeldToMine"] = "save",
        ["Inventory.Action.SaveAvatar"] = "avatar",
        ["Inventory.Action.SaveAvatarToMine"] = "avatar",
        ["Inventory.Action.Pick"] = "move",
        ["Inventory.Action.Move"] = "move",
        ["Inventory.Action.Open"] = "forward",
        ["Inventory.Action.Remove"] = "close",
        ["Inventory.Action.Rename"] = "pencil",
        ["Inventory.Action.CopyLink"] = "copy",
        ["Inventory.Action.Share"] = "friends",
        ["Inventory.Action.Sharing"] = "friends",
        ["Inventory.Action.SpawnLink"] = "pop-out",
        ["Inventory.Action.Equip"] = "avatar",
        ["Inventory.Action.Spawn"] = "plus",
        ["Inventory.Action.Orb"] = "worlds",
        ["Inventory.Action.TakeBackRequest"] = "undo",
        ["Inventory.Action.DeleteAsked"] = "trash",
        ["Inventory.Action.AskToDelete"] = "trash",
        ["Inventory.Action.RoleLocked"] = "lock",
        ["Inventory.Action.Delete"] = "trash",
        ["Modal.Confirm"] = "check",
        ["Modal.OK"] = "check",
        ["Inventory.Merge.Button"] = "check",
        ["Dialog.Cancel"] = "close",
        ["Worlds.Published.Publish"] = "broadcast",
        ["Worlds.CopyUrl"] = "copy",
        ["Market.Publish.Row"] = "market",
    };

    private static string? IconOf(string? key)
        => key == null ? null : Icons.TryGetValue(key, out var icon) ? icon : key.StartsWith("Inventory.Sort.", StringComparison.Ordinal) ? "session" : null;

    private Slot AddStarButton(Slot row, string label, color fill, float width, Action onClick) => AddBarButton(row, "star", label, fill, onClick);

    // the label follows a language switch while the button is up
    private Slot AddBarButton(Slot row, in LocaleText label, color fill, Action onClick)
    {
        var cell = AddBarButton(row, IconOf(label.Key), label.Resolve(), fill, onClick);
        LocaleTextRegistry.Bind(cell.FindChild("Label", recursive: false)?.GetComponent<Text>(), in label);
        return cell;
    }

    // AccentColor is the main action, ControlFill is for one that only explains
    private Slot AddBarButton(Slot row, string? icon, string label, color fill, Action onClick)
    {
        bool main = fill == AccentColor, bad = fill == DashTheme.Negative, warns = fill == DashTheme.Warning, off = fill == ControlFill, lit = fill == InventoryFavourites.Pink || fill == ShareFill;
        var hue = bad ? DashTheme.Negative : warns ? DashTheme.Warning : lit ? (fill == ShareFill ? InventoryCard.ShareInk : DashTheme.Warning) : Hue;
        bool tinted = main || bad || warns || lit;
        var cell = row.AddSlot(label);
        cell.AttachComponent<RectTransform>();
        float left = icon != null ? 33f : 13f;
        BrowserParts.Size(cell, MathF.Ceiling(left + BigAction.Letters(label) + 12f), BarHeight);
        var rest = tinted ? BigPaint.Soft(hue) : DashTheme.Surface;
        var plate = BrowserParts.Panel(cell, rest, DashTheme.RadiusControl, tinted ? BigPaint.SoftRim(hue) : BigPaint.CardRim);
        var button = cell.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => onClick();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, tinted ? BigPaint.Soft(hue, true) : off ? rest : DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, rest);
        if (icon != null)
            GlyphIn(cell, icon, 12f, 14f, off ? DashTheme.TextMuted : hue);
        _parts.Label(cell, label, DashTheme.FontSmall, off ? DashTheme.TextMuted : tinted ? hue : DashTheme.Text, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, left, 9f).Shrinks();
        return cell;
    }

    // hue null = a plain one
    private PillButton SheetButton(Slot parent, string label, float width, float height, color? hue, Action press)
    {
        var rest = hue is { } ink ? BigPaint.Soft(ink) : DashTheme.Surface;
        var over = hue is { } lit ? BigPaint.Soft(lit, true) : DashTheme.SurfaceHover;
        var pill = _parts.AddButton(parent, label, width, height, rest, over, over, hue ?? DashTheme.Text, BrowserParts.Weight.Semibold, press);
        pill.Panel.OutlineColor.Value = hue is { } rim ? BigPaint.SoftRim(rim) : BigPaint.CardRim;
        pill.Panel.OutlineThickness.Value = DashTheme.OutlineWidth;
        pill.Text.Shrinks();
        return pill;
    }

    private void GlyphIn(Slot host, string icon, float left, float size, in color tint)
    {
        var image = SettingsUI.Child(host, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(left, -size * 0.5f), new float2(left + size, size * 0.5f)).AttachComponent<Image>();
        image.Texture.Target = _dashboard?.IconProvider(icon)!;
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = tint;
    }

    private void RebuildPages()
    {
        if (_pages == null || _pages.IsDestroyed)
            return;
        _pages.DestroyChildren();
        int pages = PageCount();
        if (pages <= 1)
            return;
        PageButton("back", InventoryScreenLocale.PagePrevious, _page > 0, PrevPage);
        var cell = _pages.AddSlot("Page");
        cell.AttachComponent<RectTransform>();
        BrowserParts.Size(cell, 72f, BarHeight);
        _parts.Label(cell, $"{_page + 1} / {pages}", DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Semibold);
        PageButton("forward", InventoryScreenLocale.PageNext, _page < pages - 1, NextPage);
    }

    private void PageButton(string icon, in LocaleText tip, bool on, Action press)
    {
        var cell = _pages!.AddSlot(icon);
        cell.AttachComponent<RectTransform>();
        BrowserParts.Size(cell, 44f, BarHeight);
        BigTitleRow.IconButton(_dashboard!, cell, icon, 13f, tip, press, plated: true);
        if (!on)
            ListingStyle.SetInteractable(cell.GetComponent<RoundedButton>()!, false);
    }

    private void FitHead()
    {
        if (_bar == null || _bar.IsDestroyed || _barNav == null || _barTools == null || _gridHost == null || _verifyRow == null || _pages == null || _status == null || _hereElement == null)
            return;
        float room = (_bar.Parent?.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f) - BigSideList.Width - 1f - SideRoom * 2f;
        if (room <= 1f)
            return;
        float tools = ToolsHeight(room);
        int lines = System.Math.Min(3, BigAction.LinesFor(_status.Content.Value, LineSize, WordsRoom(room)));
        var now = (room, tools, lines, _verifyRow.ActiveSelf.Value, PageCount() > 1);
        if (now == _fitted)
            return;
        _fitted = now;
        float left = BigSideList.Width + 1f + SideRoom;
        float head = TitleHeight + lines * LineHeight;
        _hereElement.MinHeight.Value = head;
        _hereElement.PreferredHeight.Value = head;
        SettingsUI.SetOffsets(_lineRect!, new float2(0f, -head - 2f), new float2(0f, -TitleHeight));
        float height = head + (tools > 0f ? 12f + tools : 0f);
        Pin(_bar, left, TopRoom, height);
        SettingsUI.SetOffsets(_barNav, new float2(0f, -head), float2.Zero);
        SettingsUI.SetOffsets(_barTools, float2.Zero, new float2(0f, tools));
        float top = TopRoom + height + 12f;
        if (now.Item4)
        {
            Pin(_verifyRow, left, top, VerifyHeight);
            top += VerifyHeight + 10f;
        }
        float foot = now.Item5 ? FootRoom + BarHeight + 8f : FootRoom;
        SettingsUI.SetOffsets(SettingsUI.Rect(_pages), new float2(left, FootRoom), new float2(-SideRoom, now.Item5 ? FootRoom + BarHeight : FootRoom));
        SettingsUI.SetOffsets(SettingsUI.Rect(_gridHost), new float2(left, foot), new float2(-SideRoom, -top));
        MarkDirty();
    }

    private float WordsRoom(float room)
    {
        float taken = 0f;
        foreach (var child in _barNav!.Slot.Children)
        {
            if (child.GetComponent<LayoutElement>() is { } element && !ReferenceEquals(element, _hereElement))
                taken += 12f + MathF.Max(element.MinWidth.Value, element.PreferredWidth.Value);
        }
        return MathF.Max(HereMinWidth, room - taken);
    }

    private float ToolsHeight(float room)
    {
        int lines = 0;
        float used = 0f;
        foreach (var child in _barTools!.Slot.Children)
        {
            if (!child.ActiveSelf.Value || child.GetComponent<LayoutElement>() is not { } element)
                continue;
            float width = MathF.Min(room, MathF.Max(element.MinWidth.Value, element.PreferredWidth.Value));
            if (lines == 0 || used + BarGap + width > room)
            {
                lines++;
                used = 0f;
            }
            used += (used > 0f ? BarGap : 0f) + width;
        }
        return lines == 0 ? 0f : lines * BarHeight + (lines - 1) * BarGap;
    }

    private static void Pin(Slot slot, float left, float top, float height)
    {
        var rect = SettingsUI.Rect(slot);
        SettingsUI.SetAnchors(rect, new float2(0f, 1f), float2.One);
        SettingsUI.SetOffsets(rect, new float2(left, -(top + height)), new float2(-SideRoom, -top));
    }
}
