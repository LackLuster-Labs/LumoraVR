// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// HOW OTHERS SEE YOU
// drawn off the draft every time it moves, so a press shows on the card and the nameplate before anything is saved
public sealed partial class ProfileScreen
{
    private const float Pad = 16f;
    private const float CardTop = 42f;
    private const float CardBanner = 82f;
    private const float CardFace = 72f;
    private const float CardLinesTop = 126f;
    private const float PlateBox = 136f;
    private const int CardBadges = 5;

    private Slot? _card;
    private SocialBanner? _cardBanner;
    private QuickFace? _cardFace;
    private Slot? _cardLines;
    private Text? _cardName;
    private Slot? _cardPronounChip;
    private Text? _cardPronouns;
    private RoundedPanel? _cardDot;
    private Text? _cardStatus;
    private Slot? _cardStatusRow;
    private Text? _cardBadgesHead;
    private readonly List<(Slot Slot, RoundedPanel Mark, Image Glyph, Text Word)> _cardBadges = new();
    private Text? _cardBio;
    private bool _bioRoom = true;
    private bool _bioWanted;
    private Text? _plateHead;
    private Slot? _plateBox;

    internal color PlateInk => _plateLook.NameInk;
    internal string PlateEffect => _plateLook.Effect ?? string.Empty;
    internal string CardNameShown => _cardName?.Content.Value ?? string.Empty;
    internal color CardNameInk => _cardName?.Color.Value ?? color.White;
    internal int CardBadgesShown => _cardBadges.FindAll(b => b.Slot.ActiveSelf.Value).Count;

    private void BuildPreview(Slot content)
    {
        var dash = _dashboard!;
        _previewRule = SettingsUI.Child(content, "PreviewRule", new float2(1f, 0f), new float2(1f, 1f), new float2(-PreviewWide - 1f, 0f), new float2(-PreviewWide, 0f));
        _previewRule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        _previewHost = SettingsUI.Child(content, "Preview", new float2(1f, 0f), new float2(1f, 1f), new float2(-PreviewWide, 0f), float2.Zero);
        _previewHost.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_previewHost, BigPaint.Mix(DashTheme.Panel, DashTheme.Field, 0.35f), color.Transparent, 0f);

