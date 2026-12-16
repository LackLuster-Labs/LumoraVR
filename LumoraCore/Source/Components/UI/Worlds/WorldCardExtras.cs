// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal sealed class WorldCardExtras
{
    private const float PillHeight = 19f;
    private const float PillInset = 6f;
    private const float PillGap = 4f;
    private const float ActHeight = 24f;
    private const int MostPills = 3;

    private static readonly LocaleText Featured = "Worlds.Published.Badge.Featured".AsLocale("Featured");
    private static readonly LocaleText Hidden = "Worlds.Published.Badge.Hidden".AsLocale("Hidden");
    private static LocaleText OneThere(string name) => "Worlds.Card.There".AsLocale("{0} is there", name);
    private static LocaleText ManyThere(string names) => "Worlds.Card.ThereMany".AsLocale("{0} are there", names);

    private readonly Dashboard _dash;
    private readonly Func<QuickWorldEntry, WorldCardAct?> _act;
    private readonly Slot _art;
    private readonly (Slot Slot, Text Word)[] _pills = new (Slot, Text)[MostPills];
    private readonly Text _mode;
    private readonly Slot _actSlot;
    private readonly RoundedPanel _actPlate;
    private readonly Image _actGlyph;
    private readonly Text _actWord;
    private readonly RoundedButton _actButton;
    private WorldCardAct? _now;
    private bool _hovered;
    private string _icon = string.Empty;

    public string ActWord => _actSlot.ActiveSelf.Value ? _actWord.Content.Value : string.Empty;
    public Slot ActSlot => _actSlot;
    public string ModeShown => _mode.Content.Value;

    public List<string> PillsShown
    {
        get
        {
            var words = new List<string>();
            foreach (var (slot, word) in _pills)
            {
                if (slot.ActiveSelf.Value)
                    words.Add(word.Content.Value);
            }
            return words;
        }
    }

    public WorldCardExtras(Dashboard dash, Slot card, Slot art, Func<QuickWorldEntry, WorldCardAct?> act)
    {
        _dash = dash;
        _art = art;
        _act = act;
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        for (int i = 0; i < MostPills; i++)
        {
            var slot = SettingsUI.Child(art, "Pill" + i, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
            SettingsUI.Panel(slot, DashTheme.Backdrop.WithAlpha(0.8f), color.Transparent, PillHeight * 0.5f);
            var word = SettingsUI.FillLabel(slot, "Text", semibold, 11.5f, DashTheme.Text);
            word.HitTarget.Value = false;
            slot.ActiveSelf.Value = false;
            _pills[i] = (slot, word);
        }
        _mode = SettingsUI.Label(card, "Mode", semibold, 11.5f, DashTheme.TextDim, TextHorizontalAlignment.Right,
            new float2(1f, 0f), new float2(1f, 0f), new float2(-90f, 8f), new float2(-10f, 24f));
        _mode.HitTarget.Value = false;

        _actSlot = SettingsUI.Child(art, "Act", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _actSlot.AttachComponent<DrawBatchRoot>();
        _actPlate = SettingsUI.Panel(_actSlot, DashTheme.Panel, BigPaint.CardRim, DashTheme.RadiusChip + 1f);
        _actGlyph = SettingsUI.Child(_actSlot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(8f, -6f), new float2(20f, 6f)).AttachComponent<Image>();
        _actGlyph.PreserveAspect.Value = true;
        _actGlyph.HitTarget.Value = false;
        _actWord = SettingsUI.Label(_actSlot, "Word", semibold, DashTheme.FontLabel, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(26f, 0f), new float2(-2f, 0f));
        _actWord.HitTarget.Value = false;
        _actButton = _actSlot.AttachComponent<RoundedButton>();
        _actButton.CornerRadius.Value = DashTheme.RadiusChip + 1f;
        _actButton.Clicked += (_, _) => _now?.Press();
        _actButton.HoverEntered += _ => { _hovered = true; PaintAct(); };
        _actButton.HoverExited += _ => { _hovered = false; PaintAct(); };
        _actSlot.ActiveSelf.Value = false;
    }

    // left = where the first pill may start, returns the width the mode took from the line under the name
    public float Bind(QuickWorldEntry entry, float left)
    {
        BindPills(entry, left);
        BindAct(entry);
        var mode = entry.Mode;
        ListingStyle.SetText(_mode, mode is { } known ? WorldsLocale.Mode(known).Resolve() : string.Empty);
        if (mode is not { } shown)
            return 0f;
        ListingStyle.SetTextColor(_mode, BigPaint.Mix(DashTheme.TextDim, DashTheme.ModeTint(shown), 0.55f));
        return BigAction.Letters(_mode.Content.Value) * 0.92f + 8f;
    }

    private void BindPills(QuickWorldEntry entry, float left)
    {
        var words = new List<string>(MostPills);
        if (entry.Record is { } own)
        {
            if (own.Moderation is "Hidden" or "TakenDown")
                words.Add(Hidden.Resolve());
            else if (own.OwnerSide && own.Visibility != WorldVisibility.Listed)
                words.Add((own.Visibility == WorldVisibility.Unlisted ? PublishPage.Unlisted : PublishPage.Private).Resolve());
        }
        bool told = words.Count > 0;
        // only the first MostPills get drawn, so what can stop you going there goes in first
        if (entry.Platform == WorldPlatforms.PcOnly || entry.Platform == WorldPlatforms.Standalone && OperatingSystem.IsAndroid())
            words.Add(WorldsLocale.DeviceWord(entry.Platform));
        if (entry.Labels.Count > 0)
            words.Add(WorldBrowsingWords.Label(entry.Labels[0]));
        if (!told && entry.Record?.Featured == true)
            words.Add(Featured.Resolve());
        string group = entry.Open != null ? GroupSessionTags.WorldShortTag(entry.Open) : entry.Sessions.Count > 0 ? entry.Sessions[0].GroupTag : string.Empty;
        if (group.Length > 0)
            words.Add(group);

        float width = SettingsUI.Rect(_art).ArrangedRect.width;
        // leaves room for the people count in the other corner
        float right = (width > 100f ? width : 190f) - PillInset - (entry.People > 0 ? 40f + 6.8f * (entry.Capacity > 0 ? 5 : 2) : 0f);
        float x = left;
        for (int i = 0; i < MostPills; i++)
        {
            bool on = false;
            if (i < words.Count)
            {
                float wide = MathF.Ceiling(BigAction.Letters(words[i]) * 0.9f + 16f);
                on = x + wide <= right;
                if (on)
                {
                    ListingStyle.SetText(_pills[i].Word, words[i]);
                    SettingsUI.SetOffsets(SettingsUI.Rect(_pills[i].Slot), new float2(x, -(PillInset + PillHeight)), new float2(x + wide, -PillInset));
                    x += wide + PillGap;
                }
            }
            ListingStyle.SetActive(_pills[i].Slot, on);
        }
    }

    private void BindAct(QuickWorldEntry entry)
    {
        _now = _act(entry);
        ListingStyle.SetActive(_actSlot, _now != null);
        if (_now == null)
        {
            _hovered = false;
            return;
        }
        ListingStyle.SetText(_actWord, _now.Word);
        if (_icon != _now.Icon)
        {
            _icon = _now.Icon;
            _actGlyph.Texture.Target = _dash.IconProvider(_icon);
        }
        float wide = MathF.Ceiling(26f + BigAction.Letters(_now.Word) * 0.95f + 9f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_actSlot), new float2(PillInset, PillInset), new float2(PillInset + wide, PillInset + ActHeight));
        PaintAct();
    }

    private void PaintAct()
    {
        if (_now == null || _actPlate.IsDestroyed)
            return;
        var hue = _now.Danger ? DashTheme.NegativeHover : _now.Colour;
        SettingsUI.SetPaint(_actPlate, BigPaint.Soft(hue, _hovered), BigPaint.SoftRim(hue, _hovered));
        SettingsUI.SetTint(_actGlyph, hue);
        ListingStyle.SetTextColor(_actWord, hue);
    }

    public static string WhoIsThere(QuickWorldEntry entry)
    {
        var names = new List<string>();
        foreach (var friend in entry.Friends)
            names.Add(friend.Username);
        return names.Count == 0 ? string.Empty : (names.Count == 1 ? OneThere(names[0]) : ManyThere(string.Join(", ", names))).Resolve();
    }
}
