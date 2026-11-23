// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

// Published-world mode locks restrict the host form to that mode.
internal sealed class HostAsPage
{
    private const float LabelHeight = 18f;
    private const float PictureWidth = 300f;
    private const float PictureHeight = 169f;
    private const float TopHeight = PictureHeight + PillGap + LabelHeight;
    private const float FooterHeight = 40f;
    private const float PillGap = 6f;
    private const float MaxFieldWidth = 420f;
    private const int MinUsers = 1;
    private const int MostUsers = 64;
    private const int DefaultUsers = 16;

    public static readonly LocaleText Title = "Worlds.HostAs.Title".AsLocale("Host as");
    public static readonly LocaleText MenuLabel = "Worlds.Orb.Menu.HostAs".AsLocale("Host as...");
    private static readonly LocaleText LabelName = "Worlds.HostAs.Name".AsLocale("SESSION NAME");
    private static readonly LocaleText LabelMode = "Worlds.HostAs.Mode".AsLocale("MODE");
    private static readonly LocaleText LabelAccess = "Worlds.HostAs.Access".AsLocale("WHO CAN JOIN");
    private static readonly LocaleText LabelMax = "Worlds.HostAs.Max".AsLocale("MAX USERS");
    private static readonly LocaleText Locked = "Worlds.HostAs.Locked".AsLocale("Its owner locked this world to {0}.");
    private static readonly LocaleText HostLabel = "Worlds.HostAs.Button".AsLocale("Host");
    private static readonly LocaleText YourSave = "Worlds.HostAs.YourSave".AsLocale("Your save");
    private static readonly LocaleText FromSave = "Worlds.HostAs.FromSave".AsLocale("A saved world");
    private static readonly LocaleText Looking = "Worlds.Published.Detail.Loading".AsLocale("Loading this world…");
    private static readonly LocaleText Opening = "Worlds.Published.Hosting".AsLocale("Opening '{0}'…");
    private static readonly LocaleText By = "Worlds.Published.Detail.By".AsLocale("By {0}");

    public readonly Slot Root;
    public Action<string>? Hosted;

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
    private readonly List<(World.WorldAccessLevel Level, PillButton Pill)> _accessPills = new();
    private readonly Text _accessHint;
    private readonly Slider _slider;
    private readonly Text _maxValue;
    private readonly MatureSwitchRow _mature;
    private readonly PillButton _host;
    private readonly Text _status;

    private WorldHostTarget? _target;
    private WorldMode _mode = WorldMode.Builder;
    private WorldMode? _lockedTo;
    private World.WorldAccessLevel _access = EngineSettings.DefaultJoinLevel;
    private int _maxUsers = DefaultUsers;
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
        viewport.AttachComponent<Mask>().ShowMaskGraphic.Value = false;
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
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;

        var top = form.AddSlot("Top");
        top.AttachComponent<RectTransform>();
        BrowserParts.Height(top, TopHeight);
        var topLayout = top.AttachComponent<HorizontalLayout>();
        topLayout.Spacing.Value = DashTheme.GapLarge;
        topLayout.ForceExpandWidth.Value = false;
        topLayout.ForceExpandHeight.Value = true;

        var left = top.AddSlot("Picture");
        left.AttachComponent<RectTransform>();
        BrowserParts.Size(left, PictureWidth, TopHeight);
        var leftColumn = left.AttachComponent<VerticalLayout>();
        leftColumn.Spacing.Value = PillGap;
        leftColumn.ForceExpandWidth.Value = true;
        leftColumn.ForceExpandHeight.Value = false;
        var frame = left.AddSlot("Frame");
        frame.AttachComponent<RectTransform>();
        frame.AttachComponent<GraphicChunkRoot>();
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
        fieldColumn.ForceExpandWidth.Value = true;
        fieldColumn.ForceExpandHeight.Value = false;
        FormLabel(fields, LabelName);
        var nameRow = fields.AddSlot("Name");
        nameRow.AttachComponent<RectTransform>();
        nameRow.AttachComponent<GraphicChunkRoot>();
        BrowserParts.Height(nameRow, DashTheme.ControlHeight);
        _name = DashTextField.Attach(nameRow, parts.Regular, DashTheme.FontBody, string.Empty, DashTextField.WorldNameLength);

