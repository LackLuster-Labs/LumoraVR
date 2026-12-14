// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Templates;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

// + New World, a template, a name, who it's for and the same session sheet a published world gets. the start button
// stays in sight in a short window, only the form scrolls
public sealed partial class WorldsScreen
{
    private const float TemplateCardWidth = 210f;
    private const float TemplateCardHeight = 126f;
    private const float FormLabelHeight = 18f;
    private const float FormGroupHeight = FormLabelHeight + 6f + DashTheme.ControlHeight;
    private const float HostPillWidth = 200f;

    private static readonly LocaleText CreateHint = "Worlds.Create.Hint.Start".AsLocale("Pick a template, name it, then start the session.");
    private static readonly LocaleText CreateName = "Worlds.Publish.Name".AsLocale("NAME");
    private static readonly LocaleText StartLabel = "Worlds.Sheet.Start".AsLocale("Start session");

    private static LocaleText NameHint(string name) => "Worlds.Create.NameHint".AsLocale("World name (defaults to \"{0}\")", name);

    // follow the account's default access when it changes but keep form choices until then - xlinka
    private string _template = "LocalHome";
    private WorldMode _mode = WorldMode.Builder;

    private Slot _createPage = null!;
    private DashScrollbar? _createScrollbar;
    private ScrollContentSizer? _createSizer;
    private float _createWidth;
    private Text? _modeHint;
    private SessionOptionsForm _createForm = null!;

    private readonly List<HostGroupOption> _hostGroups = new();
    private int _hostGroupIndex;
    private bool _groupMembersOnly = true;
    private bool _hostGroupsFetching;
    private bool _hostGroupsLoaded;
    private Slot _hostForRow = null!;
    private PillButton _hostForPill = null!;
    private Slot _groupAccessSlot = null!;
    private readonly List<(bool membersOnly, PillButton pill)> _groupAccessPills = new();

    private readonly Dictionary<string, WorldCard> _templateCards = new(StringComparer.Ordinal);
    private readonly List<(WorldMode mode, PillButton pill)> _modePills = new();
    private TextInput _newWorldNameInput = null!;
    private PillButton _startButton = null!;
    private Text _createStatus = null!;

