// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

// the start-a-session sheet for a published world or a saved one, its picture, the session's name, its mode (held to
// the owner's lock), then the session options every start shares. a published world's mode lock holds the form
internal sealed class HostAsPage
{
    private const float LabelHeight = 18f;
    private const float PictureWidth = 300f;
    private const float PictureHeight = 169f;
    private const float TopHeight = PictureHeight + PillGap + LabelHeight;
    private const float FooterHeight = 40f;
    private const float PillGap = 6f;

    public static readonly LocaleText Title = "Worlds.HostAs.Title".AsLocale("Host as");
    public static readonly LocaleText MenuLabel = "Worlds.Orb.Menu.HostAs".AsLocale("Host as...");
    private static readonly LocaleText LabelName = "Worlds.HostAs.Name".AsLocale("SESSION NAME");
    private static readonly LocaleText LabelMode = "Worlds.HostAs.Mode".AsLocale("MODE");
    private static readonly LocaleText Locked = "Worlds.HostAs.Locked".AsLocale("Its owner locked this world to {0}.");
    private static readonly LocaleText HostLabel = "Worlds.Sheet.Start".AsLocale("Start session");
    private static readonly LocaleText YourSave = "Worlds.HostAs.YourSave".AsLocale("Your save");
    private static readonly LocaleText FromSave = "Worlds.HostAs.FromSave".AsLocale("A saved world");
    private static readonly LocaleText Looking = "Worlds.Published.Detail.Loading".AsLocale("Loading this world…");
    private static readonly LocaleText Opening = "Worlds.Published.Hosting".AsLocale("Opening '{0}'…");
    private static readonly LocaleText By = "Worlds.Published.Detail.By".AsLocale("By {0}");

    public readonly Slot Root;
    public Action<string>? Hosted;
    public readonly SessionOptionsForm Options;

    private readonly Worker _owner;
    private readonly BrowserParts _parts;
    private readonly ThumbnailCache _thumbnails;
    private readonly Action _dirty;
    private readonly ScrollContentSizer _sizer;
    private readonly DashScrollbar _scrollbar;
    private readonly ArtBlock _art;
    private readonly Text _facts;
    private readonly TextInput _name;
    private readonly List<(WorldMode Mode, PillButton Pill)> _modePills = new();
    private readonly Text _modeHint;
    private readonly PillButton _host;
    private readonly Text _status;

    private WorldHostTarget? _target;
    private WorldMode _mode = WorldMode.Builder;
    private WorldMode? _lockedTo;
    private bool _busy;
    private int _ticket;
    private float _width;