        FormLabel(fields, LabelMode);
        var modeRow = fields.AddSlot("Mode");
        modeRow.AttachComponent<RectTransform>();
        BrowserParts.Height(modeRow, DashTheme.ControlHeight);
        var modeLayout = modeRow.AttachComponent<HorizontalLayout>();
        modeLayout.Spacing.Value = PillGap;
        modeLayout.ForceExpandWidth.Value = false;
        modeLayout.ForceExpandHeight.Value = false;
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

        FormLabel(form, LabelAccess);
        var accessRow = form.AddSlot("Access");
        accessRow.AttachComponent<RectTransform>();
        var accessWrap = accessRow.AttachComponent<WrapLayout>();
        accessWrap.Spacing.Value = PillGap;
        accessWrap.LineSpacing.Value = PillGap;
        accessWrap.RowAlignment.Value = LayoutAlignment.Start;
        foreach (var level in AccessLabels.Offered(hostedForGroup: false))
        {
            var captured = level;
            string label = AccessLabels.Label(level).Resolve();
            var pill = parts.AddButton(accessRow, label, MathF.Max(92f, label.Length * 6.6f + 26f), DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => PickAccess(captured));
            _accessPills.Add((level, pill));
        }
        var accessHintSlot = form.AddSlot("AccessHint");
        accessHintSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(accessHintSlot, LabelHeight);
        _accessHint = parts.Label(accessHintSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        FormLabel(form, LabelMax);
        var maxRow = form.AddSlot("MaxUsers");
        maxRow.AttachComponent<RectTransform>();
        BrowserParts.Height(maxRow, DashTheme.ControlHeight);
        var maxLayout = maxRow.AttachComponent<HorizontalLayout>();
        maxLayout.Spacing.Value = DashTheme.Gap;
        maxLayout.ForceExpandWidth.Value = false;
        maxLayout.ForceExpandHeight.Value = true;
        var sliderBuilder = new UIBuilder(maxRow);
        sliderBuilder.Font(parts.Regular)
            .TextColor(DashTheme.Text)
            .ForegroundColor(DashTheme.Accent)
            .BackgroundColor(DashTheme.Field)
            .FontSize(DashTheme.FontBody)
            .MinWidth(200f)
            .PreferredWidth(MaxFieldWidth)
            .FlexibleWidth(1f);
        Text? valueLabel = null;
        _slider = sliderBuilder.Slider(_maxUsers, MinUsers, MostUsers, (_, value) =>
        {
            _maxUsers = (int)MathF.Round(value);
            BrowserParts.SetText(valueLabel, _maxUsers.ToString());
        });
        var sliderSize = BrowserParts.Height(_slider.Slot, DashTheme.ControlHeight);
        sliderSize.MinWidth.Value = 120f;
        sliderSize.PreferredWidth.Value = MaxFieldWidth;
        sliderSize.FlexibleWidth.Value = 1f;
        var valueSlot = maxRow.AddSlot("Value");
        valueSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(valueSlot, 56f, DashTheme.ControlHeight);
        valueLabel = parts.Label(valueSlot, _maxUsers.ToString(), DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold, TextHorizontalAlignment.Right);
        _maxValue = valueLabel;

        _mature = new MatureSwitchRow(parts, form, dirty);

        var footer = Root.AddSlot("Footer");
        BrowserParts.PinBottom(footer.AttachComponent<RectTransform>(), 0f, FooterHeight);
        var footerRow = footer.AttachComponent<HorizontalLayout>();
        footerRow.Spacing.Value = DashTheme.Gap;
        footerRow.ForceExpandWidth.Value = false;
        footerRow.ForceExpandHeight.Value = false;
        _host = parts.AddButton(footer, HostLabel.Resolve(), 150f, FooterHeight, DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed,
            DashTheme.OnAccent, BrowserParts.Weight.Semibold, HostPressed);
        _host.Text.Size.Value = DashTheme.FontBody;
        var statusSlot = footer.AddSlot("Status");
        statusSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(statusSlot, 1f, 0f);
        BrowserParts.Height(statusSlot, FooterHeight);
        _status = parts.Label(statusSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular, padLeft: 6f, wrap: true);
        _status.VerticalAlignment.Value = TextVerticalAlignment.Middle;

        Root.ActiveSelf.Value = false;
    }