    private void BuildCreatePage(Slot pages)
    {
        _createPage = BrowserParts.Child(pages, "Create");
        const float footerHeight = 40f;
        var viewport = SettingsUI.Fill(_createPage, "Viewport", 0f, footerHeight + DashTheme.Gap, DashScrollbar.Width + DashTheme.Gap, 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var pageScroll = viewport.AttachComponent<ScrollRect>();
        pageScroll.ScrollSensitivity.Value = new float2(1f, 1f);
        var form = viewport.AddSlot("Form");
        var formRect = form.AttachComponent<RectTransform>();
        // top-pinned full-width strip, ScrollContentSizer writes its height, ScrollRect owns its position
        formRect.AnchorMin.Value = new float2(0f, 1f);
        formRect.AnchorMax.Value = new float2(1f, 1f);
        formRect.OffsetMin.Value = new float2(0f, -100f);
        formRect.OffsetMax.Value = float2.Zero;
        _createSizer = form.AttachComponent<ScrollContentSizer>();
        pageScroll.Content.Target = formRect;
        _createScrollbar = DashScrollbar.OnRightEdge(_createPage, 0f, 0f, footerHeight + DashTheme.Gap);
        _createScrollbar.Bind(pageScroll, SettingsUI.Rect(viewport), formRect, MarkDirty);
        var column = form.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.PaddingRight.Value = 2f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        FormLabel(form, "TEMPLATE", WorldsLocale.CreateTemplate);
        var strip = form.AddSlot("Templates");
        strip.AttachComponent<RectTransform>();
        BrowserParts.Height(strip, TemplateCardHeight);
        strip.AttachComponent<Mask>().ShowShape.Value = false;
        var stripScroll = strip.AttachComponent<ScrollRect>();
        // cards act on release so a drag only slides the strip. horizontal strip, so the wheel scrolls sideways too
        stripScroll.RowsActOnRelease.Value = true;
        stripScroll.WheelScrollsHorizontal.Value = true;
        stripScroll.ScrollSensitivity.Value = new float2(1f, 4f);
        var templates = strip.AddSlot("Cards");
        var cardsRect = templates.AttachComponent<RectTransform>();
        int templateCount = WorldTemplates.AvailableTemplates.Count;
        cardsRect.AnchorMin.Value = new float2(0f, 0f);
        cardsRect.AnchorMax.Value = new float2(0f, 1f);
        cardsRect.OffsetMin.Value = float2.Zero;
        cardsRect.OffsetMax.Value = new float2(templateCount * TemplateCardWidth + MathF.Max(0, templateCount - 1) * DashTheme.Gap, 0f);
        var cardRow = templates.AttachComponent<HorizontalLayout>();
        cardRow.Spacing.Value = DashTheme.Gap;
        cardRow.StretchWidth.Value = false;
        cardRow.StretchHeight.Value = true;
        stripScroll.Content.Target = cardsRect;
        foreach (var template in WorldTemplates.AvailableTemplates)
        {
            var captured = template;
            var card = new WorldCard(_parts, templates, template, TemplateCardWidth, TemplateCardHeight);
            card.Activate = () => SelectTemplate(captured);
            _templateCards[template] = card;
        }

        FormLabel(form, "NAME", CreateName);
        var nameRow = form.AddSlot("Name");
        nameRow.AttachComponent<RectTransform>();
        nameRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(nameRow, DashTheme.ControlHeight);
        _newWorldNameInput = DashTextField.Attach(nameRow, _parts.Regular, DashTheme.FontBody, string.Empty, DashTextField.WorldNameLength);
        // the search box is this screen's own typing, one keyboard owner at a time
        _newWorldNameInput.EditingStarted += _ => SetFieldFocus(FieldFocus.None);

        _hostForRow = form.AddSlot("HostFor");
        _hostForRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_hostForRow, FormGroupHeight);
        var hostForLayout = _hostForRow.AttachComponent<HorizontalLayout>();
        hostForLayout.Spacing.Value = DashTheme.GapLarge;
        hostForLayout.StretchWidth.Value = false;
        hostForLayout.StretchHeight.Value = false;
        var hostForPills = FormGroup(_hostForRow, "HostForGroup",
            LocaleText.Plain(HostForGroups.Label.Resolve().ToUpperInvariant()), HostPillWidth, out _);
        _hostForPill = _parts.AddButton(hostForPills, HostForGroups.Nobody.Resolve(), HostPillWidth,
            DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.TextDim, BrowserParts.Weight.Semibold, CycleHostGroup);
        // Group+ matches the same people as members only while there are no contacts, so its not offered - xlinka
        var groupAccess = FormGroup(_hostForRow, "GROUP ACCESS", WorldsLocale.CreateAccess,
            GroupWidth(new List<string> { GroupAccessLabel(true), GroupAccessLabel(false) }), out _groupAccessSlot);
        foreach (bool membersOnly in new[] { true, false })
        {
            var captured = membersOnly;
            string label = GroupAccessLabel(membersOnly);
            var pill = _parts.AddButton(groupAccess, label, FormPillWidth(label), DashTheme.ControlHeight,
                DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
                BrowserParts.Weight.Semibold, () => SelectGroupAccess(captured));
            _groupAccessPills.Add((membersOnly, pill));
        }
        BrowserParts.SetActive(_groupAccessSlot, false);
        BrowserParts.SetActive(_hostForRow, false);

        var modeRow = form.AddSlot("Mode");
        modeRow.AttachComponent<RectTransform>();
        BrowserParts.Height(modeRow, FormGroupHeight + DashTheme.Gap + FormLabelHeight);
        var modeLayout = modeRow.AttachComponent<VerticalLayout>();
        modeLayout.Spacing.Value = DashTheme.Gap;
        modeLayout.StretchWidth.Value = true;
        modeLayout.StretchHeight.Value = false;
        var modeGroup = FormGroup(modeRow, "MODE", WorldsLocale.CreateMode, GroupWidth(ModeLabels()));
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
        {
            var captured = mode;
            string label = WorldsLocale.Mode(mode).Resolve();
            var pill = _parts.AddButton(modeGroup, label, FormPillWidth(label), DashTheme.ControlHeight,
                DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
                BrowserParts.Weight.Semibold, () => SelectMode(captured));
            _modePills.Add((mode, pill));
        }
        var hintSlot = modeRow.AddSlot("ModeHint");
        hintSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(hintSlot, FormLabelHeight);
        _modeHint = _parts.Label(hintSlot, ModeHint(_mode), DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        _createForm = new SessionOptionsForm(_parts, form, MarkDirty);

        var createRow = _createPage.AddSlot("CreateRow");
        BrowserParts.PinBottom(createRow.AttachComponent<RectTransform>(), 0f, footerHeight);
        var createLayout = createRow.AttachComponent<HorizontalLayout>();
        createLayout.Spacing.Value = DashTheme.GapLarge;
        createLayout.StretchWidth.Value = false;
        createLayout.StretchHeight.Value = false;
        _startButton = Keyed(_parts.AddButton(createRow, StartLabel.Resolve(), 176f, 40f, DashTheme.Accent,
            DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent,
            BrowserParts.Weight.Semibold, HostWorld), StartLabel);
        _startButton.Text.Size.Value = DashTheme.FontBody;
        ActionPaint.Solid(_startButton, ActionColour.Host);
        var statusSlot = createRow.AddSlot("Status");
        statusSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(statusSlot, 1f, 0f);
        BrowserParts.Height(statusSlot, 40f);
        _createStatus = _parts.Label(statusSlot, CreateHint.Resolve(), DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);
        _createStatus.WordWrap.Value = true;

        _createPage.ActiveSelf.Value = false;
        SelectTemplate(_template);
        SelectGroupAccess(_groupMembersOnly);
        ApplyHostForRow();
        UpdateNewWorldNameLabel();
    }

    private void TickCreate()
    {
        _createForm.Tick();
        if (_createSizer == null)
            return;
        float width = _createSizer.Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        if (width > 0f && MathF.Abs(width - _createWidth) > 0.5f)
        {
            _createWidth = width;
            _createSizer.Invalidate();
        }
        _createScrollbar?.Refresh();
    }

    // empty name = template's name, or the group's when one is picked
    private string DefaultWorldName()
    {
        var picked = SelectedHostGroup;
        return picked.HasValue && picked.Value.Name.Length > 0
            ? HostForGroups.DefaultWorldName(picked.Value.Name).Resolve()
            : PrettyTemplate(_template);
    }

    private static string GroupAccessLabel(bool membersOnly) => AccessLabels.GroupLabel(membersOnly).Resolve();

    // Lato at FontSmall is about 5.6 units a character plus 26 of pill padding -xlinka
    private static float FormPillWidth(string label) => MathF.Max(76f, label.Length * 5.6f + 26f);

    private static float GroupWidth(IReadOnlyList<string> labels)
    {
        float total = 0f;
        for (int i = 0; i < labels.Count; i++)
            total += FormPillWidth(labels[i]) + PillGap;
        return total > 0f ? total - PillGap : 0f;
    }

    private static List<string> ModeLabels()
    {
        var labels = new List<string>();
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
            labels.Add(WorldsLocale.Mode(mode).Resolve());
        return labels;
    }

    private void FormLabel(Slot parent, string name, in LocaleText text)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, FormLabelHeight);
        LocaleTextRegistry.Bind(_parts.Label(slot, string.Empty, DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), in text);
    }

    private Slot FormGroup(Slot parent, string name, in LocaleText label, float width) => FormGroup(parent, name, label, width, out _);

    // returns the whole group, hiding only the pills leaves a headed empty column -xlinka
    private Slot FormGroup(Slot parent, string name, in LocaleText label, float width, out Slot group)
    {
        group = parent.AddSlot(name);
        group.AttachComponent<RectTransform>();
        BrowserParts.Size(group, width, FormGroupHeight);
        var column = group.AttachComponent<VerticalLayout>();
        column.Spacing.Value = PillGap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        FormLabel(group, "Label", label);
        var pills = group.AddSlot("Pills");
        pills.AttachComponent<RectTransform>();
        BrowserParts.Height(pills, DashTheme.ControlHeight);
        var row = pills.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = PillGap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        return pills;
    }

    private void SelectTemplate(string template)
    {
        _template = template;
        // templates can be social-only, the mode list follows the template and preselects its default
        var allowed = WorldTemplates.AllowedModes(template);
        bool stillAllowed = false;
        for (int i = 0; i < allowed.Count; i++)
            stillAllowed |= allowed[i] == _mode;
        if (!stillAllowed)
            _mode = WorldTemplates.DefaultMode(template);

        foreach (var pair in _templateCards)
        {
            var modes = WorldTemplates.AllowedModes(pair.Key);
            var labels = new List<string>(modes.Count);
            for (int i = 0; i < modes.Count; i++)
                labels.Add(WorldsLocale.Mode(modes[i]).Resolve());
            pair.Value.Apply(PrettyTemplate(pair.Key), string.Join(" · ", labels), WorldTemplates.DefaultMode(pair.Key), null, pair.Key == template);
            pair.Value.ApplyArt(null);
        }

        for (int i = 0; i < _modePills.Count; i++)
        {
            var entry = _modePills[i];
            bool allowedHere = false;
            for (int j = 0; j < allowed.Count; j++)
                allowedHere |= allowed[j] == entry.mode;
            entry.pill.SetActive(allowedHere);
        }
        PaintModePills();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    private void SelectMode(WorldMode mode)
    {
        _mode = mode;
        BrowserParts.SetText(_modeHint, ModeHint(mode));
        PaintModePills();
        MarkDirty();
    }

    private void PaintModePills()
    {
        for (int i = 0; i < _modePills.Count; i++)
            ActionPaint.Pick(_modePills[i].pill, _modePills[i].mode == _mode);
    }

    private void SelectGroupAccess(bool membersOnly)
    {
        _groupMembersOnly = membersOnly;
        for (int i = 0; i < _groupAccessPills.Count; i++)
            ActionPaint.Pick(_groupAccessPills[i].pill, _groupAccessPills[i].membersOnly == _groupMembersOnly);
        MarkDirty();
    }

    private void CycleHostGroup()
    {
        if (_hostGroups.Count == 0)
            return;
        _hostGroupIndex = (_hostGroupIndex + 1) % (_hostGroups.Count + 1);
        // each group starts on its own access tier
        if (SelectedHostGroup is { } picked)
            SelectGroupAccess(picked.MembersOnly);
        ApplyHostForRow();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    private HostGroupOption? SelectedHostGroup
        => _hostGroupIndex > 0 && _hostGroupIndex <= _hostGroups.Count ? _hostGroups[_hostGroupIndex - 1] : null;

    private void ApplyHostForRow()
    {
        if (_hostForRow == null || _hostForRow.IsDestroyed)
            return;
        bool any = _hostGroups.Count > 0;
        if (!any)
            _hostGroupIndex = 0;
        BrowserParts.SetActive(_hostForRow, any);
        var picked = SelectedHostGroup;
        if (_hostForPill != null)
        {
            _hostForPill.SetLabel(picked.HasValue ? BrowserParts.Truncate(picked.Value.Name, 24) : HostForGroups.Nobody.Resolve());
            ActionPaint.Pick(_hostForPill, picked.HasValue);
        }
        // a group's session answers to the group's door, the ordinary who-can-join list doesn't apply
        _createForm?.ShowAccess(!picked.HasValue);
        BrowserParts.SetActive(_groupAccessSlot, picked.HasValue);
    }

    // just names for a pill, the world's door reads the HOST's roster never this -xlinka
    private void EnsureHostGroups()
    {
        if (_hostGroupsFetching || _hostGroupsLoaded || !HostForGroups.SignedIn)
            return;
        _hostGroupsFetching = true;
        StartTask(async () =>
        {
            var options = await HostForGroups.FetchAsync();
            await WorldContext.ToWorld();
            _hostGroupsFetching = false;
            if (IsDestroyed)
                return;
            _hostGroupsLoaded = true;
            MergeHostGroups(options);
            ApplyHostForRow();
            UpdateNewWorldNameLabel();
            MarkDirty();
        });
    }

    private void MergeHostGroups(List<HostGroupOption> options)
    {
        string selected = SelectedHostGroup?.Id ?? string.Empty;
        _hostGroups.Clear();
        for (int i = 0; i < options.Count; i++)
            _hostGroups.Add(options[i]);
        _hostGroupIndex = 0;
        if (selected.Length == 0)
            return;
        for (int i = 0; i < _hostGroups.Count; i++)
        {
            if (string.Equals(_hostGroups[i].Id, selected, StringComparison.Ordinal))
            {
                _hostGroupIndex = i + 1;
                return;
            }
        }
    }

    public void OpenNewWorld()
    {
        // reading ContentSlot builds a never-shown screen, without it every field is null
        _ = ContentSlot;
        OpenCreate();
    }

    public void OpenCreateForGroup(GroupHosting group, string groupName, string worldName, WorldMode mode)
    {
        if (group == null || string.IsNullOrEmpty(group.GroupId))
            return;
        // reading ContentSlot builds a never-shown screen, without it every field below is null
        _ = ContentSlot;
        int index = -1;
        for (int i = 0; i < _hostGroups.Count; i++)
        {
            if (string.Equals(_hostGroups[i].Id, group.GroupId, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            _hostGroups.Add(new HostGroupOption(group.GroupId, group.GroupTag, groupName, group.MembersOnly));
            index = _hostGroups.Count - 1;
        }
        _hostGroupIndex = index + 1;
        SelectGroupAccess(group.MembersOnly);
        OpenCreate();
        _newWorldNameInput.Text.Value = worldName ?? string.Empty;
        var allowed = WorldTemplates.AllowedModes(_template);
        for (int i = 0; i < allowed.Count; i++)
        {
            if (allowed[i] == mode)
            {
                SelectMode(mode);
                break;
            }
        }
        ApplyHostForRow();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    private void HostWorld()
    {
        var manager = Manager;
        if (manager == null)
        {
            SetCreateStatus(WorldsLocale.NoManager.Resolve(), DashTheme.Warning);
            return;
        }
        var picked = SelectedHostGroup;
        string typed = _newWorldNameInput.Text.Value?.Trim() ?? string.Empty;
        var name = typed.Length > 0 ? typed : DefaultWorldName();
        var mode = WorldTemplates.DefaultMode(_template);
        foreach (var allowed in WorldTemplates.AllowedModes(_template))
        {
            if (allowed == _mode) { mode = _mode; break; }
        }
        var hosting = picked.HasValue ? new GroupHosting(picked.Value.Id, picked.Value.Tag, _groupMembersOnly) : null;

        SetCreateStatus(WorldsLocale.Hosting(name).Resolve(), DashTheme.TextDim);
        // the region is for sessions started from now on, so it goes before the world
        WorldDirectory.SetHostRegion(_createForm.Region);
        var world = manager.HostNewWorld(_template, name, _createForm.Access, _createForm.MaxUsers, mode, hosting, mature: _createForm.Mature);
        if (world == null)
        {
            SetCreateStatus(WorldsLocale.HostFailed.Resolve(), DashTheme.Negative);
            return;
        }
        WorldDirectory.SetListing(world, _createForm.Listing(name));
        _createForm.Remember();

        string hosted = WorldsLocale.Hosted(name, WorldsLocale.Mode(mode)).Resolve();
        SetCreateStatus(hosted, DashTheme.TextDim);
        // hosting focuses the new world and leaves the create page, so repeat the result on the main status line
        SetStatus(hosted, DashTheme.TextDim);
        _newWorldNameInput.Text.Value = string.Empty;
        SetFieldFocus(FieldFocus.None);
        UpdateNewWorldNameLabel();
        SelectPlace(Place.Browse);
    }

    private void UpdateNewWorldNameLabel()
    {
        if (_newWorldNameInput == null || _newWorldNameInput.IsDestroyed)
            return;
        string hint = NameHint(DefaultWorldName()).Resolve();
        if (!string.Equals(_newWorldNameInput.Placeholder.Value, hint, StringComparison.Ordinal))
            _newWorldNameInput.Placeholder.Value = hint;
    }

    private void SetCreateStatus(string text, in color textColor)
    {
        BrowserParts.SetText(_createStatus, text);
        BrowserParts.SetColor(_createStatus.Color, textColor);
        MarkDirty();
    }
}
