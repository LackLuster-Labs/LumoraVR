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
    private static readonly color TextPrimary = DashTheme.Text;
    private static readonly color TextDim = DashTheme.TextDim;

    // Exit and Save only shows while the home has unsaved changes
    // checked once a second while the screen is up, the check hashes the whole home
    private const double SaveCheckSeconds = 1.0;
    private static readonly LocaleText Message = "Exit.Message".AsLocale("Save your home, or exit and discard its changes.");
    private static readonly LocaleText NothingToSave = "Exit.NothingToSave".AsLocale("Your home has nothing new to save.");

    private Dashboard? _dashboard;
    private RectTransform? _cardRect;
    private Text? _titleText;
    private Text? _messageText;
    private Slot? _buttonsSlot;
    private Answer? _save;
    private bool _saveOffered = true;
    private double _nextSaveCheck = double.NegativeInfinity;
    private bool _exiting;

    private sealed class Answer
    {
        public RoundedButton Button = null!;
        public RoundedPanel Plate = null!;
        public Text Word = null!;
        public color Hue;
        public bool Main;
        public bool Offered = true;
        public bool Hovered;
    }

    // ask card is 14 + 30 + 10 + 26 + 10 + 46 + 10 + 18 + 12, the supporters card under it 214 with the clouds three
    // looser lines. side by side when the dash is too low for both
    private const float AskTall = 176f;
    private const float ThanksTall = 214f;
    private const float PairGap = 12f;
    private const float Margin = 16f;
    private const float MaxWidth = 600f;
    private const float BesideWidth = 860f;
    private const float BesideLeast = 700f;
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
        cardRect.OffsetMin.Value = new float2(-MaxWidth * 0.5f, -AskTall * 0.5f);
        cardRect.OffsetMax.Value = new float2(MaxWidth * 0.5f, AskTall * 0.5f);

        var col = card.AttachComponent<VerticalLayout>();
        col.Spacing.Value = 10f;
        col.PaddingLeft.Value = 20f;
        col.PaddingRight.Value = 20f;
        col.PaddingTop.Value = 14f;
        col.PaddingBottom.Value = 12f;
        col.StretchWidth.Value = true;
        col.StretchHeight.Value = false;

        _titleText = AddLabel(card, "Title", "Exit.Title".AsLocale("Exit Lumora"), 22f, TextPrimary, 30f).Shrinks();
        _titleText.Font.Target = _dashboard?.FontBold.Target ?? _dashboard?.Font.Target!;
        _messageText = AddLabel(card, "Message", Message, 14f, TextDim, 26f).Shrinks();

        _buttonsSlot = card.AddSlot("Buttons");
        _buttonsSlot.AttachComponent<RectTransform>();
        SetFixedHeight(_buttonsSlot, 46f);
        var row = _buttonsSlot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 10f;
        row.StretchWidth.Value = true;
        row.StretchHeight.Value = true;

        _save = AddAnswer(_buttonsSlot, "Save", "Exit.Save".AsLocale("Exit and Save"), DashTheme.Accent, true, OnExitAndSave);
        AddAnswer(_buttonsSlot, "Discard", "Exit.Discard".AsLocale("Exit and Discard"), DashTheme.Negative, false, OnExitAndDiscard);

        AddLabel(card, "Hint", "Exit.Hint".AsLocale("Settings are always kept. Close this window to cancel."), DashTheme.FontSmall, DashTheme.TextMuted, 18f).Shrinks();

        BuildSupporters(builder.Current);
        RequestSupporters();
    }

    internal float Tall => HasSupporters ? AskTall + PairGap + ThanksTall : AskTall;

    private bool HasSupporters => _supporters is { Count: > 0 };

    protected internal override bool AsDialog => true;

    protected internal override float2 DialogSize(in float2 room)
    {
        var stacked = new float2(MaxWidth + Margin * 2f, Tall + Margin * 2f);
        return !HasSupporters || stacked.y <= room.y || room.x < BesideLeast ? stacked
            : new float2(BesideWidth, ThanksTall + Margin * 2f);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_exiting && Slot.IsActive && World.Time.TotalTime >= _nextSaveCheck)
        {
            _nextSaveCheck = World.Time.TotalTime + SaveCheckSeconds;
            UpdateSaveOffer();
        }
        if (_supportersSlot is { IsDestroyed: false } panel && panel.ActiveSelf.Value)
            TickSpotlight();
        Lay();
    }

    private void Lay()
    {
        var host = RectTransform;
        if (_cardRect is not { IsDestroyed: false } ask || _supportersRect is not { IsDestroyed: false } thanks || host == null)
            return;
        var room = host.ArrangedRect;
        if (room.height <= 1f)
            return;
        bool stacked = HasSupporters && room.height >= Tall;
        bool beside = HasSupporters && !stacked && room.width >= BesideLeast;
        Helio.UI.Listing.ListingStyle.SetActive(thanks.Slot, stacked || beside);
        float width = System.MathF.Max(300f, System.MathF.Min(beside ? BesideWidth : MaxWidth, room.width - Margin * 2f));
        float half = width * 0.5f;
        if (beside)
        {
            float middle = PairGap * 0.5f;
            SettingsUI.SetOffsets(ask, new float2(-half, -AskTall * 0.5f), new float2(-middle, AskTall * 0.5f));
            SettingsUI.SetOffsets(thanks, new float2(middle, -ThanksTall * 0.5f), new float2(half, ThanksTall * 0.5f));
            return;
        }
        float top = (stacked ? Tall : AskTall) * 0.5f;
        SettingsUI.SetOffsets(ask, new float2(-half, top - AskTall), new float2(half, top));
        if (stacked)
            SettingsUI.SetOffsets(thanks, new float2(-half, -top), new float2(half, -top + ThanksTall));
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
        rect.OffsetMin.Value = new float2(-MaxWidth * 0.5f, -ThanksTall * 0.5f);
        rect.OffsetMax.Value = new float2(MaxWidth * 0.5f, ThanksTall * 0.5f);
        SettingsUI.Panel(panel, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

        var col = panel.AttachComponent<VerticalLayout>();
        col.Spacing.Value = 10f;
        col.PaddingLeft.Value = 20f;
        col.PaddingRight.Value = 20f;
        col.PaddingTop.Value = 20f;
        col.PaddingBottom.Value = 20f;
        col.StretchWidth.Value = true;
        col.StretchHeight.Value = false;

        AddLabel(panel, "Heading", SupportersHeading, DashTheme.FontSmall, DashTheme.TextMuted, 18f);

        var spot = panel.AddSlot("Spotlight");
        spot.AttachComponent<RectTransform>();
        SetFixedHeight(spot, 48f);
        var row = spot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 12f;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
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

        row.CrossAlignment.Value = LayoutAlignment.Center;
        var info = QuickCentre.Lines(spot, "Info", 2f);
        _spotName = QuickCentre.Word(info, "Name", _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target, DashTheme.FontBody, TextPrimary,
            TextHorizontalAlignment.Left);
        _spotTier = QuickCentre.Word(info, "Tier", _dashboard?.Font.Target, DashTheme.FontSmall, TextDim, TextHorizontalAlignment.Left);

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
        Lay();
        bool shown = HasSupporters;
        if (!shown)
            Helio.UI.Listing.ListingStyle.SetActive(panel, false);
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
        else if (_cloudText?.RectTransform is { } cloudRect && cloudRect.ArrangedRect.width > 1f
            && MathF.Abs(cloudRect.ArrangedRect.width - _cloudWidth) > 1f)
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
        if (_cloudText?.RectTransform is { } rect && rect.ArrangedRect.width > 1f)
            return rect.ArrangedRect.width;
        float screen = RectTransform?.ArrangedRect.width ?? 0f;
        return (screen > 1f ? MathF.Max(300f, MathF.Min(MaxWidth, screen - Margin * 2f)) : MaxWidth) - 40f;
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
        if (_save is not { Button.IsDestroyed: false } save)
            return;
        var home = Lumora.Core.Engine.Current?.WorldManager?.GetWorldByName("LocalHome");
        bool offer = home != null && !home.IsDestroyed && home.HasUnsavedChanges();
        if (offer == _saveOffered)
            return;
        _saveOffered = offer;
        save.Offered = offer;
        Helio.UI.Listing.ListingStyle.SetInteractable(save.Button, offer);
        Paint(save);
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
    private Answer AddAnswer(Slot parent, string name, LocaleText label, in color hue, bool main, Action press)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        slot.AttachComponent<DrawBatchRoot>();
        var element = slot.AttachComponent<LayoutElement>();
        element.FlexibleWidth.Value = 1f;
        element.FlexibleHeight.Value = 1f;
        var answer = new Answer { Hue = hue, Main = main };
        answer.Plate = SettingsUI.Panel(slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl + 2f);
        answer.Button = slot.AttachComponent<RoundedButton>();
        answer.Button.CornerRadius.Value = DashTheme.RadiusControl + 2f;
        // both answers quit, so act on release and a press can still slide off to cancel
        answer.Button.ActOnRelease.Value = true;
        answer.Button.Clicked += (_, _) => press();
        answer.Button.HoverEntered += _ => { answer.Hovered = true; Paint(answer); };
        answer.Button.HoverExited += _ => { answer.Hovered = false; Paint(answer); };
        answer.Word = SettingsUI.Label(slot, "Label", _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target, DashTheme.FontBody, TextPrimary,
            TextHorizontalAlignment.Center, float2.Zero, float2.One, new float2(10f, 0f), new float2(-10f, 0f)).Shrinks();
        answer.Word.HitTarget.Value = false;
        LocaleTextRegistry.Bind(answer.Word, in label);
        Paint(answer);
        return answer;
    }

    private static void Paint(Answer answer)
    {
        if (answer.Plate.IsDestroyed)
            return;
        bool lit = answer.Hovered && answer.Offered;
        var fill = !answer.Offered ? BigPaint.Card : answer.Main ? BigPaint.Mix(DashTheme.Panel, answer.Hue, lit ? 0.5f : 0.36f) : BigPaint.Soft(answer.Hue, lit);
        var rim = !answer.Offered ? BigPaint.CardRim : answer.Main ? answer.Hue : BigPaint.SoftRim(answer.Hue, lit);
        SettingsUI.SetPaint(answer.Plate, fill, rim);
        Helio.UI.Listing.ListingStyle.SetTextColor(answer.Word, !answer.Offered ? DashTheme.TextMuted : answer.Main ? TextPrimary : DashTheme.NegativeHover);
    }

    private static void SetFixedHeight(Slot slot, float height)
    {
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
    }
}