    private void FormLabel(Slot parent, LocaleText text)
    {
        var slot = parent.AddSlot("Label");
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, LabelHeight);
        _parts.Label(slot, text.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold);
    }

    public void Open(WorldHostTarget target)
    {
        _ticket++;
        _target = target;
        _busy = false;
        _lockedTo = null;
        _mode = target.Mode;
        _access = EngineSettings.DefaultJoinLevel;
        _maxUsers = DefaultUsers;
        _slider.Value.Value = _maxUsers;
        BrowserParts.SetText(_maxValue, _maxUsers.ToString());
        _name.Text.Value = target.Name;
        _name.Placeholder.Value = target.Name;
        _mature.Set(false, false);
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
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        SetStatus(Looking.Resolve(), DashTheme.TextMuted);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            var read = await client.GetPublishedWorld(worldId);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (read.Failed || read.Data == null)
            {
                if (read.Status is System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.NotFound)
                    PublishedWorldLookup.RememberGone(worldId, read.Error);
                SetStatus(PublishedWorldWords.Problem(read.Error, read.Message), DashTheme.Warning);
                return;
            }
            Take(read.Data);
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
            _mature.Set(true, true);
        _host.SetEnabled(true);
        ClearStatus();
        PaintChoices();
        _dirty();
    }

    // per frame for a picture finishing its load and the sizer following a window resize
    public void Tick()
    {
        float width = _sizer.Slot.GetComponent<RectTransform>()?.LocalComputeRect.width ?? 0f;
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

    private void PickAccess(World.WorldAccessLevel level)
    {
        _access = level;
        PaintChoices();
    }

    private void PaintChoices()
    {
        foreach (var (mode, pill) in _modePills)
        {
            pill.SetEnabled(_lockedTo == null || _lockedTo == mode);
            Paint(pill, mode == _mode);
        }
        BrowserParts.SetText(_modeHint, _lockedTo is { } locked
            ? Locked.WithArgs(WorldsLocale.Mode(locked)).Resolve()
            : WorldsScreen.ModeHint(_mode));
        foreach (var (level, pill) in _accessPills)
            Paint(pill, level == _access);
        BrowserParts.SetText(_accessHint, AccessLabels.Hint(_access, false).Resolve());
        _dirty();
    }

    private static void Paint(PillButton pill, bool selected)
    {
        if (selected)
            pill.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent);
        else
            pill.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim);
    }

    // empty or the local home name keeps the world's own name
    private WorldHostChoices Choices()
    {
        string typed = _name.Text.Value?.Trim() ?? string.Empty;
        string? name = typed.Length == 0 || Management.WorldManager.IsLocalHomeName(typed) ? null : typed;
        // a mature published world is 18+ through its record, nothing for the file to keep
        return new WorldHostChoices(name, _access, _maxUsers, _lockedTo ?? _mode, _mature.Value && !_mature.Locked);
    }

    private void HostPressed()
    {
        var target = _target;
        if (target == null || _busy)
            return;
        var choices = Choices();
        string shown = choices.SessionName ?? target.Name;
        _busy = true;
        _host.SetEnabled(false);
        SetStatus(Opening.WithArgs(shown).Resolve(), DashTheme.TextDim);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            string? refused;
            try
            {
                refused = await target.HostAsync(choices);
            }
            catch (Exception ex)
            {
                refused = PublishedWorldWords.Problem(null, ex.Message);
            }
            await WorldContext.ToWorld();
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
