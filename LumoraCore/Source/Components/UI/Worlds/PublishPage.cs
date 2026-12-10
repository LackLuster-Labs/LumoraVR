// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class PublishPage
{
    private const float LabelHeight = 18f;
    private const float TopHeight = 214f;
    private const float PictureWidth = 300f;
    private const float PictureHeight = 169f;
    private const float PickerHeight = 110f;
    private const float PickerTileWidth = 140f;
    private const float PickerTileHeight = 96f;
    private const float PillHeight = 30f;
    private const float PillGap = 6f;
    private const float ToggleRowHeight = 40f;
    private const float FooterHeight = 40f;
    private const float FactsHeight = 36f;

    public static readonly LocaleText Title = "Worlds.Publish.Title".AsLocale("Publish");
    public static readonly LocaleText LabelName = "Worlds.Publish.Name".AsLocale("NAME");
    public static readonly LocaleText LabelDescription = "Worlds.Publish.Description".AsLocale("DESCRIPTION");
    public static readonly LocaleText DescriptionHint = "Worlds.Publish.Description.Hint".AsLocale("What is this place? What do people do here?");
    public static readonly LocaleText LabelTags = "Worlds.Publish.Tags".AsLocale("TAGS");
    public static readonly LocaleText MoreTagsHint = "Worlds.Publish.Tags.Hint".AsLocale("Another tag");
    public static readonly LocaleText AddTag = "Worlds.Publish.Tags.Add".AsLocale("Add");
    public static readonly LocaleText BadTag = "Worlds.Publish.Tags.Bad".AsLocale("A tag is letters, digits, dashes, dots, plusses or underscores, up to 32 of them.");
    public static readonly LocaleText TooManyTags = "Worlds.Publish.Tags.TooMany".AsLocale("A world has at most {0} tags.");
    public static readonly LocaleText LabelMode = "Worlds.Publish.Mode".AsLocale("MODE LOCK");
    private static readonly LocaleText LabelContent = "Worlds.Publish.Content".AsLocale("GOOD TO KNOW BEFORE VISITING");
    private static readonly LocaleText ContentHint = "Worlds.Publish.Content.Hint".AsLocale("Pick any that fit. They show as chips on the world and people can leave them out of searches.");
    private static readonly LocaleText LabelPlatform = "Worlds.Publish.Platform".AsLocale("RUNS ON");
    private static readonly LocaleText PlatformUnknown = "Worlds.Publish.Platform.Unknown".AsLocale("Not tested");
    private static readonly LocaleText PlatformStandalone = "Worlds.Device.Standalone".AsLocale("Works on standalone");
    private static readonly LocaleText PlatformPc = "Worlds.Device.Pc".AsLocale("PC only");
    public static readonly LocaleText ModeNone = "Worlds.Publish.Mode.None".AsLocale("None");
    public static readonly LocaleText LabelVisibility = "Worlds.Publish.Visibility".AsLocale("WHO CAN FIND IT");
    public static readonly LocaleText Private = "Worlds.Publish.Visibility.Private".AsLocale("Private");
    public static readonly LocaleText Unlisted = "Worlds.Publish.Visibility.Unlisted".AsLocale("Unlisted");
    public static readonly LocaleText Listed = "Worlds.Publish.Visibility.Listed".AsLocale("Listed");
    public static readonly LocaleText PrivateHint = "Worlds.Publish.Visibility.Private.Hint".AsLocale("Only you can see it or open it.");
    public static readonly LocaleText UnlistedHint = "Worlds.Publish.Visibility.Unlisted.Hint".AsLocale("Anyone holding an orb of it can open it. It isn't on any list.");
    public static readonly LocaleText ListedHint = "Worlds.Publish.Visibility.Listed.Hint".AsLocale("Anyone can find it on Published.");
    public static readonly LocaleText Mature = "Worlds.Publish.Mature".AsLocale("Mature");
    public static readonly LocaleText MatureHint = "Worlds.Publish.Mature.Hint".AsLocale("Kept off the lists, and only for accounts with a verified age.");
    public static readonly LocaleText MatureForced = "Worlds.Publish.Mature.Forced".AsLocale("One of its tags marks it as mature, so this stays on.");
    public static readonly LocaleText Copies = "Worlds.Publish.Copies".AsLocale("Allow copies");
    public static readonly LocaleText CopiesHint = "Worlds.Publish.Copies.Hint".AsLocale("Off: nobody but your side can save a copy of it while they are in it.");
    public static readonly LocaleText ChoosePicture = "Worlds.Publish.Picture.Choose".AsLocale("Choose picture");
    public static readonly LocaleText UseView = "Worlds.Publish.Picture.View".AsLocale("Use my view");
    public static readonly LocaleText PickerEmpty = "Worlds.Publish.Picture.Empty".AsLocale("Nothing with a picture here.");
    public static readonly LocaleText PictureUploading = "Worlds.Publish.Picture.Uploading".AsLocale("Sending your picture…");
    public static readonly LocaleText PictureFailed = "Worlds.Publish.Picture.Failed".AsLocale("That picture couldn't be sent. Try again in a moment.");
    public static readonly LocaleText NoView = "Worlds.Publish.Picture.NoView".AsLocale("There is no clean view of this world yet. Close the dash for a moment and try again.");
    public static readonly LocaleText Publish = "Worlds.Publish.Button".AsLocale("Publish");
    public static readonly LocaleText SaveDetails = "Worlds.Publish.SaveDetails".AsLocale("Save details");
    public static readonly LocaleText Update = "Worlds.Publish.Update".AsLocale("Update");
    public static readonly LocaleText Unlist = "Worlds.Publish.Unlist".AsLocale("Unlist");
    public static readonly LocaleText Delete = "Worlds.Publish.Delete".AsLocale("Delete");
    public static readonly LocaleText DeleteTitle = "Worlds.Publish.Delete.Title".AsLocale("Delete this published world?");
    public static readonly LocaleText DeleteMessage = "Worlds.Publish.Delete.Message".AsLocale("\"{0}\" comes off every list and orbs of it will say it was removed. People in a session of it stay until they leave. Your save stays in your inventory.");
    public static readonly LocaleText Looking = "Worlds.Publish.Looking".AsLocale("Looking for this save's world…");
    public static readonly LocaleText Working = "Worlds.Publish.Working".AsLocale("Working…");
    public static readonly LocaleText Published = "Worlds.Publish.Done".AsLocale("Published as version {0}.");
    public static readonly LocaleText Saved = "Worlds.Publish.Saved".AsLocale("Details saved.");
    public static readonly LocaleText Updated = "Worlds.Publish.Updated".AsLocale("Updated to version {0}.");
    public static readonly LocaleText Unchanged = "Worlds.Publish.Unchanged".AsLocale("Your save hasn't changed since version {0}, so there is nothing to update.");
    public static readonly LocaleText DidUnlist = "Worlds.Publish.Unlisted".AsLocale("Unlisted. Orbs of it still work, and it is off the lists.");
    public static readonly LocaleText Deleted = "Worlds.Publish.Deleted".AsLocale("Deleted \"{0}\".");
    public static readonly LocaleText UnsavedNote = "Worlds.Publish.Unsaved".AsLocale("This world has changes you haven't saved. Publishing takes your last save, so save first to include them.");
    public static readonly LocaleText NewNote = "Worlds.Publish.New".AsLocale("Fill in what people should see, then publish. You can change all of it later.");
    public static readonly LocaleText NeedsSave = "Worlds.Publish.NeedsSave".AsLocale("Save this world first. Publishing works from a save.");
    public static readonly LocaleText NotOwner = "Worlds.Publish.NotOwner".AsLocale("This world isn't yours to publish.");
    public static readonly LocaleText StillSaving = "Worlds.Publish.StillSaving".AsLocale("Your save is still uploading. Try again when it has finished.");
    public static readonly LocaleText Facts = "Worlds.Publish.Facts".AsLocale("Version {0} · {1} · published {2}");
    public static readonly LocaleText FactsHidden = "Worlds.Publish.Facts.Hidden".AsLocale("Hidden by staff: {0}");
    public static readonly LocaleText FactsTakenDown = "Worlds.Publish.Facts.TakenDown".AsLocale("Taken down, so it can't be changed.");

    public readonly Slot Root;
    public Action? Changed;
    public Action<string>? Closed;

    private readonly Worker _owner;
    private readonly BrowserParts _parts;
    private readonly ThumbnailCache _thumbnails;
    private readonly Func<WorldTagRules?> _rules;
    private readonly Action _dirty;
    private readonly ScrollContentSizer _sizer;
    private readonly DashScrollbar _scrollbar;
    private readonly TextInput _name;
    private readonly TextInput _description;
    private readonly TextInput _freeTag;
    private readonly ArtBlock _art;
    private readonly PillButton _viewButton;
    private readonly Slot _pickerRow;
    private readonly Slot _pickerStrip;
    private readonly Slot _pickerCards;
    private readonly RectTransform _pickerCardsRect;
    private readonly Text _pickerPath;
    private readonly InventoryPicker _picker;
    private readonly List<WorldCard> _pickerTiles = new();
    private readonly Slot _categoryRow;
    private readonly List<(string Tag, PillButton Pill)> _categoryPills = new();
    private readonly Slot _freeTags;
    private readonly List<PillButton> _freeTagPills = new();
    private readonly List<(string? Mode, PillButton Pill)> _modePills = new();
    private readonly List<(string Visibility, PillButton Pill)> _visibilityPills = new();
    private readonly Text _visibilityHint;
    private readonly ToggleSwitch _matureSwitch;
    private readonly Text _matureHint;
    private readonly List<(string Id, PillButton Pill)> _labelPills = new();
    private readonly Text _labelHint;
    private readonly List<(string Platform, PillButton Pill)> _platformPills = new();
    private readonly ToggleSwitch _copiesSwitch;
    private readonly Slot _factsRow;
    private readonly Text _facts;
    private readonly Text _note;
    private readonly PillButton _primary;
    private readonly PillButton _update;
    private readonly PillButton _unlist;
    private readonly PillButton _delete;
    private readonly Text _status;

    private PublishedWorldInfo? _info;
    private string? _itemId;
    private World? _world;
    private string _saveName = string.Empty;
    private string? _savePicture;
    private string? _draftPicture;
    private string? _draftMode;
    private string _draftVisibility = WorldVisibility.Listed;
    private bool _draftMature;
    private bool _draftCopies;
    private readonly List<string> _draftLabels = new();
    private string _draftPlatform = string.Empty;
    private readonly List<string> _draftTags = new();
    private bool _busy;
    private bool _picking;
    private int _ticket;
    private float _width;
    private string _rulesFor = string.Empty;

    public PublishPage(Worker owner, BrowserParts parts, ThumbnailCache thumbnails, Func<WorldTagRules?> rules, Slot pages, Action dirty)
    {
        _owner = owner;
        _parts = parts;
        _thumbnails = thumbnails;
        _rules = rules;
        _dirty = dirty;

        Root = BrowserParts.Child(pages, "Publish");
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

        // picture left, name right, fixed height so nothing here depends on measuring
        var top = form.AddSlot("Top");
        top.AttachComponent<RectTransform>();
        BrowserParts.Height(top, TopHeight);
        var topLayout = top.AttachComponent<HorizontalLayout>();
        topLayout.Spacing.Value = DashTheme.GapLarge;
        topLayout.StretchWidth.Value = false;
        topLayout.StretchHeight.Value = true;

        var left = top.AddSlot("Picture");
        left.AttachComponent<RectTransform>();
        var leftLayout = left.AttachComponent<VerticalLayout>();
        leftLayout.Spacing.Value = DashTheme.Gap;
        leftLayout.StretchWidth.Value = true;
        leftLayout.StretchHeight.Value = false;
        BrowserParts.Size(left, PictureWidth, TopHeight);
        var frame = left.AddSlot("Frame");
        frame.AttachComponent<RectTransform>();
        frame.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(frame, PictureHeight);
        BrowserParts.Panel(frame, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, 2f);
        _art = new ArtBlock(parts, frame, DashTheme.RadiusCard - 2f, 64f, 2f);
        var pictureButtons = left.AddSlot("PictureButtons");
        pictureButtons.AttachComponent<RectTransform>();
        BrowserParts.Height(pictureButtons, DashTheme.ControlHeight);
        var pictureRow = pictureButtons.AttachComponent<HorizontalLayout>();
        pictureRow.Spacing.Value = DashTheme.Gap;
        pictureRow.StretchWidth.Value = false;
        pictureRow.StretchHeight.Value = false;
        Button(pictureButtons, ChoosePicture, 146f, TogglePicker);
        _viewButton = Button(pictureButtons, UseView, 146f, TakeView);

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
        FormLabel(fields, LabelDescription);
        var descriptionRow = fields.AddSlot("Description");
        descriptionRow.AttachComponent<RectTransform>();
        descriptionRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(descriptionRow, TopHeight - 2f * LabelHeight - DashTheme.ControlHeight - 3f * PillGap);
        _description = DashTextField.Attach(descriptionRow, parts.Regular, DashTheme.FontBody, DescriptionHint.Resolve(), 2048);
        _description.Multiline.Value = true;
        if (descriptionRow.FindChild("Text", recursive: false)?.GetComponent<Text>() is { } descriptionText)
        {
            descriptionText.WordWrap.Value = true;
            descriptionText.VerticalAlignment.Value = TextVerticalAlignment.Top;
            var rect = SettingsUI.Rect(descriptionText.Slot);
            SettingsUI.SetOffsets(rect, new float2(DashTextField.TextInset, 6f), new float2(-DashTextField.TextInset, -6f));
        }

        // picture picker row, only shown while picking
        _pickerRow = form.AddSlot("PickerRow");
        _pickerRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_pickerRow, PickerHeight + LabelHeight + PillGap);
        var pickerColumn = _pickerRow.AttachComponent<VerticalLayout>();
        pickerColumn.Spacing.Value = PillGap;
        pickerColumn.StretchWidth.Value = true;
        pickerColumn.StretchHeight.Value = false;
        var pathSlot = _pickerRow.AddSlot("Path");
        pathSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(pathSlot, LabelHeight);
        _pickerPath = parts.Label(pathSlot, string.Empty, DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold);
        _pickerStrip = _pickerRow.AddSlot("Strip");
        _pickerStrip.AttachComponent<RectTransform>();
        BrowserParts.Height(_pickerStrip, PickerHeight);
        _pickerStrip.AttachComponent<Mask>().ShowShape.Value = false;
        var pickerScroll = _pickerStrip.AttachComponent<ScrollRect>();
        pickerScroll.RowsActOnRelease.Value = true;
        pickerScroll.WheelScrollsHorizontal.Value = true;
        pickerScroll.ScrollSensitivity.Value = new float2(1f, 4f);
        _pickerCards = _pickerStrip.AddSlot("Cards");
        _pickerCardsRect = _pickerCards.AttachComponent<RectTransform>();
        _pickerCardsRect.AnchorMin.Value = float2.Zero;
        _pickerCardsRect.AnchorMax.Value = new float2(0f, 1f);
        _pickerCardsRect.OffsetMin.Value = float2.Zero;
        _pickerCardsRect.OffsetMax.Value = float2.Zero;
        var pickerCardRow = _pickerCards.AttachComponent<HorizontalLayout>();
        pickerCardRow.Spacing.Value = DashTheme.Gap;
        pickerCardRow.StretchWidth.Value = false;
        pickerCardRow.StretchHeight.Value = true;
        pickerScroll.Content.Target = _pickerCardsRect;
        BrowserParts.SetActive(_pickerRow, false);
        _picker = new InventoryPicker(() => new CloudInventorySource(), () => owner.World, () => _picking, OnPickerChanged);

        // right under the name, Publish makes it public by default so keep the choice in sight without scrolling
        var visibilityGroup = Group(form, "Visibility", LabelVisibility, 3f * 100f + 2f * PillGap);
        AddVisibilityPill(visibilityGroup, WorldVisibility.Listed, Listed);
        AddVisibilityPill(visibilityGroup, WorldVisibility.Unlisted, Unlisted);
        AddVisibilityPill(visibilityGroup, WorldVisibility.Private, Private);
        var hintSlot = form.AddSlot("VisibilityHint");
        hintSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(hintSlot, LabelHeight);
        _visibilityHint = parts.Label(hintSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        FormLabel(form, LabelTags);
        _categoryRow = form.AddSlot("Categories");
        _categoryRow.AttachComponent<RectTransform>();
        var categoryWrap = _categoryRow.AttachComponent<WrapLayout>();
        categoryWrap.Spacing.Value = PillGap;
        categoryWrap.LineSpacing.Value = PillGap;
        categoryWrap.RowAlignment.Value = LayoutAlignment.Start;

        var more = form.AddSlot("MoreTags");
        more.AttachComponent<RectTransform>();
        BrowserParts.Height(more, DashTheme.ControlHeight);
        var moreRow = more.AttachComponent<HorizontalLayout>();
        moreRow.Spacing.Value = DashTheme.Gap;
        moreRow.StretchWidth.Value = false;
        moreRow.StretchHeight.Value = false;
        var freeField = more.AddSlot("Field");
        freeField.AttachComponent<RectTransform>();
        freeField.AttachComponent<DrawBatchRoot>();
        BrowserParts.Size(freeField, 260f, DashTheme.ControlHeight);
        _freeTag = DashTextField.Attach(freeField, parts.Regular, DashTheme.FontBody, MoreTagsHint.Resolve(), WorldTags.MaxLength);
        _freeTag.EditingFinished += (_, _) => AddFreeTag();
        Button(more, AddTag, 64f, AddFreeTag);

        _freeTags = form.AddSlot("FreeTags");
        _freeTags.AttachComponent<RectTransform>();
        var freeWrap = _freeTags.AttachComponent<WrapLayout>();
        freeWrap.Spacing.Value = PillGap;
        freeWrap.LineSpacing.Value = PillGap;
        freeWrap.RowAlignment.Value = LayoutAlignment.Start;

        var modeGroup = Group(form, "Mode", LabelMode, 4f * 92f + 3f * PillGap);
        AddModePill(modeGroup, null, ModeNone.Resolve());
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
            AddModePill(modeGroup, mode.ToString(), WorldsLocale.Mode(mode).Resolve());

        // what a visitor should know before they go, chosen here and shown as chips wherever the world is listed
        FormLabel(form, LabelContent);
        var labels = form.AddSlot("Labels");
        labels.AttachComponent<RectTransform>();
        var labelWrap = labels.AttachComponent<WrapLayout>();
        labelWrap.Spacing.Value = PillGap;
        labelWrap.LineSpacing.Value = PillGap;
        labelWrap.RowAlignment.Value = LayoutAlignment.Start;
        foreach (var id in Lumora.Core.WorldBrowsing.WorldLabels.All)
        {
            string captured = id;
            string word = Lumora.Core.WorldBrowsing.WorldBrowsingWords.Label(id);
            var pill = parts.AddButton(labels, word, MathF.Max(76f, word.Length * 6.6f + 26f), PillHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => ToggleLabel(captured));
            _labelPills.Add((id, pill));
        }
        var labelHintSlot = form.AddSlot("LabelHint");
        labelHintSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(labelHintSlot, LabelHeight);
        _labelHint = parts.Label(labelHintSlot, ContentHint.Resolve(), DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        // a badge only, nobody is kept out by it
        var platformGroup = Group(form, "Platform", LabelPlatform, 3f * 150f + 2f * PillGap);
        AddPlatformPill(platformGroup, Lumora.Core.WorldBrowsing.WorldPlatforms.Unknown, PlatformUnknown.Resolve());
        AddPlatformPill(platformGroup, Lumora.Core.WorldBrowsing.WorldPlatforms.Standalone, PlatformStandalone.Resolve());
        AddPlatformPill(platformGroup, Lumora.Core.WorldBrowsing.WorldPlatforms.PcOnly, PlatformPc.Resolve());

        _matureSwitch = ToggleRow(form, "Mature", Mature, MatureHint, ToggleMature, out _matureHint);
        _copiesSwitch = ToggleRow(form, "Copies", Copies, CopiesHint, ToggleCopies, out _);

        _factsRow = form.AddSlot("Facts");
        _factsRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_factsRow, FactsHeight);
        _facts = parts.Label(_factsRow, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular, wrap: true);

        var noteSlot = form.AddSlot("Note");
        noteSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(noteSlot, FactsHeight);
        _note = parts.Label(noteSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular, wrap: true);

        var footer = Root.AddSlot("Footer");
        BrowserParts.PinBottom(footer.AttachComponent<RectTransform>(), 0f, FooterHeight);
        var footerRow = footer.AttachComponent<HorizontalLayout>();
        footerRow.Spacing.Value = DashTheme.Gap;
        footerRow.StretchWidth.Value = false;
        footerRow.StretchHeight.Value = false;
        _primary = parts.AddButton(footer, Publish.Resolve(), 150f, FooterHeight, DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed,
            DashTheme.OnAccent, BrowserParts.Weight.Semibold, PrimaryPressed);
        _primary.Text.Size.Value = DashTheme.FontBody;
        _update = Button(footer, Update, 96f, UpdatePressed, FooterHeight);
        _unlist = Button(footer, Unlist, 88f, UnlistPressed, FooterHeight);
        _delete = parts.AddButton(footer, Delete.Resolve(), 88f, FooterHeight, DashTheme.Surface, DashTheme.Negative, DashTheme.NegativeHover,
            DashTheme.Negative, BrowserParts.Weight.Semibold, DeletePressed);
        var statusSlot = footer.AddSlot("Status");
        statusSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(statusSlot, 1f, 0f);
        BrowserParts.Height(statusSlot, FooterHeight);
        _status = parts.Label(statusSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular, padLeft: 6f, wrap: true);
        _status.VerticalAlignment.Value = TextVerticalAlignment.Middle;

        Root.ActiveSelf.Value = false;
    }

    // BUILD HELPERS

    private PillButton Button(Slot parent, LocaleText label, float width, Action act, float height = DashTheme.ControlHeight)
    {
        var pill = _parts.AddButton(parent, label.Resolve(), width, height, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Semibold, act);
        return pill;
    }

    private void FormLabel(Slot parent, LocaleText text)
    {
        var slot = parent.AddSlot("Label");
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, LabelHeight);
        _parts.Label(slot, text.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold);
    }

    private Slot Group(Slot parent, string name, LocaleText label, float width)
    {
        var group = parent.AddSlot(name);
        group.AttachComponent<RectTransform>();
        BrowserParts.Size(group, width, LabelHeight + PillGap + PillHeight);
        var column = group.AttachComponent<VerticalLayout>();
        column.Spacing.Value = PillGap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        FormLabel(group, label);
        var pills = group.AddSlot("Pills");
        pills.AttachComponent<RectTransform>();
        BrowserParts.Height(pills, PillHeight);
        var row = pills.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = PillGap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        return pills;
    }

    private void AddModePill(Slot parent, string? mode, string label)
    {
        var pill = _parts.AddButton(parent, label, 92f, PillHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, () =>
            {
                _draftMode = mode;
                PaintChoices();
            });
        _modePills.Add((mode, pill));
    }

    private void AddVisibilityPill(Slot parent, string visibility, LocaleText label)
    {
        var pill = _parts.AddButton(parent, label.Resolve(), 100f, PillHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, () =>
            {
                _draftVisibility = visibility;
                PaintChoices();
            });
        _visibilityPills.Add((visibility, pill));
    }

    private ToggleSwitch ToggleRow(Slot parent, string name, LocaleText label, LocaleText hint, Action pressed, out Text hintText)
    {
        var row = parent.AddSlot(name);
        row.AttachComponent<RectTransform>();
        BrowserParts.Height(row, ToggleRowHeight);
        var body = BrowserParts.Panel(row, DashTheme.Field, DashTheme.RadiusControl);
        var button = row.AttachComponent<Button>();
        button.Clicked += (_, _) => pressed();
        var host = row.AddSlot("Switch");
        var hostRect = host.AttachComponent<RectTransform>();
        hostRect.AnchorMin.Value = float2.Zero;
        hostRect.AnchorMax.Value = new float2(0f, 1f);
        hostRect.OffsetMin.Value = new float2(12f, 0f);
        hostRect.OffsetMax.Value = new float2(12f + ToggleSwitch.Width, 0f);
        var toggle = ToggleSwitch.Build(host, _parts.Regular);

        const float textLeft = 12f + ToggleSwitch.Width + 8f;
        var nameText = SettingsUI.Label(row, "Name", _parts.FontFor(BrowserParts.Weight.Semibold), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0f, 1f), new float2(textLeft, 0f), new float2(textLeft + 120f, 0f));
        BrowserParts.SetText(nameText, label.Resolve());
        hintText = SettingsUI.Label(row, "Hint", _parts.Regular, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(textLeft + 124f, 0f), new float2(-12f, 0f));
        BrowserParts.SetText(hintText, hint.Resolve());
        return toggle;
    }

    // OPENING

    // a save that already has a published world opens it for editing, otherwise it's a new publish
    public void OpenForSave(string itemId, string saveName, string? savePicture, World? world)
    {
        Reset();
        _itemId = itemId;
        _world = world;
        _saveName = saveName;
        _savePicture = savePicture ?? InventorySync.Find(itemId)?.ToEntry().ThumbnailHash;
        _name.Text.Value = saveName;
        if (world != null)
        {
            _description.Text.Value = world.RootSlot?.GetComponent<WorldSettings>()?.Description.Value ?? string.Empty;
            _draftTags.AddRange(PublishedWorlds.TagsOf(world));
        }
        Apply();
        SetStatus(Looking, DashTheme.TextMuted);
        int ticket = _ticket;
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        _owner.StartTask(async () =>
        {
            var found = await client.GetPublishedWorldsFromItem(itemId);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (found.Success && found.Data?.Items is { Count: > 0 } items)
            {
                Take(items[0]);
                ClearStatus();
            }
            else if (found.Failed)
                SetStatus(PublishedWorldWords.Problem(found.Error, found.Message), DashTheme.Warning);
            else
                SetStatus(world != null && world.HasUnsavedChanges() ? UnsavedNote : NewNote, DashTheme.TextMuted);
        });
    }

    public void OpenForWorld(PublishedWorldInfo info, World? world)
    {
        Reset();
        _world = world;
        _saveName = info.Name;
        Take(info);
    }

    private void Reset()
    {
        _ticket++;
        _info = null;
        _itemId = null;
        _world = null;
        _saveName = string.Empty;
        _savePicture = null;
        _draftPicture = null;
        _draftMode = null;
        _draftVisibility = WorldVisibility.Listed;
        _draftMature = false;
        _draftCopies = false;
        _draftTags.Clear();
        _draftLabels.Clear();
        _draftPlatform = string.Empty;
        _busy = false;
        _picking = false;
        BrowserParts.SetActive(_pickerRow, false);
        _name.Text.Value = string.Empty;
        _description.Text.Value = string.Empty;
        _freeTag.Text.Value = string.Empty;
        _width = 0f;
        ClearStatus();
    }

    private void Take(PublishedWorldInfo info)
    {
        _info = info;
        _saveName = info.Name;
        _name.Text.Value = info.Name;
        _description.Text.Value = info.Description;
        _draftTags.Clear();
        _draftTags.AddRange(info.Tags);
        _draftMode = string.IsNullOrEmpty(info.ModeLock) ? null : info.ModeLock;
        _draftVisibility = info.Visibility;
        _draftMature = info.Mature;
        _draftCopies = info.AllowCopies;
        _draftLabels.Clear();
        _draftLabels.AddRange(info.Labels);
        _draftPlatform = info.Platform ?? string.Empty;
        _draftPicture = null;
        Apply();
    }

    private void Apply()
    {
        EnsureCategories();
        RebuildFreeTags();
        PaintChoices();

        bool have = _info != null;
        BrowserParts.SetActive(_factsRow, have);
        _primary.SetLabel((have ? SaveDetails : Publish).Resolve());
        _update.SetActive(have && _info!.CanEdit);
        _unlist.SetActive(have && _info!.CanEdit && _info.Visibility == WorldVisibility.Listed);
        _delete.SetActive(have && _info!.CanEdit);
        _primary.SetEnabled(!have || _info!.CanEdit);
        if (have)
            BrowserParts.SetText(_facts, FactsLine(_info!));
        _viewButton.SetActive(_world != null && ReferenceEquals(_world, Engine.Current?.WorldManager?.FocusedWorld));
        ShowPicture();
        _dirty();
    }

    private static string FactsLine(PublishedWorldInfo info)
    {
        var parts = new List<string>(2);
        if (info.Version != null)
        {
            var when = info.FirstPublishedAt ?? info.CreatedAt;
            parts.Add(F(Facts, info.Version.Number, Inventory.FormatBytes(info.Version.TotalBytes), when.ToLocalTime().ToString("d MMM yyyy")));
        }
        if (info.Moderation == "TakenDown")
            parts.Add(FactsTakenDown.Resolve());
        else if (info.Moderation == "Hidden")
            parts.Add(F(FactsHidden, info.HiddenReason ?? string.Empty));
        return string.Join("\n", parts);
    }

    private void ShowPicture()
    {
        string name = _name.Text.Value ?? string.Empty;
        string? hash = _draftPicture ?? _info?.ThumbnailHash ?? _savePicture;
        WorldMode? mode = Enum.TryParse<WorldMode>(_draftMode ?? _info?.Version?.Mode, ignoreCase: true, out var read) ? read : null;
        _art.SetPlaceholder(mode, name);
        string key = "publish|" + (hash ?? string.Empty);
        _thumbnails.OfferHash(key, hash);
        _art.SetTexture(hash == null ? null : _thumbnails.Get(key));
    }

    // per frame for a picture finishing its load and the sizer following a window resize
    public void Tick()
    {
        float width = _sizer.Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        if (width > 0f && MathF.Abs(width - _width) > 0.5f)
        {
            _width = width;
            _sizer.Invalidate();
        }
        _scrollbar.Refresh();
        ShowPicture();
        EnsureCategories();
    }

    // TAGS AND CHOICES

    private void EnsureCategories()
    {
        var rules = _rules();
        if (rules == null)
            return;
        string key = string.Join(',', rules.Categories);
        if (key == _rulesFor)
            return;
        _rulesFor = key;
        foreach (var (_, pill) in _categoryPills)
            pill.Root.Destroy();
        _categoryPills.Clear();
        foreach (var category in rules.Categories)
        {
            var captured = category;
            string label = WorldTagWords.Label(category);
            var pill = _parts.AddButton(_categoryRow, label, MathF.Max(70f, label.Length * 6.6f + 24f), PillHeight, DashTheme.Surface, DashTheme.SurfaceHover,
                DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => ToggleTag(captured));
            _categoryPills.Add((category, pill));
        }
        PaintChoices();
        RebuildFreeTags();
        _sizer.Invalidate();
        _dirty();
    }

    private bool IsCategory(string tag) => _rules()?.Categories.Contains(tag) == true;

    private void ToggleTag(string tag)
    {
        if (!_draftTags.Remove(tag))
        {
            if (_draftTags.Count >= (_rules()?.MaxTags ?? WorldTags.MaxTags))
            {
                SetStatus(F(TooManyTags, _rules()?.MaxTags ?? WorldTags.MaxTags), DashTheme.Warning);
                return;
            }
            _draftTags.Add(tag);
        }
        RebuildFreeTags();
        PaintChoices();
    }

    private void AddFreeTag()
    {
        string typed = _freeTag.Text.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(typed))
            return;
        var tag = WorldTags.Normalize(typed);
        if (tag == null || WorldTags.IsSystem(typed))
        {
            SetStatus(BadTag, DashTheme.Warning);
            return;
        }
        _freeTag.Text.Value = string.Empty;
        if (!_draftTags.Contains(tag))
            ToggleTag(tag);
    }

    private void RebuildFreeTags()
    {
        foreach (var pill in _freeTagPills)
            pill.Root.Destroy();
        _freeTagPills.Clear();
        foreach (var tag in _draftTags)
        {
            if (IsCategory(tag))
                continue;
            var captured = tag;
            var pill = _parts.AddButton(_freeTags, tag + "  ×", MathF.Max(60f, tag.Length * 6.6f + 40f), PillHeight, DashTheme.AccentSoft, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
                DashTheme.Accent, BrowserParts.Weight.Semibold, () => ToggleTag(captured));
            _freeTagPills.Add(pill);
        }
        BrowserParts.SetActive(_freeTags, _freeTagPills.Count > 0);
        _sizer.Invalidate();
        _dirty();
    }

    private bool MarkedMature => _rules()?.MatureWords is { } words && _draftTags.Any(words.Contains);

    private void PaintChoices()
    {
        foreach (var (tag, pill) in _categoryPills)
            Paint(pill, _draftTags.Contains(tag));
        foreach (var (mode, pill) in _modePills)
            Paint(pill, string.Equals(mode, _draftMode, StringComparison.OrdinalIgnoreCase));
        foreach (var (visibility, pill) in _visibilityPills)
            Paint(pill, visibility == _draftVisibility);
        BrowserParts.SetText(_visibilityHint, (_draftVisibility == WorldVisibility.Listed ? ListedHint
            : _draftVisibility == WorldVisibility.Unlisted ? UnlistedHint : PrivateHint).Resolve());
        foreach (var (id, pill) in _labelPills)
            Paint(pill, _draftLabels.Contains(id));
        BrowserParts.SetText(_labelHint, _draftLabels.Count == 0 ? ContentHint.Resolve()
            : string.Join(" · ", _draftLabels.Select(Lumora.Core.WorldBrowsing.WorldBrowsingWords.LabelHint)));
        foreach (var (platform, pill) in _platformPills)
            Paint(pill, platform == _draftPlatform);
        bool forced = MarkedMature;
        _matureSwitch.SetValue(_draftMature || forced, !forced);
        BrowserParts.SetText(_matureHint, (forced ? MatureForced : MatureHint).Resolve());
        _copiesSwitch.SetValue(_draftCopies, true);
        _dirty();
    }

    private static void Paint(PillButton pill, bool selected)
    {
        if (selected)
            pill.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent);
        else
            pill.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim);
    }

    private void ToggleMature()
    {
        if (MarkedMature)
            return;
        _draftMature = !_draftMature;
        PaintChoices();
    }

    private void ToggleLabel(string id)
    {
        if (!_draftLabels.Remove(id))
            _draftLabels.Add(id);
        PaintChoices();
    }

    private void AddPlatformPill(Slot parent, string platform, string label)
    {
        string captured = platform;
        var pill = _parts.AddButton(parent, label, 150f, PillHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.TextDim, BrowserParts.Weight.Semibold, () =>
            {
                _draftPlatform = captured;
                PaintChoices();
            });
        _platformPills.Add((platform, pill));
    }

    private void ToggleCopies()
    {
        _draftCopies = !_draftCopies;
        PaintChoices();
    }

    // PICTURE

    private void TogglePicker()
    {
        _picking = !_picking;
        BrowserParts.SetActive(_pickerRow, _picking);
        if (_picking)
            _picker.Open(items: false);
        _sizer.Invalidate();
        _dirty();
    }

    private void OnPickerChanged()
    {
        if (!_picking)
            return;
        foreach (var tile in _pickerTiles)
            tile.Destroy();
        _pickerTiles.Clear();
        var tiles = _picker.Tiles(out int choosable);
        string path = _picker.Path(ChoosePicture.Resolve());
        BrowserParts.SetText(_pickerPath, choosable == 0 && _picker.Load == InventoryPicker.LoadState.Loaded ? path + "  ·  " + PickerEmpty.Resolve() : path);
        foreach (var tile in tiles)
        {
            var captured = tile;
            var card = new WorldCard(_parts, _pickerCards, "Tile", PickerTileWidth, PickerTileHeight);
            card.Apply(tile.Name, tile.Meta ?? string.Empty, null, null, false);
            if (tile.Hash != null)
            {
                string key = "picker|" + tile.Hash;
                _thumbnails.OfferHash(key, tile.Hash);
                card.ApplyArt(_thumbnails.Get(key));
            }
            card.Activate = () => PickTile(captured);
            _pickerTiles.Add(card);
        }
        _pickerCardsRect.OffsetMax.Value = new float2(tiles.Count * (PickerTileWidth + DashTheme.Gap), 0f);
        _dirty();
    }

    private void PickTile(PeopleTile tile)
    {
        if (_picker.Step(tile))
            return;
        _picker.PictureOf(tile, hash =>
        {
            _draftPicture = hash;
            TogglePicker();
            ShowPicture();
            _dirty();
        });
    }

    private void TakeView()
    {
        var client = Engine.Current?.CDNClient;
        var bytes = ViewOfWorld();
        if (client == null || bytes == null || bytes.Length == 0)
        {
            SetStatus(NoView, DashTheme.Warning);
            return;
        }
        SetStatus(PictureUploading, DashTheme.TextDim);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var sent = await client.UploadContent(bytes, hash, ".jpg", "image/jpeg");
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (sent.Failed)
            {
                SetStatus(PictureFailed, DashTheme.Warning);
                return;
            }
            _draftPicture = hash;
            ClearStatus();
            ShowPicture();
            _dirty();
        });
    }

    private byte[]? ViewOfWorld()
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && input.TryCaptureWorldView(512, 288, out var jpeg) && jpeg != null && jpeg.Length > 0)
            return jpeg;
        return _world?.PreviewThumbnailBase64 is { Length: > 0 } kept ? Convert.FromBase64String(kept) : null;
    }

    // ACTIONS

    private PublishedWorldDraft Draft() => new()
    {
        Name = string.IsNullOrWhiteSpace(_name.Text.Value) ? _saveName : _name.Text.Value.Trim(),
        Description = _description.Text.Value?.Trim() ?? string.Empty,
        Tags = _draftTags.ToList(),
        ThumbnailHash = _draftPicture,
        Mature = _draftMature || MarkedMature,
        AllowCopies = _draftCopies,
        // empty clears the lock on an edit, a publish has none
        ModeLock = _draftMode ?? (_info != null ? string.Empty : null),
        Labels = _draftLabels.ToList(),
        Platform = _draftPlatform,
    };

    private void Run(Func<LumoraClient, System.Threading.Tasks.Task<ApiResponse<PublishedWorldInfo>>> call, Func<PublishedWorldInfo, string> said)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        SetStatus(Working, DashTheme.TextDim);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            ApiResponse<PublishedWorldInfo> answer;
            try
            {
                answer = await call(client);
            }
            catch (Exception ex)
            {
                answer = ApiResponse<PublishedWorldInfo>.Fail(System.Net.HttpStatusCode.ServiceUnavailable, ex.Message);
            }
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (answer.Failed || answer.Data == null)
            {
                SetStatus(PublishedWorldWords.Problem(answer.Error, answer.Message), DashTheme.Warning);
                return;
            }
            Take(answer.Data);
            PublishedWorlds.Follow(FollowsHere(answer.Data), answer.Data);
            PublishedWorldLookup.ForgetItem(_itemId ?? answer.Data.Version?.SourceItemId);
            SetStatus(said(answer.Data), DashTheme.Positive);
            Changed?.Invoke();
        });
    }

    // the authority session running from this save, null if none
    private World? FollowsHere(PublishedWorldInfo info)
        => _world != null && !_world.IsDestroyed && _world.IsAuthority && (_world.SavedItemId == (_itemId ?? info.Version?.SourceItemId) || _world.PublishedWorldId == info.Id) ? _world : null;

    private void PrimaryPressed()
    {
        var draft = Draft();
        if (_info == null)
        {
            if (_itemId == null)
                return;
            if (InventorySync.Find(_itemId) is { } row && row.State != InventoryRowState.Synced)
            {
                SetStatus(StillSaving, DashTheme.Warning);
                return;
            }
            var world = _world;
            string item = _itemId;
            string visibility = _draftVisibility;
            Run(_ => PublishedWorlds.PublishSaveAsync(world, item, draft with { Visibility = visibility }), done => F(Published, done.Version?.Number ?? 1));
            return;
        }
        string id = _info.Id;
        bool moved = _draftVisibility != _info.Visibility;
        string wanted = _draftVisibility;
        Run(async client =>
        {
            var edited = await client.EditPublishedWorld(id, draft);
            return edited.Success && moved ? await client.SetPublishedWorldVisibility(id, wanted) : edited;
        }, _ => Saved.Resolve());
    }

    private void UpdatePressed()
    {
        if (_info == null)
            return;
        string id = _info.Id;
        string? item = _itemId;
        Run(client => client.UpdatePublishedWorld(id, item), done => done.Unchanged
            ? F(Unchanged, done.Version?.Number ?? 1)
            : F(Updated, done.Version?.Number ?? 1));
    }

    private void UnlistPressed()
    {
        if (_info == null)
            return;
        string id = _info.Id;
        Run(client => client.UnlistPublishedWorld(id), _ => DidUnlist.Resolve());
    }

    private void DeletePressed()
    {
        if (_info == null)
            return;
        var id = _info.Id;
        var name = _info.Name;
        ModalHost.Confirm(Root, DeleteTitle, DeleteMessage.WithArgs(name), Delete, () => CommitDelete(id, name));
    }

    private void CommitDelete(string id, string name)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        SetStatus(Working, DashTheme.TextDim);
        int ticket = _ticket;
        _owner.StartTask(async () =>
        {
            var gone = await client.DeletePublishedWorld(id);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (gone.Failed)
            {
                SetStatus(PublishedWorldWords.Problem(gone.Error, gone.Message), DashTheme.Warning);
                return;
            }
            PublishedWorldLookup.RememberGone(id, "removed");
            PublishedWorldLookup.ForgetItem(_itemId ?? _info?.Version?.SourceItemId);
            if (_world != null && string.IsNullOrEmpty(_world.PublishedWorldId))
                PublishedWorlds.Unfollow(_world);
            Changed?.Invoke();
            Closed?.Invoke(F(Deleted, name));
        });
    }

    private static string F(LocaleText text, params object[] args) => text.WithArgs(args).Resolve();

    private void SetStatus(LocaleText text, in color tint) => SetStatus(text.Resolve(), tint);

    private void SetStatus(string text, in color tint)
    {
        BrowserParts.SetText(_status, text);
        BrowserParts.SetColor(_status.Color, tint);
        _dirty();
    }

    private void ClearStatus() => BrowserParts.SetText(_status, string.Empty);
}
