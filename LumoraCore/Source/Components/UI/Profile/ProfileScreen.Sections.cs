// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class ProfileScreen
{
    private const float FaceBig = 96f;
    private const float BannerTall = 110f;
    private const float ChipTall = 28f;

    // PICTURE AND BANNER
    private QuickFace? _editFace;
    private Text? _pictureState;
    private SocialBanner? _editBanner;
    private Text? _bannerState;
    private Slot? _perk;

    // NAME
    private Slot? _colours;
    private readonly List<ProfileSwatch> _swatches = new();
    private Text? _coloursMissing;
    private Text? _effectHead;
    private Slot? _effectRow;
    private BigAction? _effectNone;
    private readonly List<BigAction> _effectButtons = new();
    private Text? _effectNote;

    // ABOUT
    private ProfileSegments? _modes;
    private TextInput? _statusField;
    private TextInput? _bioField;
    private Text? _bioReads;
    private TextInput? _pronounsField;
    private Slot? _languageRow;
    private readonly List<(Slot Slot, Text Word, string Code)> _languageChips = new();
    private Slot? _languageAdd;
    private Text? _languagesHint;
    private Text? _zoneText;

    // BADGES
    private Text? _lumoraHead;
    private Slot? _lumoraRows;
    private readonly List<ProfileBadgeRow> _lumoraBadges = new();
    private Text? _pickedCount;
    private Slot? _earnedRows;
    private readonly List<ProfileBadgeRow> _earnedBadges = new();
    private Text? _badgesNone;
    private Text? _badgesFull;

    // PRIVACY
    private ProfileSegments? _privacy;

    // SUPPORT
    private Text? _tierName;
    private Text? _giveColours;
    private Text? _givePictures;
    private Text? _giveBadge;
    private Text? _giveOwned;

    private void BuildPictures(Slot column)
    {
        Heading(column, "PictureHead", PeopleLocale.EditSectionPicture);
        var row = QuickCentre.Strip(column, "PictureRow", 18f);
        var face = QuickCentre.Box(row, "Face", FaceBig, FaceBig);
        _editFace = new QuickFace(_dashboard!, face, FaceBig, dot: false, behind: DashTheme.Panel);
        var buttons = QuickCentre.Lines(row, "Buttons", 8f);
        Button(buttons, "Choose", "inventory", PeopleLocale.ChooseFromInventory, ActionColour.Of(ActionColour.Inventory), BigAction.Look.Plain, () => OpenPicker(false), 230f);
        Button(buttons, "Remove", "trash", PeopleLocale.Remove, DashTheme.Negative, BigAction.Look.Plain, () => ClearPicture(false), 230f);
        _pictureState = QuickCentre.Word(buttons, "State", BodyFont, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left);

        Heading(column, "BannerHead", PeopleLocale.EditSectionBanner);
        var banner = QuickCentre.Box(column, "Banner", 0f, BannerTall);
        banner.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        _editBanner = new SocialBanner(_dashboard!, banner, DashTheme.RadiusCard);
        var bannerButtons = QuickCentre.Strip(column, "BannerButtons", 8f);
        Button(bannerButtons, "Choose", "inventory", PeopleLocale.ChooseFromInventory, ActionColour.Of(ActionColour.Inventory), BigAction.Look.Plain, () => OpenPicker(true));
        Button(bannerButtons, "Remove", "trash", PeopleLocale.Remove, DashTheme.Negative, BigAction.Look.Plain, () => ClearPicture(true));
        _bannerState = QuickCentre.Word(bannerButtons, "State", BodyFont, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left);

        var hint = Words(column, "Animated", DashTheme.FontLabel, DashTheme.TextMuted);
        LocaleTextRegistry.Bind(hint, ProfileLocale.AnimatedHint);

        // the one place a payment link shows, only after a save is refused for a moving picture, the same as before
        _perk = Card(column, "Perk", 14f, 10f);
        var perkWords = Words(_perk, "Words", DashTheme.FontSmall, DashTheme.Warning);
        LocaleTextRegistry.Bind(perkWords, PeopleLocale.AnimatedPerk);
        var perkRow = QuickCentre.Strip(_perk, "Row", 0f);
        Button(perkRow, "Patreon", "pop-out", PeopleLocale.SupportPatreon, DashTheme.Warning, BigAction.Look.Plain,
            () => Lumora.Core.Components.Utility.WebLink.AskToOpen(PatreonPage, PeopleLocale.PatreonReason.Resolve()));
        _perk.ActiveSelf.Value = false;
    }

    private void BuildName(Slot column)
    {
        Heading(column, "ColourHead", ProfileLocale.NameColour);
        _colours = QuickCentre.Box(column, "Colours", 0f, ProfileSwatch.Height + 24f);
        _colours.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        _colours.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_colours, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _coloursMissing = SettingsUI.Label(_colours, "Missing", BodyFont, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(16f, 0f), new float2(-16f, 0f));
        LocaleTextRegistry.Bind(_coloursMissing, ProfileLocale.NoColours);
        var note = Words(column, "Note", DashTheme.FontSmall, DashTheme.TextDim);
        LocaleTextRegistry.Bind(note, ProfileLocale.LookNote);

        _effectHead = Heading(column, "EffectHead", ProfileLocale.Effect);
        _effectRow = QuickCentre.Strip(column, "Effects", 8f);
        _effectNone = Button(_effectRow, "None", "close", ProfileLocale.EffectNone, DashTheme.TextDim, BigAction.Look.Plain, () => { _draft.Effect = string.Empty; Touched(); }, 150f);
        _effectNote = Words(column, "EffectNote", DashTheme.FontSmall, DashTheme.TextDim);
    }

    private void BuildAbout(Slot column)
    {
        Heading(column, "ModeHead", PeopleLocale.EditSectionStatus);
        _modes = new ProfileSegments(_dashboard!, column, "Mode",
            new[] { PeopleLocale.ModeOnline, PeopleLocale.ModeAway, PeopleLocale.ModeBusy, PeopleLocale.ModeInvisible },
            index => { _draft.Mode = ProfileDraft.Modes[index]; Touched(); });

        Heading(column, "StatusHead", PeopleLocale.EditStatusText);
        _statusField = Field(column, "Status", string.Empty, SocialLimits.StatusTextMax);
        LocaleTextRegistry.Bind(_statusField.Placeholder, PeopleLocale.StatusTextHint);
        _statusField.EditingChanged += (_, text) => { _draft.StatusText = text ?? string.Empty; Touched(); };

        Heading(column, "BioHead", PeopleLocale.EditSectionAbout);
        _bioField = Field(column, "Bio", string.Empty, SocialLimits.BioMax, 116f);
        LocaleTextRegistry.Bind(_bioField.Placeholder, PeopleLocale.BioHint);
        _bioField.Multiline.Value = true;
        if (_bioField.Slot.FindChild("Text", recursive: false)?.GetComponent<Text>() is { } typed)
        {
            typed.WordWrap.Value = true;
            typed.VerticalAlignment.Value = TextVerticalAlignment.Top;
            SettingsUI.SetOffsets(SettingsUI.Rect(typed.Slot), new float2(DashTextField.TextInset, 8f), new float2(-DashTextField.TextInset, -8f));
        }
        _bioField.EditingChanged += (_, text) => { _draft.Bio = text ?? string.Empty; Touched(); };
        var syntax = Words(column, "Syntax", DashTheme.FontLabel, DashTheme.TextMuted);
        syntax.RichText.Value = false;
        LocaleTextRegistry.Bind(syntax, PeopleLocale.BioMarkdown);
        Heading(column, "ReadsHead", PeopleLocale.Preview);
        var reads = Card(column, "Reads", 12f, 0f);
        _bioReads = Words(reads, "Words", DashTheme.FontBody, DashTheme.Text);
        _bioReads.RichText.Value = true;
        _bioReads.LineSpacing.Value = 1.15f;

        Heading(column, "PronounsHead", PeopleLocale.EditSectionPronouns);
        var pronounRow = QuickCentre.Strip(column, "PronounRow", 8f);
        pronounRow.GetComponent<HorizontalLayout>()!.StretchWidth.Value = false;
        var pronounBox = QuickCentre.Box(pronounRow, "Field", 220f, 36f);
        pronounBox.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        _pronounsField = DashTextField.Attach(pronounBox, BodyFont, DashTheme.FontBody, string.Empty, SocialLimits.PronounsMax);
        _pronounsField.SubmitOnBlur.Value = true;
        LocaleTextRegistry.Bind(_pronounsField.Placeholder, PeopleLocale.PronounsNone);
        _pronounsField.EditingChanged += (_, text) => { _draft.Pronouns = text ?? string.Empty; Touched(); };
        Button(pronounRow, "Pick", "more", PeopleLocale.PronounsPick, ActionColour.Of(ActionColour.Profile), BigAction.Look.Plain, PickPronouns);
        var pronounHint = Words(column, "PronounHint", DashTheme.FontLabel, DashTheme.TextMuted);
        LocaleTextRegistry.Bind(pronounHint, PeopleLocale.PronounsHint);

        Heading(column, "LanguagesHead", PeopleLocale.EditSectionLanguages);
        _languageRow = QuickCentre.Strip(column, "Languages", 6f);
        _languageAdd = LanguageChip(_languageRow, "Add", "+ " + PeopleLocale.AddLanguage.Resolve(), PickLanguage).Slot;
        // stays after the languages however many come in later
        _languageAdd.OrderOffset.Value = 1_000_000;
        _languagesHint = Words(column, "LanguagesHint", DashTheme.FontLabel, DashTheme.TextMuted);

        Heading(column, "ZoneHead", PeopleLocale.EditSectionZone);
        _zoneText = Words(column, "ZoneValue", DashTheme.FontBody, DashTheme.Text);
        var zoneRow = QuickCentre.Strip(column, "ZoneRow", 8f);
        Button(zoneRow, "Choose", "compass", PeopleLocale.ChooseZone, ActionColour.Of(ActionColour.Worlds), BigAction.Look.Plain, PickZone);
        Button(zoneRow, "Local", "desktop", PeopleLocale.ZoneLocal, ActionColour.Of(ActionColour.Desktop), BigAction.Look.Plain, UseLocalZone);
    }

    private (Slot Slot, Text Word) LanguageChip(Slot row, string name, string word, Action press)
    {
        var slot = QuickCentre.Box(row, name, BigAction.Letters(word) + 26f, ChipTall);
        slot.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(slot, BigPaint.Soft(DashTheme.Accent), BigPaint.SoftRim(DashTheme.Accent), ChipTall * 0.5f);
        var text = SettingsUI.FillLabel(slot, "Word", SemiboldFont, DashTheme.FontSmall, BigPaint.Mix(DashTheme.Text, DashTheme.Accent, 0.4f));
        text.HitTarget.Value = false;
        ListingStyle.SetText(text, word);
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = ChipTall * 0.5f;
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, BigPaint.Soft(DashTheme.Accent, hovered: true));
        button.HoverExited += _ => SettingsUI.SetFill(plate, BigPaint.Soft(DashTheme.Accent));
        return (slot, text);
    }

    private void BuildBadges(Slot column)
    {
        _lumoraHead = Heading(column, "LumoraHead", ProfileLocale.BadgesLumora);
        _lumoraRows = Rows(column, "Lumora");
        var yours = QuickCentre.Box(column, "YoursHead", 0f, 26f);
        yours.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        var yoursWord = SettingsUI.Label(yours, "Word", SemiboldFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, new float2(-90f, 0f));
        yoursWord.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        LocaleTextRegistry.Bind(yoursWord, ProfileLocale.BadgesYours);
        _pickedCount = SettingsUI.Label(yours, "Count", SemiboldFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right,
            new float2(1f, 0f), new float2(1f, 1f), new float2(-90f, 0f), float2.Zero);
        _pickedCount.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        _earnedRows = Rows(column, "Earned");
        _badgesNone = Words(column, "None", DashTheme.FontSmall, DashTheme.TextMuted);
        LocaleTextRegistry.Bind(_badgesNone, ProfileLocale.BadgesNone);
        _badgesFull = Words(column, "Full", DashTheme.FontLabel, DashTheme.TextMuted);
        LocaleTextRegistry.Bind(_badgesFull, ProfileLocale.BadgesFull);
    }

    private static Slot Rows(Slot column, string name)
    {
        var slot = column.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var stack = slot.AttachComponent<VerticalLayout>();
        stack.Spacing.Value = 6f;
        stack.StretchWidth.Value = true;
        stack.StretchHeight.Value = false;
        return slot;
    }

    private void BuildPrivacy(Slot column)
    {
        Heading(column, "WhereHead", PeopleLocale.EditSectionLocation);
        _privacy = new ProfileSegments(_dashboard!, column, "Where", new[] { PeopleLocale.PrivacyFriends, PeopleLocale.PrivacyNobody },
            index => { _draft.Privacy = ProfileDraft.Privacies[index]; Touched(); });
        var hint = Words(column, "Hint", DashTheme.FontSmall, DashTheme.TextDim);
        LocaleTextRegistry.Bind(hint, PeopleLocale.PrivacyHint);
    }

    private void BuildSupport(Slot column)
    {
        Heading(column, "TierHead", ProfileLocale.SupportTier);
        var card = Card(column, "Tier", 16f, 8f);
        _tierName = QuickCentre.Word(card, "Name", BoldFont, DashTheme.FontHeading, DashTheme.Text, TextHorizontalAlignment.Left);
        Heading(column, "GivesHead", ProfileLocale.SupportGives);
        var gives = Card(column, "Gives", 16f, 8f);
        _giveColours = Words(gives, "Colours", DashTheme.FontSmall, DashTheme.Text);
        _givePictures = Words(gives, "Pictures", DashTheme.FontSmall, DashTheme.Text);
        _giveBadge = Words(gives, "Badge", DashTheme.FontSmall, DashTheme.Text);
        _giveOwned = Words(gives, "Owned", DashTheme.FontSmall, DashTheme.Text);
    }

    // swatches sit on a grid as wide as the card allows, laid again when the page width moves
    private void LayColours()
    {
        if (_colours == null)
            return;
        const float pad = 14f, gap = 6f;
        float width = MathF.Max(ProfileSwatch.Width, _middleWidth - pad * 2f);
        int perRow = System.Math.Max(1, (int)MathF.Floor((width + gap) / (ProfileSwatch.Width + gap)));
        int shown = 0;
        foreach (var swatch in _swatches)
        {
            if (!swatch.Slot.ActiveSelf.Value)
                continue;
            int col = shown % perRow, row = shown / perRow;
            SettingsUI.Place(swatch.Slot, pad + col * (ProfileSwatch.Width + gap), pad + row * (ProfileSwatch.Height + gap), ProfileSwatch.Width, ProfileSwatch.Height);
            shown++;
        }
        int rows = System.Math.Max(1, (shown + perRow - 1) / perRow);
        float tall = shown == 0 ? 56f : pad * 2f + rows * ProfileSwatch.Height + (rows - 1) * gap;
        var size = _colours.GetComponent<LayoutElement>()!;
        size.MinHeight.Value = tall;
        size.PreferredHeight.Value = tall;
    }
}