    public HostAsPage(Worker owner, BrowserParts parts, ThumbnailCache thumbnails, Slot pages, Action dirty)
    {
        _owner = owner;
        _parts = parts;
        _thumbnails = thumbnails;
        _dirty = dirty;

        Root = BrowserParts.Child(pages, "HostAs");
        var viewport = SettingsUI.Fill(Root, "Viewport", 0f, FooterHeight + DashTheme.Gap, DashScrollbar.Width + DashTheme.Gap, 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = float2.One;
        var form = viewport.AddSlot("Form");
        var formRect = form.AttachComponent<RectTransform>();
        formRect.AnchorMin.Value = new float2(0f, 1f);
        formRect.AnchorMax.Value = float2.One;
        formRect.OffsetMin.Value = new float2(0f, -100f);
        formRect.OffsetMax.Value = float2.Zero;
        _sizer = form.AttachComponent<ScrollContentSizer>();
        scroll.Content.Target = formRect;
        _scrollbar = DashScrollbar.OnRightEdge(Root, 0f, 0f, FooterHeight + DashTheme.Gap);
        _scrollbar.Bind(scroll, SettingsUI.Rect(viewport), formRect, dirty);
        var column = form.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.PaddingRight.Value = 2f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var top = form.AddSlot("Top");
        top.AttachComponent<RectTransform>();
        BrowserParts.Height(top, TopHeight);
        var topLayout = top.AttachComponent<HorizontalLayout>();
        topLayout.Spacing.Value = DashTheme.GapLarge;
        topLayout.StretchWidth.Value = false;
        topLayout.StretchHeight.Value = true;

        var left = top.AddSlot("Picture");
        left.AttachComponent<RectTransform>();
        BrowserParts.Size(left, PictureWidth, TopHeight);
        var leftColumn = left.AttachComponent<VerticalLayout>();
        leftColumn.Spacing.Value = PillGap;
        leftColumn.StretchWidth.Value = true;
        leftColumn.StretchHeight.Value = false;
        var frame = left.AddSlot("Frame");
        frame.AttachComponent<RectTransform>();
        frame.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(frame, PictureHeight);
        BrowserParts.Panel(frame, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, 2f);
        _art = new ArtBlock(parts, frame, DashTheme.RadiusCard - 2f, 64f, 2f);
        var factsSlot = left.AddSlot("Facts");
        factsSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(factsSlot, LabelHeight);
        _facts = parts.Label(factsSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);

        var fields = top.AddSlot("Fields");
        fields.AttachComponent<RectTransform>();
        BrowserParts.Flex(fields, 1f, 1f);
        var fieldColumn = fields.AttachComponent<VerticalLayout>();
        fieldColumn.Spacing.Value = PillGap;
        fieldColumn.StretchWidth.Value = true;
        fieldColumn.StretchHeight.Value = false;
        FormLabel(fields, LabelName);
        var nameRow = fields.AddSlot("Name");
        nameRow.AttachComponent<RectTransform>();
        nameRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(nameRow, DashTheme.ControlHeight);
        _name = DashTextField.Attach(nameRow, parts.Regular, DashTheme.FontBody, string.Empty, DashTextField.WorldNameLength);

        FormLabel(fields, LabelMode);
        var modeRow = fields.AddSlot("Mode");
        modeRow.AttachComponent<RectTransform>();
        BrowserParts.Height(modeRow, DashTheme.ControlHeight);
        var modeLayout = modeRow.AttachComponent<HorizontalLayout>();
        modeLayout.Spacing.Value = PillGap;
        modeLayout.StretchWidth.Value = false;
        modeLayout.StretchHeight.Value = false;
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
        {
            var captured = mode;
            var pill = parts.AddButton(modeRow, WorldsLocale.Mode(mode).Resolve(), 92f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickMode(captured));
            _modePills.Add((mode, pill));
        }
        var modeHintSlot = fields.AddSlot("ModeHint");
        modeHintSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(modeHintSlot, LabelHeight);
        _modeHint = parts.Label(modeHintSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        Options = new SessionOptionsForm(parts, form, dirty);

        var footer = Root.AddSlot("Footer");
        BrowserParts.PinBottom(footer.AttachComponent<RectTransform>(), 0f, FooterHeight);
        var footerRow = footer.AttachComponent<HorizontalLayout>();
        footerRow.Spacing.Value = DashTheme.Gap;
        footerRow.StretchWidth.Value = false;
        footerRow.StretchHeight.Value = false;
        _host = parts.AddButton(footer, HostLabel.Resolve(), 176f, FooterHeight, DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed,
            DashTheme.OnAccent, BrowserParts.Weight.Semibold, HostPressed);
        _host.Text.Size.Value = DashTheme.FontBody;
        LocaleTextRegistry.Bind(_host.Text, HostLabel);
        ActionPaint.Solid(_host, ActionColour.Host);
        var statusSlot = footer.AddSlot("Status");
        statusSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(statusSlot, 1f, 0f);
        BrowserParts.Height(statusSlot, FooterHeight);
        _status = parts.Label(statusSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular, padLeft: 6f, wrap: true);
        _status.VerticalAlignment.Value = TextVerticalAlignment.Middle;

        Root.ActiveSelf.Value = false;
    }

    public string StatusText => _status.Content.Value ?? string.Empty;

    public bool CanHost => _host.Enabled;

    private void FormLabel(Slot parent, LocaleText text)
    {
        var slot = parent.AddSlot("Label");
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, LabelHeight);
        LocaleTextRegistry.Bind(_parts.Label(slot, text.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), text);
    }

    public void Open(WorldHostTarget target)
    {
        _ticket++;
        _target = target;
        _busy = false;
        _lockedTo = null;
        _mode = target.Mode;
        _name.Text.Value = target.Name;
        _name.Placeholder.Value = target.Name;
        Options.Open();
        BrowserParts.SetText(_facts, target.WorldId != null ? string.Empty : (target.ItemOwner == InventorySync.Account ? YourSave : FromSave).Resolve());
        _width = 0f;
        SetStatus(target.Refusal ?? string.Empty, DashTheme.Warning);
        _host.SetEnabled(target.Refusal == null && target.WorldId == null);
        PaintChoices();
        if (target.WorldId != null)
            AskWorld(target.WorldId);
        _dirty();
    }

    private void AskWorld(string worldId)
    {
        SetStatus(Looking.Resolve(), DashTheme.TextMuted);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            var read = await WorldDirectory.GetWorldAsync(worldId);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (!read.Ok || read.World == null)
            {
                if (read.Error is "not-found" or "removed")
                    PublishedWorldLookup.RememberGone(worldId, read.Error);
                SetStatus(PublishedWorldWords.Problem(read.Error, null), DashTheme.Warning);
                return;
            }
            Take(read.World);
        });
    }

    private void Take(PublishedWorldInfo info)
    {
        PublishedWorldLookup.Remember(info);
        if (Enum.TryParse<WorldMode>(info.ModeLock, ignoreCase: true, out var locked))
            _lockedTo = locked;
        if (_lockedTo is { } mode)
            _mode = mode;
        else if (Enum.TryParse<WorldMode>(info.Version?.Mode, ignoreCase: true, out var saved))
            _mode = saved;
        BrowserParts.SetText(_facts, string.IsNullOrEmpty(info.OwnerName) ? string.Empty : By.WithArgs(info.OwnerName!).Resolve());
        if (info.Mature)
            Options.MatureRow.Set(true, true);
        _host.SetEnabled(true);
        ClearStatus();
        PaintChoices();
        _dirty();
    }

    // per frame for a picture finishing its load, the relays being measured and the sizer following a resize
    public void Tick()
    {
        Options.Tick();
        float width = _sizer.Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        if (width > 0f && MathF.Abs(width - _width) > 0.5f)
        {
            _width = width;
            _sizer.Invalidate();
        }
        _scrollbar.Refresh();
        var target = _target;
        if (target == null)
            return;
        string hash = target.PictureHash ?? PublishedWorldLookup.Read(target.WorldId ?? string.Empty)?.World?.ThumbnailHash ?? string.Empty;
        _art.SetPlaceholder(_mode, target.Name);
        string key = "hostas|" + hash;
        _thumbnails.OfferHash(key, hash.Length == 0 ? null : hash);
        _art.SetTexture(hash.Length == 0 ? null : _thumbnails.Get(key));
    }

    private void PickMode(WorldMode mode)
    {
        if (_lockedTo != null)
            return;
        _mode = mode;
        PaintChoices();
    }

    private void PaintChoices()
    {
        foreach (var (mode, pill) in _modePills)
        {
            pill.SetEnabled(_lockedTo == null || _lockedTo == mode);
            ActionPaint.Pick(pill, mode == _mode);
        }
        BrowserParts.SetText(_modeHint, _lockedTo is { } locked
            ? Locked.WithArgs(WorldsLocale.Mode(locked)).Resolve()
            : WorldsScreen.ModeHint(_mode));
        _dirty();
    }

    // empty or the local home name keeps the world's own name
    private string? SessionName()
    {
        string typed = _name.Text.Value?.Trim() ?? string.Empty;
        return typed.Length == 0 || Management.WorldManager.IsLocalHomeName(typed) ? null : typed;
    }

    private void HostPressed()
    {
        var target = _target;
        if (target == null || _busy)
            return;
        string? name = SessionName();
        // a mature published world is 18+ through its record, nothing for the file to keep
        var choices = new WorldHostChoices(name, Options.Access, Options.MaxUsers, _lockedTo ?? _mode, Options.Mature);
        var listing = Options.Listing(name);
        string shown = name ?? target.Name;
        _busy = true;
        _host.SetEnabled(false);
        SetStatus(Opening.WithArgs(shown).Resolve(), DashTheme.TextDim);
        Options.Remember();
        // the region is for sessions started from now on, so it goes before the world
        WorldDirectory.SetHostRegion(Options.Region);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            string? refused;
            World? world = null;
            try
            {
                if (target.Refusal != null)
                    refused = target.Refusal;
                else if (target.WorldId != null)
                {
                    var opened = await PublishedWorlds.OpenAsync(target.WorldId, choices: choices);
                    world = opened.World;
                    refused = world != null ? null : PublishedWorldWords.Problem(opened.Code, opened.Message);
                }
                else if (target.ItemId != null)
                {
                    var opened = await SavedWorldLink.OpenWorldAsync(target.ItemId, target.ItemOwner ?? string.Empty, target.ItemFolder ?? string.Empty,
                        target.Name, choices);
                    world = opened.World;
                    refused = opened.Refusal;
                }
                else
                    refused = await target.HostAsync(choices);
            }
            catch (Exception ex)
            {
                refused = PublishedWorldWords.Problem(null, ex.Message);
            }
            await WorldContext.ToWorld();
            if (world != null && refused == null)
                WorldDirectory.SetListing(world, listing);
            if (ticket != _ticket)
                return;
            _busy = false;
            _host.SetEnabled(true);
            if (refused != null)
                SetStatus(refused, DashTheme.Warning);
            else
                Hosted?.Invoke(shown);
        });
    }

    private void SetStatus(string text, in color tint)
    {
        BrowserParts.SetText(_status, text);
        BrowserParts.SetColor(_status.Color, tint);
        _dirty();
    }

    private void ClearStatus() => BrowserParts.SetText(_status, string.Empty);
}
