// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class BigHomePage : QuickPage
{
    private const float PadSide = 22f;
    private const float PadTop = 18f;
    private const float HelloHeight = 32f;
    private const float HelloGap = 12f;
    private const float PartGap = 16f;
    private const float HeadingHeight = 20f;
    private const float HeadingGap = 10f;
    private const float LeastText = 11.5f;
    // seconds between relayouts at most, the friends list changes by itself
    private const float LookAgain = 1f;

    internal const string Counts = "counts";
    internal const string Friends = "friends";
    internal const string Places = "places";

    private static readonly string[] First = { Counts, Friends, Places };

    private sealed class Part
    {
        public string Id = string.Empty;
        public LocaleText Name;
        public Slot Slot = null!;
        public Cover? Cover;
        public float Height;
        public float At;
        public float Goal;
        public bool Placed;
    }

    private readonly Dictionary<string, Part> _parts = new(StringComparer.Ordinal);
    private readonly List<string> _shown = new();
    private readonly List<string> _read = new();
    private Slot? _page;
    private Slot? _content;
    private RectTransform? _contentRect;
    private ScrollRect? _scroll;
    private DashScrollbar? _bar;
    private Text? _hello;
    private Slot? _restButtons;
    private Slot? _editButtons;
    private QuickButton? _startOver;
    private Text? _nothing;
    private bool _stale;
    private bool _moving;
    private bool? _signedIn;
    private float _laidWidth;
    private float _laidHeight;
    private float _width;
    private float _height;
    private float _look;

    public override LocaleText Title => QuickLocale.TabHome;

    internal string HelloShown => _hello?.Content.Value ?? string.Empty;
    internal IReadOnlyList<string> Shown => _shown;
    internal Slot? PartSlot(string id) => _parts.GetValueOrDefault(id)?.Slot;

    private static Lumora.Core.Social.ISocialService? Social => Engine.Current?.Social;

    protected override void Build(Slot root, Dashboard dash)
    {
        _page = SettingsUI.Fill(root, "Home");
        _page.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = _page.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _content = SettingsUI.Child(_page, "Content", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -400f), float2.Zero);
        _contentRect = SettingsUI.Rect(_content);
        if (Canvas.ScrollRenderOffset)
            _content.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _contentRect;
        _bar = DashScrollbar.OnRightEdge(root, 2f, 8f, 8f, 0.5f);
        _bar.Bind(_scroll, SettingsUI.Rect(_page), _contentRect);

        _hello = SettingsUI.Label(_content, "Hello", Bold(dash), 22f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(PadSide, -(PadTop + HelloHeight)), new float2(-(PadSide + 250f), -PadTop), shrinkToFit: true);
        _hello.HitTarget.Value = false;
        _hello.AutoSizeFloor.Value = LeastText;
        var buttons = SettingsUI.Child(_content, "Buttons", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(PadSide + 300f), -(PadTop + HelloHeight)), new float2(-PadSide, -PadTop));
        _restButtons = QuickCentre.Row(buttons, "Rest", 8f, MainAxisAlignment.End);
        QuickButton.InRow(dash, _restButtons, "Edit", "pencil", QuickLocale.Edit, QuickButton.Look.Plain, () => SetEditing(true));
        _editButtons = QuickCentre.Row(buttons, "Editing", 8f, MainAxisAlignment.End);
        _startOver = QuickButton.InRow(dash, _editButtons, "StartOver", "undo", QuickLocale.StartOver, QuickButton.Look.Quiet, StartOver);
        QuickButton.InRow(dash, _editButtons, "Done", "check", QuickLocale.Done, QuickButton.Look.Accent, () => SetEditing(false));
        _editButtons.ActiveSelf.Value = false;

        _nothing = SettingsUI.Label(_content, "Nothing", Regular(dash), 14f, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(PadSide, -180f), new float2(-PadSide, -120f), shrinkToFit: true);
        _nothing.HitTarget.Value = false;
        _nothing.AutoSizeFloor.Value = LeastText;
        LocaleTextRegistry.Bind(_nothing, BigHomeLocale.Nothing);

        BuildWelcome(dash, Make(WelcomeId, default).Slot);
        BuildCounts(dash, Make(Counts, BigHomeLocale.PartCounts).Slot);
        BuildFriends(dash, Make(Friends, BigHomeLocale.FriendsOnline).Slot);
        BuildPlaces(dash, Make(Places, BigHomeLocale.GoBackTo).Slot);
        QuickLayout.Changed += OnLayoutChanged;
    }

    public override void OnDestroy()
    {
        QuickLayout.Changed -= OnLayoutChanged;
        base.OnDestroy();
    }

    private void OnLayoutChanged()
    {
        _stale = true;
        if (!_startingOver)
            _kept = null;
    }

    private Part Make(string id, LocaleText name)
    {
        var slot = SettingsUI.Child(_content!, "Part " + id, new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var part = new Part { Id = id, Name = name, Slot = slot };
        slot.ActiveSelf.Value = false;
        _parts.Add(id, part);
        return part;
    }

    protected override void OnShown()
    {
        _look = 0f;
        Menu?.WorldFeed.Wake();
        Look();
        Lay(instant: true);
    }

    protected override void OnHidden() => SetEditing(false);

    internal override void Reselected()
    {
        SetEditing(false);
        if (_scroll != null)
            _scroll.AbsolutePosition = float2.Zero;
    }

    protected internal override bool Back() => BackInEditing();

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_content == null || World == null)
            return;
        if (_stale && _hand == null)
            Lay(instant: false);
        if (_moving)
            Step(World.Time.WallDelta);
    }

    protected override void Poll()
    {
        if (_content == null)
            return;
        _bar?.Refresh();
        _look -= PollInterval;
        if (_look <= 0f)
        {
            _look = LookAgain;
            Look();
        }
        else if (Menu?.WorldFeed is { } feed && feed.Version != _placesSeen)
        {
            ReadPlaces();
        }
        RefreshPictures();
        var size = SettingsUI.Rect(Slot).ArrangedRect;
        if (_hand == null && size.width > 1f && (MathF.Abs(size.width - _laidWidth) > 0.5f || MathF.Abs(size.height - _laidHeight) > 0.5f))
            Lay(instant: true);
    }

    private void Look()
    {
        var social = Social;
        bool signedIn = social?.SelfId != null;
        string name = Dash?.TopBar?.Account?.ProfileName ?? string.Empty;
        if (_hello != null)
            ListingStyle.SetText(_hello, (!signedIn ? BigHomeLocale.Welcome : name.Length > 0 ? BigHomeLocale.Hello(name) : BigHomeLocale.HelloThere).Resolve());
        ReadCounts(social);
        ReadFriends(social);
        ReadPlaces();
        if (_signedIn == signedIn)
            return;
        _signedIn = signedIn;
        if (!signedIn)
            SetEditing(false);
        PaintButtons();
        Lay(instant: true);
    }

    private void PaintButtons()
    {
        if (_restButtons == null || _editButtons == null)
            return;
        ListingStyle.SetActive(_restButtons, !Editing && _signedIn == true);
        ListingStyle.SetActive(_editButtons, Editing);
        _startOver?.SetAvailable(QuickLayout.HomeCustom);
    }

    private void Lay(bool instant)
    {
        if (_content == null || _contentRect == null)
            return;
        _stale = false;
        var size = SettingsUI.Rect(Slot).ArrangedRect;
        _laidWidth = size.width > 1f ? size.width : 1140f;
        _laidHeight = size.height > 1f ? size.height : 546f;
        _width = _laidWidth - PadSide * 2f;
        ReadShown();
        foreach (var part in _parts.Values)
        {
            bool on = _shown.Contains(part.Id);
            if (part.Slot.ActiveSelf.Value != on)
            {
                part.Placed = false;
                ListingStyle.SetActive(part.Slot, on);
            }
        }
        LayInside();
        float top = PadTop + HelloHeight + HelloGap;
        top = LayParts(top);
        ListingStyle.SetActive(_nothing!.Slot, !Editing && _shown.Count == 0);
        top = LayEditing(top);
        _height = MathF.Max(_laidHeight, top + (Editing ? 8f : 14f));
        SettingsUI.SetOffsets(_contentRect, new float2(0f, -_height), float2.Zero);
        _scroll!.SetContentExtent(_height);
        if (instant)
            Settle();
        else
            _moving = true;
    }

    private void ReadShown()
    {
        _shown.Clear();
        if (_signedIn != true)
        {
            _shown.Add(WelcomeId);
            _shown.Add(Places);
            return;
        }
        QuickLayout.ReadHome(_read, First);
        foreach (var id in _read)
        {
            if (Array.IndexOf(First, id) >= 0 && !_shown.Contains(id))
                _shown.Add(id);
        }
    }

    private float LayParts(float top)
    {
        int at = 0;
        foreach (var id in _shown)
        {
            var part = _parts[id];
            if (ReferenceEquals(part, _hand))
                continue;
            if (_hand != null && at == _over)
                top = LayLanding(top);
            Aim(part, top);
            top += part.Height + PartGap;
            at++;
        }
        if (_hand != null && at <= _over)
            top = LayLanding(top);
        return top - (at > 0 || _hand != null ? PartGap : 0f);
    }

    private void Aim(Part part, float top)
    {
        part.Goal = top;
        if (part.Placed)
            return;
        part.Placed = true;
        part.At = top;
        Place(part);
    }

    private static void Place(Part part)
        => SettingsUI.SetOffsets(SettingsUI.Rect(part.Slot), new float2(PadSide, -(part.At + part.Height)), new float2(-PadSide, -part.At));

    private void Step(float delta)
    {
        float share = 1f - MathF.Exp(-18f * MathF.Min(delta, 0.1f));
        bool moving = false;
        foreach (var part in _parts.Values)
        {
            if (ReferenceEquals(part, _hand) || !part.Slot.ActiveSelf.Value)
                continue;
            float left = part.Goal - part.At;
            bool there = MathF.Abs(left) < 0.4f;
            part.At = there ? part.Goal : part.At + left * share;
            moving |= !there;
            Place(part);
        }
        _moving = moving;
    }

    private void Settle()
    {
        _moving = false;
        foreach (var part in _parts.Values)
        {
            if (ReferenceEquals(part, _hand))
                continue;
            part.At = part.Goal;
            Place(part);
        }
    }
}