        var head = SettingsUI.Label(_previewHost, "Head", SemiboldFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(CardTop - 6f)), new float2(-Pad, -14f));
        LocaleTextRegistry.Bind(head, ProfileLocale.PreviewCard);

        _card = SettingsUI.Child(_previewHost, "Card", new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(CardTop + 300f)), new float2(-Pad, -CardTop));
        _card.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_card, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var banner = SettingsUI.Child(_card, "Banner", new float2(0f, 1f), new float2(1f, 1f), new float2(1f, -(CardBanner + 1f)), new float2(-1f, -1f));
        _cardBanner = new SocialBanner(dash, banner, DashTheme.RadiusCard - 1f);
        var faceBox = SettingsUI.Child(_card, "Face", new float2(0f, 1f), new float2(0f, 1f), new float2(14f, -(46f + CardFace)), new float2(14f + CardFace, -46f));
        faceBox.AttachComponent<DrawBatchRoot>();
        var rim = SettingsUI.Fill(faceBox, "Rim", -4f, -4f, -4f, -4f).AttachComponent<RawImage>();
        rim.CornerRadius.Value = CardFace * 0.5f + 4f;
        rim.Tint.Value = BigPaint.Card;
        rim.HitTarget.Value = false;
        _cardFace = new QuickFace(dash, faceBox, CardFace, dot: false, behind: BigPaint.Card);

        _cardLines = SettingsUI.Child(_card, "Lines", new float2(0f, 1f), new float2(1f, 1f), new float2(14f, -400f), new float2(-14f, -CardLinesTop));
        var stack = _cardLines.AttachComponent<VerticalLayout>();
        stack.Spacing.Value = 5f;
        stack.StretchWidth.Value = true;
        stack.StretchHeight.Value = false;

        var nameRow = QuickCentre.Strip(_cardLines, "NameRow", 8f);
        _cardName = QuickCentre.Word(nameRow, "Name", BoldFont, 20f, DashTheme.Text, TextHorizontalAlignment.Left);
        _cardPronounChip = QuickCentre.Box(nameRow, "Pronouns", 60f, 20f);
        SettingsUI.Panel(_cardPronounChip, BigPaint.Soft(DashTheme.TextDim), BigPaint.SoftRim(DashTheme.TextDim), 10f);
        _cardPronouns = SettingsUI.FillLabel(_cardPronounChip, "Word", SemiboldFont, DashTheme.FontLabel, DashTheme.Text, shrinkToFit: true);

        _cardStatusRow = Line(_cardLines, "Status", 7f);
        var dot = QuickCentre.Box(_cardStatusRow, "Dot", 8f, 8f);
        _cardDot = SettingsUI.Panel(dot, DashTheme.Positive, color.Transparent, 4f);
        _cardStatus = Rest(QuickCentre.Word(_cardStatusRow, "Words", BodyFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left), 8f + 7f);

        _cardBadgesHead = QuickCentre.Word(_cardLines, "BadgesHead", SemiboldFont, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left);
        LocaleTextRegistry.Bind(_cardBadgesHead, PeopleLocale.SectionBadges);
        for (int i = 0; i < CardBadges; i++)
        {
            var row = Line(_cardLines, "Badge" + i, 8f);
            var markBox = QuickCentre.Box(row, "Mark", 22f, 22f);
            var mark = SettingsUI.Panel(markBox, DashTheme.Field, color.Transparent, 6f);
            var glyphSlot = SettingsUI.Fill(markBox, "Glyph", 5f, 5f, 5f, 5f);
            var glyph = glyphSlot.AttachComponent<Image>();
            glyph.PreserveAspect.Value = true;
            glyph.HitTarget.Value = false;
            glyph.Texture.Target = dash.IconProvider("star");
            var word = Rest(QuickCentre.Word(row, "Word", BodyFont, 12.5f, DashTheme.Text, TextHorizontalAlignment.Left), 22f + 8f);
            _cardBadges.Add((row, mark, glyph, word));
        }
        _cardBio = Words(_cardLines, "Bio", DashTheme.FontSmall, DashTheme.Text);
        _cardBio.RichText.Value = true;
        _cardBio.LineSpacing.Value = 1.15f;
        _cardBio.Slot.AttachComponent<LayoutElement>();

        _plateHead = SettingsUI.Label(_previewHost, "PlateHead", SemiboldFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        LocaleTextRegistry.Bind(_plateHead, ProfileLocale.PreviewHead);
        _plateBox = SettingsUI.Child(_previewHost, "PlateBox", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _plateBox.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_plateBox, BigPaint.Mix(DashTheme.Panel, DashTheme.SurfaceHover, 0.7f), BigPaint.CardRim, DashTheme.RadiusCard);
        // the clip on its own slot, a mask that hides its shape hides the box's own panel with it
        var clip = SettingsUI.Fill(_plateBox, "Clip", 1f, 1f, 1f, 1f);
        clip.AttachComponent<Mask>().ShowShape.Value = false;
        var figure = SettingsUI.Child(clip, "Figure", new float2(0.5f, 0f), new float2(0.5f, 0f), new float2(-40f, 0f), new float2(40f, 60f));
        var headShape = SettingsUI.Child(figure, "Head", new float2(0.5f, 1f), new float2(0.5f, 1f), new float2(-13f, -26f), new float2(13f, 0f));
        SettingsUI.Panel(headShape, FigureInk, color.Transparent, 13f);
        var shoulders = SettingsUI.Child(figure, "Shoulders", float2.Zero, new float2(1f, 0f), new float2(8f, -30f), new float2(-8f, 28f));
        SettingsUI.Panel(shoulders, FigureInk, color.Transparent, 30f);
        BuildPlateImage(clip);
    }

    private static readonly color FigureInk = new color(0.235f, 0.227f, 0.345f, 1f).ToLinear();

    private static Slot Line(Slot column, string name, float spacing) => QuickCentre.Strip(column, name, spacing);

    // the card's inner width less what sits in front, the column is fixed so the words get a fixed width and cut
    // themselves short
    private static Text Rest(Text word, float before)
    {
        var size = word.Slot.AttachComponent<LayoutElement>();
        size.MinWidth.Value = size.PreferredWidth.Value = PreviewWide - Pad * 2f - 28f - before;
        size.FlexibleWidth.Value = 0f;
        size.MinHeight.Value = size.PreferredHeight.Value = word.Size.Value * 1.4f;
        return word;
    }

    private void PaintPreview()
    {
        if (_card == null || _saved == null)
        {
            if (_previewHost != null)
                ListingStyle.SetActive(_card!, false);
            return;
        }
        ListingStyle.SetActive(_card, true);
        bool moving = _saved.AnimatedPictures;
        string? hex = ColourOfDraft();
        var ink = PeopleFormat.NameColor(hex);
        _cardBanner!.Bind(_draft.Banner, ink, moving);
        _cardFace!.Bind(_saved.Id, _saved.Username, _draft.Avatar, moving, null);
        ListingStyle.SetText(_cardName!, _saved.Username);
        ListingStyle.SetTextColor(_cardName!, ink);

        string pronouns = Lumora.Core.Social.ProfilePronouns.Normalize(_draft.Pronouns) ?? _draft.Pronouns.Trim();
        ListingStyle.SetActive(_cardPronounChip!, pronouns.Length > 0);
        if (pronouns.Length > 0)
        {
            ListingStyle.SetText(_cardPronouns!, pronouns);
            var size = _cardPronounChip!.GetComponent<LayoutElement>()!;
            size.MinWidth.Value = size.PreferredWidth.Value = BigAction.Letters(pronouns) * DashTheme.FontLabel / DashTheme.FontSmall + 18f;
        }

        string said = _draft.StatusText.Trim();
        ListingStyle.SetActive(_cardStatusRow!, said.Length > 0);
        ListingStyle.SetText(_cardStatus!, said);
        SettingsUI.SetFill(_cardDot!, PeopleFormat.StatusColor(_draft.Mode));

        var badges = new List<ProfileBadgeInfo>();
        foreach (var badge in _saved.ShownBadges)
        {
            if (badge.IsLumora)
                badges.Add(badge);
        }
        var picks = _draft.Shown ?? ProfileDraft.ShownOf(_saved);
        foreach (var key in picks)
        {
            if (_saved.EarnedBadges?.Find(b => b.Key == key) is { } earned)
                badges.Add(earned);
        }
        ListingStyle.SetActive(_cardBadgesHead!.Slot, badges.Count > 0);
        for (int i = 0; i < _cardBadges.Count; i++)
        {
            var (slot, mark, glyph, word) = _cardBadges[i];
            bool used = i < badges.Count;
            ListingStyle.SetActive(slot, used);
            if (!used)
                continue;
            var tint = ProfileBadgeLook.Tint(badges[i]);
            SettingsUI.SetPaint(mark, BigPaint.Soft(tint), BigPaint.SoftRim(tint));
            glyph.Texture.Target = _dashboard!.IconProvider(ProfileBadgeLook.Icon(badges[i]));
            SettingsUI.SetTint(glyph, tint);
            ListingStyle.SetText(word, ProfileBadgeLook.Name(badges[i]));
        }

        var render = string.IsNullOrWhiteSpace(_draft.Bio) ? BioRender.Empty : BioMarkdown.Render(_draft.Bio, PeopleFormat.BioInks);
        bool any = !string.IsNullOrWhiteSpace(render.Plain);
        _bioWanted = any;
        ListingStyle.SetActive(_cardBio!.Slot, any && _bioRoom);
        ListingStyle.SetText(_cardBio, any ? render.Rich : string.Empty);
        // three lines at most, a long bio is for the profile itself
        int bioLines = System.Math.Min(3, BigAction.LinesFor(render.Plain, DashTheme.FontSmall, PreviewWide - Pad * 2f - 28f));
        var bioSize = _cardBio.Slot.GetComponent<LayoutElement>()!;
        bioSize.MinHeight.Value = bioSize.PreferredHeight.Value = bioLines * DashTheme.FontSmall * 1.35f + 2f;

        ShowPlate(DraftLook(hex));
    }

    // the card's height follows its lines, the nameplate box sits under it
    private void LayPreview()
    {
        if (_card == null || _cardLines == null || _plateBox == null || _plateHead == null || !_card.ActiveSelf.Value)
            return;
        // a short page drops the bio from the card before the plate box gets cut
        float room = SettingsUI.Rect(_previewHost!).ArrangedRect.height;
        float lines = HeightOf(_cardLines) - 12f;
        if (_cardBio != null && room > 1f)
        {
            float bio = _cardBio.Slot.GetComponent<LayoutElement>()!.PreferredHeight.Value + 5f;
            float without = lines - (_cardBio.Slot.ActiveSelf.Value ? bio : 0f);
            bool fits = CardTop + CardLinesTop + without + bio + 12f + 42f + PlateBox + 12f <= room;
            if (fits != _bioRoom)
            {
                _bioRoom = fits;
                ListingStyle.SetActive(_cardBio.Slot, _bioWanted && fits);
                return;
            }
        }
        float cardTall = CardLinesTop + MathF.Max(lines, 20f) + 12f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_card), new float2(Pad, -(CardTop + cardTall)), new float2(-Pad, -CardTop));
        SettingsUI.SetOffsets(SettingsUI.Rect(_cardLines), new float2(14f, -(CardLinesTop + MathF.Max(lines, 20f))), new float2(-14f, -CardLinesTop));
        float headTop = CardTop + cardTall + 16f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_plateHead.Slot), new float2(Pad, -(headTop + 20f)), new float2(-Pad, -headTop));
        float boxTop = headTop + 26f;
        float box = room > 1f ? System.Math.Clamp(room - boxTop - 12f, 90f, PlateBox) : PlateBox;
        SettingsUI.SetOffsets(SettingsUI.Rect(_plateBox), new float2(Pad, -(boxTop + box)), new float2(-Pad, -boxTop));
    }
}
