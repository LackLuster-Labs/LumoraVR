// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class ExitScreen : DashboardScreen
{
    private const float CornerRadius = DashTheme.RadiusCard;

    private static readonly color CardFill = DashTheme.Surface;
    private static readonly color CardBorder = DashTheme.Outline;
    private static readonly color SaveFill = DashTheme.Accent;
    private static readonly color DiscardFill = DashTheme.Negative;
    private static readonly color TextPrimary = DashTheme.Text;
    private static readonly color TextDim = DashTheme.TextDim;
    private static readonly color ExitRed = DashTheme.Negative;

    public override color NavLabelColor => ExitRed;

    // Exit and Save only shows while the home has unsaved changes
    // checked once a second while the screen is up, the check hashes the whole home
    private const double SaveCheckSeconds = 1.0;
    private static readonly color SaveOffFill = DashTheme.SurfaceHover;
    private static readonly LocaleText Message = "Exit.Message".AsLocale("Save your home, or exit and discard its changes.");
    private static readonly LocaleText NothingToSave = "Exit.NothingToSave".AsLocale("Your home has nothing new to save.");

    private Dashboard? _dashboard;
    private RectTransform? _cardRect;
    private Text? _titleText;
    private Text? _messageText;
    private Slot? _buttonsSlot;
    private Button? _saveButton;
    private bool _saveOffered = true;
    private double _nextSaveCheck = double.NegativeInfinity;
    private bool _exiting;

    // supporters panel sits under the card and the pair centres as one block, with no list the card keeps its normal spot
    // paired the card hugs its content, 28 + 46 + 18 + 30 + 18 + 60 + 18 + 22 + 28 = 268, no dead band over the panel
    private const float CardHalfHeight = 160f;
    // the panel is 214 with the cloud's three looser lines, the pair 268 + 14 + 214 = 496 centred
    private const float PairedCardBottom = -20f;
    private const float PairedCardTop = 248f;
    private const float PanelBottom = -248f;
    private const float PanelTop = -34f;
    private const float CloudHeight = 60f;
    // a little air between the cloud's lines so underscores clear the line below
    private const float CloudLineSpacing = 1.15f;
    private const double SpotlightSeconds = 6.0;
    private const int CloudCharBudget = 220;
    private const int CloudMaxNames = 30;
    private const int SeparatorChars = 3;
    // the dot rides on the name before it so a line never starts with one
    private const string CloudDot = "  ·";
    private const string CloudGap = "  ";
    private const string CloudBreak = "\n";
    // the dome's own sheet cap, an animated face the world already holds is the same picture
    private const int SpotlightPictureSize = 512;
    private static readonly LocaleText SupportersHeading = "Exit.Supporters.Heading".AsLocale("Thank you to our supporters");
    private static readonly LocaleText SupportersThanks = "Exit.Supporters.Thanks".AsLocale("Lumora is here because of them.");

    private Slot? _supportersSlot;
    private RectTransform? _supportersRect;
    private PeopleAvatar? _spotFace;
    private PeoplePictureCache? _spotPictures;
    private Text? _spotName;
    private Text? _spotTier;
    private Text? _cloudText;
    private Lumora.Core.Components.Assets.FontProvider? _boldFont;
    private string? _boldName;
    private int _fontGeneration = -1;
    private readonly List<(string Tint, string Text, bool Bold)> _cloudPieces = new();
    private string? _cloudMore;
    private string? _cloudMarkup;
    private float _cloudWidth;
    private Text? _thanksText;
    private IReadOnlyList<SupporterInfo>? _supporters;
    private readonly List<SupporterInfo> _spotPool = new();
    private readonly Random _roll = new();
    private int _spotIndex;
    private double _nextSpot = double.PositiveInfinity;
    private bool _fetchingSupporters;

    // screens build on first open, ask here so the list is usually in long before anyone opens exit
    public override void OnStart()
    {
        base.OnStart();
        _ = Supporters.GetAsync();
    }

    protected override void BuildContent(UIBuilder builder)
    {
        _dashboard = Dashboard.Of(Slot);

        var card = builder.Current.AddSlot("ExitCard");
        var cardRect = card.AttachComponent<RectTransform>();
        _cardRect = cardRect;
        cardRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        cardRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        cardRect.OffsetMin.Value = new float2(-300f, -160f);
        cardRect.OffsetMax.Value = new float2(300f, 160f);
        ApplyRoundedPanel(card, CardFill, CardBorder);
        var cardPanel = card.GetComponent<BorderedImage>();
        if (cardPanel != null)
            cardPanel.Borders.Value = new float4(DashTheme.RadiusPanel, DashTheme.RadiusPanel,
                DashTheme.RadiusPanel, DashTheme.RadiusPanel);

        var col = card.AttachComponent<VerticalLayout>();
        col.Spacing.Value = 18f;
        col.PaddingLeft.Value = 28f;
        col.PaddingRight.Value = 28f;
        col.PaddingTop.Value = 28f;
        col.PaddingBottom.Value = 28f;
        col.ForceExpandWidth.Value = true;
        col.ForceExpandHeight.Value = false;

        _titleText = AddLabel(card, "Title", "Exit.Title".AsLocale("Exit Lumora"), DashTheme.FontDisplay, TextPrimary, 46f);
        _titleText.Font.Target = _dashboard?.FontBold.Target ?? _dashboard?.Font.Target!;
        _messageText = AddLabel(card, "Message", Message, DashTheme.FontBody, TextDim, 30f);

        _buttonsSlot = card.AddSlot("Buttons");
        _buttonsSlot.AttachComponent<RectTransform>();
        SetFixedHeight(_buttonsSlot, 60f);
        var row = _buttonsSlot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 14f;
        row.ForceExpandWidth.Value = true;
        row.ForceExpandHeight.Value = true;

        _saveButton = AddButton(_buttonsSlot, "Save", "Exit.Save".AsLocale("Exit and Save"), SaveFill, OnExitAndSave);
        AddButton(_buttonsSlot, "Discard", "Exit.Discard".AsLocale("Exit and Discard"), DiscardFill, OnExitAndDiscard);

        AddLabel(card, "Hint", "Exit.Hint".AsLocale("Settings are always kept. Close this window to cancel."), DashTheme.FontSmall, DashTheme.TextMuted, 22f);

        BuildSupporters(builder.Current);
        RequestSupporters();
    }

    // card is 600 wide when there's room, shrinks to the window otherwise
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_exiting && Slot.IsActive && World.Time.TotalTime >= _nextSaveCheck)
        {
            _nextSaveCheck = World.Time.TotalTime + SaveCheckSeconds;
            UpdateSaveOffer();
        }
        bool paired = _supportersSlot is { IsDestroyed: false } panel && panel.ActiveSelf.Value;
        if (paired)
            TickSpotlight();
        var rect = _cardRect;
        var host = RectTransform;
        if (rect == null || rect.IsDestroyed || host == null)
            return;
        float half = System.MathF.Max(150f, System.MathF.Min(300f, host.LocalComputeRect.width * 0.5f - 16f));
        SettingsUI.SetOffsets(rect, new float2(-half, paired ? PairedCardBottom : -CardHalfHeight),
            new float2(half, paired ? PairedCardTop : CardHalfHeight));
        if (paired && _supportersRect is { IsDestroyed: false } panelRect)
            SettingsUI.SetOffsets(panelRect, new float2(-half, PanelBottom), new float2(half, PanelTop));
    }

    protected override void OnShow()
    {
        base.OnShow();
        _nextSaveCheck = double.NegativeInfinity;
        ShowSupporters(Supporters.Cached);
        RequestSupporters();
    }

    private void BuildSupporters(Slot parent)
    {
        var panel = parent.AddSlot("Supporters");
        var rect = panel.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-300f, PanelBottom);
        rect.OffsetMax.Value = new float2(300f, PanelTop);
        ApplyRoundedPanel(panel, CardFill, CardBorder);
        if (panel.GetComponent<BorderedImage>() is { } fill)
            fill.Borders.Value = new float4(DashTheme.RadiusPanel, DashTheme.RadiusPanel, DashTheme.RadiusPanel, DashTheme.RadiusPanel);

        var col = panel.AttachComponent<VerticalLayout>();
        col.Spacing.Value = 10f;
        col.PaddingLeft.Value = 20f;
        col.PaddingRight.Value = 20f;
        col.PaddingTop.Value = 20f;
        col.PaddingBottom.Value = 20f;
        col.ForceExpandWidth.Value = true;
        col.ForceExpandHeight.Value = false;

        AddLabel(panel, "Heading", SupportersHeading, DashTheme.FontSmall, DashTheme.TextMuted, 18f);

        var spot = panel.AddSlot("Spotlight");
        spot.AttachComponent<RectTransform>();
        SetFixedHeight(spot, 48f);
        var row = spot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 12f;
        row.ForceExpandWidth.Value = false;
        row.ForceExpandHeight.Value = false;
        row.MainAlignment.Value = MainAxisAlignment.Center;

        var face = spot.AddSlot("Face");
        face.AttachComponent<RectTransform>();
        var faceSize = face.AttachComponent<LayoutElement>();
        faceSize.MinWidth.Value = 48f;
        faceSize.PreferredWidth.Value = 48f;
        faceSize.FlexibleWidth.Value = 0f;
        faceSize.MinHeight.Value = 48f;
        faceSize.PreferredHeight.Value = 48f;
        faceSize.FlexibleHeight.Value = 0f;
        _spotFace = PeopleAvatar.Build(face, _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target, 48f, 0f, 0f, 18f);
        _spotPictures = new PeoplePictureCache(face.AddSlot("Pictures"));

        var info = spot.AddSlot("Info");
        info.AttachComponent<RectTransform>();
        var lines = info.AttachComponent<VerticalLayout>();
        lines.Spacing.Value = 2f;
        lines.ForceExpandWidth.Value = true;
        lines.ForceExpandHeight.Value = false;
        _spotName = AddLabel(info, "Name", LocaleText.Empty, DashTheme.FontBody, TextPrimary, 22f);
        _spotName.Font.Target = _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target!;
        _spotTier = AddLabel(info, "Tier", LocaleText.Empty, DashTheme.FontSmall, TextDim, 18f);
        foreach (var line in new[] { _spotName, _spotTier })
        {
            line.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            line.WordWrap.Value = false;
        }

        _cloudText = AddLabel(panel, "Cloud", LocaleText.Empty, DashTheme.FontSmall, TextPrimary, CloudHeight);
        _cloudText.RichText.Value = true;
        _cloudText.WordWrap.Value = true;
        _cloudText.LineSpacing.Value = CloudLineSpacing;
        // reuse the loaded bold font slots because a new unreferenced provider never loads
        // the b tag only thickens the distance field rather than selecting a real bold face - xlinka
        if (_dashboard?.FontBold.Target is Lumora.Core.Components.Assets.FontProvider bold && bold.Slot?.Parent is { } fontHost)
        {
            _cloudText.Fonts.Target = fontHost.GetComponent<FontSetGroup>() ?? fontHost.AttachComponent<FontSetGroup>();
            _boldFont = bold;
            _boldName = bold.Slot.Name.Value;
        }
        _thanksText = AddLabel(panel, "Thanks", SupportersThanks, DashTheme.FontSmall, TextDim, 18f);

        panel.ActiveSelf.Value = false;
        _supportersSlot = panel;
        _supportersRect = rect;
    }

    private void RequestSupporters()
    {
        if (_fetchingSupporters)
            return;
        var task = Supporters.GetAsync();
        if (task.IsCompleted)
        {
            TakeSupporters(task.Result);
            return;
        }
        _fetchingSupporters = true;
        var world = World;
        task.ContinueWith(done => world.RunSynchronously(() =>
        {
            _fetchingSupporters = false;
            TakeSupporters(done.Result);
        }), TaskScheduler.Default);
    }

    private void TakeSupporters(IReadOnlyList<SupporterInfo> list)
    {
        if (IsDestroyed || ReferenceEquals(list, _supporters))
            return;
        ShowSupporters(list);
    }

    // every fill rolls a fresh spotlight and a fresh shuffle
    private void ShowSupporters(IReadOnlyList<SupporterInfo>? list)
    {
        var panel = _supportersSlot;
        if (panel == null || panel.IsDestroyed)
            return;
        _supporters = list;
        _spotPool.Clear();
        bool shown = list != null && list.Count > 0;
        if (panel.ActiveSelf.Value != shown)
            panel.ActiveSelf.Value = shown;
        if (shown)
        {
            // the list comes tier sorted so the first entry's tier is the top one there is
            string top = list![0].TierName ?? string.Empty;
            foreach (var entry in list)
            {
                if (string.Equals(entry.TierName ?? string.Empty, top, StringComparison.Ordinal))
                    _spotPool.Add(entry);
            }
            _spotIndex = _roll.Next(_spotPool.Count);
            _nextSpot = World.Time.TotalTime + SpotlightSeconds;
            ShowSpotlight();
            ShowCloud(list);
        }
        Slot.GetComponentInParents<Canvas>()?.MarkDirty();
    }

    private void TickSpotlight()
    {
        // line ends are measured on glyphs that land a few frames late, and a font named in a tag isnt watched by the
        // text at all, so the cloud lays out again as either face fills in, and again when its width settles
        int generation = (_cloudText?.Font.Asset?.CacheGeneration ?? 0) + (_boldFont?.Asset?.CacheGeneration ?? 0);
        if (_cloudPieces.Count > 0 && generation != _fontGeneration)
        {
            _fontGeneration = generation;
            RenderCloud();
        }
        else if (_cloudText?.RectTransform is { } cloudRect && cloudRect.LocalComputeRect.width > 1f
            && MathF.Abs(cloudRect.LocalComputeRect.width - _cloudWidth) > 1f)
        {
            RenderCloud();
        }
        bool changed = _spotPictures != null && _spotPictures.Settle();
        if (Slot.IsActive && _spotPool.Count > 1 && World.Time.TotalTime >= _nextSpot)
        {
            _nextSpot = World.Time.TotalTime + SpotlightSeconds;
            _spotIndex = (_spotIndex + 1) % _spotPool.Count;
            changed = true;
        }
        if (!changed)
            return;
        ShowSpotlight();
        Slot.GetComponentInParents<Canvas>()?.MarkDirty();
    }

    private void ShowSpotlight()
    {
        if (_spotPool.Count == 0 || _spotFace == null || _spotName == null || _spotTier == null)
            return;
        var who = _spotPool[_spotIndex % _spotPool.Count];
        var tint = PeopleFormat.ParseColor(who.TierColor, DashTheme.Text);
        // the cache takes the size cap from its first ask, so ask here before the face does
        _spotPictures?.Get(who.AvatarHash, SpotlightPictureSize);
        _spotFace.Bind(_spotPictures, who.AvatarHash, who.Username, tint, null, who.AnimatedPictures);
        _spotName.Color.Value = tint;
        LocaleTextRegistry.Bind(_spotName, IsSelf(who) ? YouText(who.Username) : LocaleText.Plain(who.Username));
        LocaleTextRegistry.Bind(_spotTier, LocaleText.Plain(who.TierName));
    }

    // you first and never cut, then everyone outside the spotlight a tier at a time, top tier first, shuffled within it
    // when they dont all fit every tier gets the same share so each colour still shows, and the rest are counted
    private void ShowCloud(IReadOnlyList<SupporterInfo> list)
    {
        if (_cloudText == null || _thanksText == null)
            return;
        SupporterInfo? self = null;
        var tiers = new List<List<SupporterInfo>>();
        var tierAt = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in list)
        {
            if (IsSelf(entry))
            {
                self ??= entry;
                continue;
            }
            if (_spotPool.Contains(entry))
                continue;
            string tier = entry.TierName ?? string.Empty;
            if (!tierAt.TryGetValue(tier, out int at))
            {
                at = tiers.Count;
                tierAt[tier] = at;
                tiers.Add(new List<SupporterInfo>());
            }
            tiers[at].Add(entry);
        }
        foreach (var members in tiers)
        {
            for (int i = members.Count - 1; i > 0; i--)
            {
                int j = _roll.Next(i + 1);
                (members[i], members[j]) = (members[j], members[i]);
            }
        }

        // a name from each tier a round, top tier first, till nothing more fits, so every tier gets the same share
        int selfChars = self != null ? YouText(self.Username).Resolve().Length : 0;
        var take = new int[tiers.Count];
        bool grew = true;
        while (grew)
        {
            grew = false;
            for (int t = 0; t < tiers.Count; t++)
            {
                if (take[t] >= tiers[t].Count)
                    continue;
                take[t]++;
                if (Fits(tiers, take, self != null, selfChars))
                    grew = true;
                else
                    take[t]--;
            }
        }

        var shown = new List<SupporterInfo>();
        int left = 0;
        for (int t = 0; t < tiers.Count; t++)
        {
            for (int i = 0; i < tiers[t].Count; i++)
            {
                if (i < take[t])
                    shown.Add(tiers[t][i]);
                else
                    left++;
            }
        }
        // one name left that is no longer than the line counting it just goes in
        string more = "Exit.Supporters.More".AsLocale("and {0} more", left).Resolve();
        if (left == 1)
        {
            for (int t = 0; t < tiers.Count; t++)
            {
                if (take[t] < tiers[t].Count && (tiers[t][take[t]].Username ?? string.Empty).Length <= more.Length)
                {
                    shown.Insert(Placed(tiers, take, t), tiers[t][take[t]]);
                    left = 0;
                }
            }
        }

        _cloudPieces.Clear();
        if (self != null)
            _cloudPieces.Add((TierHex(self), YouText(self.Username).Resolve(), _boldName != null));
        foreach (var entry in shown)
            _cloudPieces.Add((TierHex(entry), entry.Username ?? string.Empty, false));
        _cloudMore = left > 0 ? more : null;
        _cloudMarkup = null;
        RenderCloud();

        LocaleTextRegistry.Bind(_thanksText, self != null
            ? "Exit.Supporters.ThanksYou".AsLocale("Lumora is here because of you, {0}. Thank you.", self.Username)
            : SupportersThanks);
    }

    // the dot rides on the name before it inside a no-break run, and where a run ends a line its dot is dropped and
    // the line break pinned, so no line ends or starts on a dot. the lines come from shaping the plain cloud with the
    // dash's own fonts at the cloud's width, the same shaper the text runs -xlinka
    private void RenderCloud()
    {
        if (_cloudText == null)
            return;
        float width = CloudWidth();
        _cloudWidth = width;
        var ends = LineEnds(width);
        string muted = Hex(DashTheme.TextMuted);
        var cloud = new StringBuilder();
        for (int i = 0; i < _cloudPieces.Count; i++)
        {
            var (tint, text, bold) = _cloudPieces[i];
            bool last = i == _cloudPieces.Count - 1;
            bool breaks = ends.Contains(i);
            if (!last)
                cloud.Append("<nobr>");
            if (bold)
                cloud.Append("<font=").Append(_boldName).Append('>');
            cloud.Append("<color=").Append(tint).Append('>').Append(PeopleFormat.EscapeRich(text)).Append("</color>");
            if (bold)
                cloud.Append("</font>");
            if (!last && !breaks)
                cloud.Append("<color=").Append(muted).Append('>').Append(CloudDot).Append("</color>");
            if (!last)
                cloud.Append("</nobr>").Append(breaks ? CloudBreak : CloudGap);
        }
        if (_cloudMore != null)
            cloud.Append("<color=").Append(muted).Append('>').Append(CloudGap).Append(PeopleFormat.EscapeRich(_cloudMore)).Append("</color>");
        string markup = cloud.ToString();
        if (markup == _cloudMarkup)
        {
            _cloudText.Refresh();
            return;
        }
        _cloudMarkup = markup;
        LocaleTextRegistry.Bind(_cloudText, LocaleText.Plain(markup));
    }

    private float CloudWidth()
    {
        if (_cloudText?.RectTransform is { } rect && rect.LocalComputeRect.width > 1f)
            return rect.LocalComputeRect.width;
        float screen = RectTransform?.LocalComputeRect.width ?? 0f;
        float half = screen > 1f ? MathF.Max(150f, MathF.Min(300f, screen * 0.5f - 16f)) : 300f;
        return half * 2f - 40f;
    }

    // which runs end a line, read off the shaped plain text by the source index of each line's last glyph
    private HashSet<int> LineEnds(float width)
    {
        var ends = new HashSet<int>();
        var font = _cloudText?.Font.Asset;
        int count = _cloudPieces.Count;
        if (font == null || !font.IsValid || width <= 1f || count < 2)
            return ends;
        var bold = _boldFont?.Asset is { IsValid: true } boldSet ? boldSet : null;
        var plain = new StringBuilder();
        var nobr = new List<bool>();
        var marks = new List<(int Index, Lumora.Core.Assets.FontSet? Font)>();
        var runEnd = new int[count];
        void Put(string text, bool glued)
        {
            plain.Append(text);
            for (int c = 0; c < text.Length; c++)
                nobr.Add(glued);
        }
        for (int i = 0; i < count; i++)
        {
            var (_, text, isBold) = _cloudPieces[i];
            bool last = i == count - 1;
            if (isBold && bold != null)
                marks.Add((plain.Length, bold));
            Put(text, !last);
            if (isBold && bold != null)
                marks.Add((plain.Length, null));
            if (!last)
                Put(CloudDot, true);
            runEnd[i] = plain.Length - 1;
            if (!last)
                Put(CloudGap, false);
        }
        if (_cloudMore != null)
        {
            Put(CloudGap, false);
            Put(_cloudMore, false);
        }
        string content = plain.ToString();
        var fontMarks = marks.Count > 0 ? marks : null;
        Lumora.Core.Assets.TextShaper.RequestGlyphs(font, content, DashTheme.FontSmall, fontMarks);
        var shaper = new Lumora.Core.Assets.TextShaper();
        shaper.Shape(font, content, DashTheme.FontSmall, wrap: true, maxWidth: width, nobr: nobr, fontMarks: fontMarks);
        var lines = shaper.Lines;
        for (int l = 0; l < lines.Count - 1; l++)
        {
            var glyphs = lines[l].Glyphs;
            if (glyphs.Count == 0)
                continue;
            int at = Array.IndexOf(runEnd, glyphs[^1].SourceIndex);
            if (at >= 0 && at < count - 1)
                ends.Add(at);
        }
        return ends;
    }

    // names plus a separator between each, against the character budget and the name cap
    private static bool Fits(List<List<SupporterInfo>> tiers, int[] take, bool hasSelf, int selfChars)
    {
        int chars = selfChars;
        int names = hasSelf ? 1 : 0;
        for (int t = 0; t < tiers.Count; t++)
        {
            for (int i = 0; i < take[t]; i++)
            {
                chars += (names > 0 ? SeparatorChars : 0) + (tiers[t][i].Username ?? string.Empty).Length;
                names++;
            }
        }
        return chars < CloudCharBudget && names <= CloudMaxNames;
    }

    // where tier t's shown names end in the running list
    private static int Placed(List<List<SupporterInfo>> tiers, int[] take, int t)
    {
        int at = 0;
        for (int k = 0; k <= t; k++)
            at += System.Math.Min(take[k], tiers[k].Count);
        return at;
    }

    private static LocaleText YouText(string name) => "Exit.Supporters.You".AsLocale("{0} (you)", name);

    private static bool IsSelf(SupporterInfo entry)
    {
        string? selfId = Lumora.Core.Engine.Current?.Social?.SelfId;
        return !string.IsNullOrEmpty(selfId) && string.Equals(entry.Id, selfId, StringComparison.Ordinal);
    }

    // rich text takes the hex as is, helio colours are already linear so write the linear value
    private static string TierHex(SupporterInfo entry) => Hex(PeopleFormat.ParseColor(entry.TierColor, DashTheme.Text));

    private static string Hex(in color value)
    {
        static int Byte(float channel) => (int)System.MathF.Round(System.Math.Clamp(channel, 0f, 1f) * 255f);
        return $"#{Byte(value.r):X2}{Byte(value.g):X2}{Byte(value.b):X2}";
    }

    private void UpdateSaveOffer()
    {
        var button = _saveButton;
        if (button == null || button.IsDestroyed)
            return;
        var home = Lumora.Core.Engine.Current?.WorldManager?.GetWorldByName("LocalHome");
        bool offer = home != null && !home.IsDestroyed && home.HasUnsavedChanges();
        if (offer == _saveOffered)
            return;
        _saveOffered = offer;
        button.Interactable.Value = offer;
        if (button.Slot.GetComponent<BorderedImage>() is { } fill)
            fill.Tint.Value = offer ? SaveFill : SaveOffFill;
        if (button.Slot.GetComponentInChildren<Text>() is { } label)
            label.Color.Value = offer ? WidgetScreen.OnFill(SaveFill) : DashTheme.TextMuted;
        if (_messageText != null)
            LocaleTextRegistry.Bind(_messageText, offer ? Message : NothingToSave);
        Slot.GetComponentInParents<Canvas>()?.MarkDirty();
    }

    private void OnExitAndSave()
    {
        if (_saveOffered)
            BeginExit(save: true);
    }

    private void OnExitAndDiscard() => BeginExit(save: false);

    // show the exiting state and let it render first, the save blocks and quit runs a few updates later
    private void BeginExit(bool save)
    {
        if (_exiting)
            return;
        _exiting = true;

        // rebound not assigned since the registry swaps the entry, so the wait message follows a language switch
        if (_titleText != null)
        {
            LocaleTextRegistry.Bind(_titleText, save
                ? "Exit.Saving".AsLocale("Saving and exiting…")
                : "Exit.Exiting".AsLocale("Exiting…"));
        }
        if (_messageText != null)
            LocaleTextRegistry.Bind(_messageText, "Exit.Wait".AsLocale("Please wait…"));
        if (_buttonsSlot != null)
            _buttonsSlot.ActiveSelf.Value = false;
        Slot.GetComponentInParents<Canvas>()?.MarkDirty();

        World.RunInUpdates(3, () =>
        {
            if (save)
            {
                var home = Lumora.Core.Engine.Current?.WorldManager?.GetWorldByName("LocalHome");
                if (home != null)
                    home.SaveToFile(Lumora.Core.Engine.LocalHomeSavePath);
            }
            Lumora.Core.Engine.Current?.RequestQuit();
        });
    }

    private Text AddLabel(Slot parent, string name, LocaleText content, float size, color textColor, float height)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        SetFixedHeight(slot, height);
        var text = slot.AttachComponent<Text>();
        text.Font.Target = _dashboard?.Font.Target!;
        text.Size.Value = size;
        text.Color.Value = textColor;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return LocaleTextRegistry.Bind(text, in content);
    }

    // fixed slot name, label translated separately, or the hierarchy changes with the UI language
    private Button AddButton(Slot parent, string name, LocaleText label, color fill, System.Action onClick)
    {
        var buttonSlot = parent.AddSlot(name);
        buttonSlot.AttachComponent<RectTransform>();
        var element = buttonSlot.AttachComponent<LayoutElement>();
        element.FlexibleWidth.Value = 1f;
        element.FlexibleHeight.Value = 1f;

        ApplyRoundedPanel(buttonSlot, fill, CardBorder);

        var button = buttonSlot.AttachComponent<Button>();
        // both buttons quit, sliding off before release is the last way out
        button.ActOnRelease.Value = true;
        button.Clicked += (_, _) => onClick();

        var labelSlot = buttonSlot.AddSlot("Label");
        var labelRect = labelSlot.AttachComponent<RectTransform>();
        labelRect.AnchorMin.Value = float2.Zero;
        labelRect.AnchorMax.Value = float2.One;
        labelRect.OffsetMin.Value = float2.Zero;
        labelRect.OffsetMax.Value = float2.Zero;
        var text = labelSlot.AttachComponent<Text>();
        text.Font.Target = _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target!;
        text.Size.Value = DashTheme.FontBody;
        text.Color.Value = WidgetScreen.OnFill(fill);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        LocaleTextRegistry.Bind(text, in label);
        return button;
    }

    private void ApplyRoundedPanel(Slot slot, color fill, color border)
    {
        var image = slot.AttachComponent<BorderedImage>();
        image.Tint.Value = fill;
        image.BorderTint.Value = border;
        image.BorderThickness.Value = DashTheme.OutlineWidth;
        var rounded = _dashboard?.RoundedSprite;
        if (rounded != null)
        {
            image.Texture.Target = rounded;
            image.NineSlice.Value = true;
            image.Borders.Value = new float4(CornerRadius, CornerRadius, CornerRadius, CornerRadius);
        }
    }

    private static void SetFixedHeight(Slot slot, float height)
    {
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
    }
}
