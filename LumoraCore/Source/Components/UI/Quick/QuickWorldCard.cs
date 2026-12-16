// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class QuickWorldCard
{
    private const float Inset = 5f;
    private const float ArtRadius = 10f;
    private const float WordsHeight = 46f;
    private const float PillHeight = 19f;
    private const float PillInset = 6f;
    private const float Face = 20f;
    private const float FaceStep = 15f;
    private const int MaxFaces = 2;

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly RoundedPanel _panel;
    private readonly Slot _standIn;
    private readonly Image _standInGlyph;
    private readonly Dashboard _dash;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Text _name;
    private readonly Text _line;
    private readonly Slot _people;
    private readonly Text _peopleText;
    private readonly Slot _mature;
    private readonly (Slot Slot, QuickFace Face)[] _faces = new (Slot, QuickFace)[MaxFaces];
    private readonly WorldCardExtras? _extras;
    private QuickWorldFeed? _feed;
    private bool _hovered;
    private bool _picked;
    private string _icon = string.Empty;

    public QuickWorldEntry? Entry { get; private set; }
    public string NameShown => _name.Content.Value;
    public string LineShown => _line.Content.Value;
    internal WorldCardExtras? Extras => _extras;
    public string PeopleShown => _people.ActiveSelf.Value ? _peopleText.Content.Value : string.Empty;
    public bool PictureShown => _imageSlot.ActiveSelf.Value;
    public bool MatureShown => _mature.ActiveSelf.Value;

    public int FacesShown
    {
        get
        {
            int count = 0;
            foreach (var face in _faces)
                count += face.Slot.ActiveSelf.Value ? 1 : 0;
            return count;
        }
    }

    public static float HeightFor(float width) => MathF.Round(Inset + (width - Inset * 2f) * 9f / 16f + WordsHeight);

    // act adds what the big dash shows, how full it is, what to know before going, the mode and one button
    public QuickWorldCard(Dashboard dash, Slot host, Action<QuickWorldEntry> open, Func<QuickWorldEntry, WorldCardAct?>? act = null)
    {
        Slot = host;
        _dash = dash;
        if (host.GetComponent<DrawBatchRoot>() == null)
            host.AttachComponent<DrawBatchRoot>();
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        var bold = dash.FontBold.Target ?? semibold;
        _panel = SettingsUI.Panel(host, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

        var art = SettingsUI.Fill(host, "Art", Inset, WordsHeight, Inset, Inset);
        _standIn = SettingsUI.Fill(art, "StandIn");
        SettingsUI.Panel(_standIn, DashTheme.Field, color.Transparent, ArtRadius);
        var glyph = SettingsUI.Child(_standIn, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-13f, -13f), new float2(13f, 13f));
        _standInGlyph = glyph.AttachComponent<Image>();
        _standInGlyph.PreserveAspect.Value = true;
        _standInGlyph.HitTarget.Value = false;
        _standInGlyph.Tint.Value = BigPaint.Mix(DashTheme.Field, DashTheme.TextMuted, 0.6f);
        _imageSlot = SettingsUI.Fill(art, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.Cover.Value = true;
        _image.CornerRadius.Value = ArtRadius;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;

        _people = Pill(art, "People", right: true);
        var person = SettingsUI.Child(_people, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(8f, -5f), new float2(18f, 5f));
        var personGlyph = person.AttachComponent<Image>();
        personGlyph.Texture.Target = dash.IconProvider("avatar");
        personGlyph.PreserveAspect.Value = true;
        personGlyph.HitTarget.Value = false;
        personGlyph.Tint.Value = DashTheme.Text;
        _peopleText = SettingsUI.Label(_people, "Text", bold, 11.5f, DashTheme.Text, TextHorizontalAlignment.Right,
            float2.Zero, float2.One, new float2(18f, 0f), new float2(-8f, 0f));
        _peopleText.Ellipsis.Value = false;
        _peopleText.HitTarget.Value = false;
        _mature = Pill(art, "Mature", right: false);
        SettingsUI.SetOffsets(SettingsUI.Rect(_mature), new float2(PillInset, -(PillInset + PillHeight)), new float2(PillInset + 36f, -PillInset));
        var mature = SettingsUI.FillLabel(_mature, "Text", bold, 11.5f, DashTheme.Negative);
        mature.HitTarget.Value = false;
        LocaleTextRegistry.Bind(mature, QuickWorldLocale.Mature);
        for (int i = 0; i < MaxFaces; i++)
        {
            float right = PillInset + i * FaceStep;
            var slot = SettingsUI.Child(art, "Face" + i, new float2(1f, 0f), new float2(1f, 0f),
                new float2(-(right + Face), PillInset), new float2(-right, PillInset + Face));
            _faces[i] = (slot, new QuickFace(dash, slot, Face, dot: false));
            slot.ActiveSelf.Value = false;
        }

        _name = SettingsUI.Label(host, "Name", bold, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), new float2(10f, 23f), new float2(-8f, 42f));
        _name.HitTarget.Value = false;
        _line = SettingsUI.Label(host, "Line", dash.Font.Target, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), new float2(10f, 8f), new float2(-8f, 24f));
        _line.HitTarget.Value = false;

        if (act != null)
            _extras = new WorldCardExtras(dash, host, art, act);

        Button = host.AttachComponent<RoundedButton>();
        Button.CornerRadius.Value = DashTheme.RadiusCard;
        Button.Clicked += (_, _) =>
        {
            if (Entry != null)
                open(Entry);
        };
        Button.HoverEntered += _ => { _hovered = true; Paint(); };
        Button.HoverExited += _ => { _hovered = false; Paint(); };
        Paint();
    }

    private static Slot Pill(Slot art, string name, bool right)
    {
        float edge = right ? 1f : 0f;
        var slot = SettingsUI.Child(art, name, new float2(edge, 1f), new float2(edge, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(slot, DashTheme.Backdrop.WithAlpha(0.8f), color.Transparent, PillHeight * 0.5f);
        slot.ActiveSelf.Value = false;
        return slot;
    }

    // for a picture that was still loading at the last bind
    public void RefreshPicture()
    {
        if (Entry != null && _feed != null && !PictureShown)
            ShowPicture(_feed.Pictures.For(Entry));
    }

    public void Bind(QuickWorldEntry entry, QuickWorldFeed feed, string line)
    {
        Entry = entry;
        _feed = feed;
        QuickWorldFeed.Need(entry);
        ListingStyle.SetText(_name, entry.Name);
        ListingStyle.SetText(_line, line);
        if (_icon != entry.Icon)
        {
            _icon = entry.Icon;
            _standInGlyph.Texture.Target = _dash.IconProvider(_icon);
        }
        ShowPicture(feed.Pictures.For(entry));
        ListingStyle.SetActive(_mature, entry.Mature);

        int people = entry.People;
        ListingStyle.SetActive(_people, people > 0);
        if (people > 0)
        {
            int room = _extras != null ? entry.Capacity : 0;
            string count = room > 0 ? people + "/" + room : people.ToString();
            ListingStyle.SetText(_peopleText, count);
            if (_extras != null)
                ListingStyle.SetTextColor(_peopleText, room > 0 && people >= room ? DashTheme.Warning : DashTheme.Text);
            SettingsUI.SetOffsets(SettingsUI.Rect(_people), new float2(-(PillInset + 31f + 6.8f * count.Length), -(PillInset + PillHeight)), new float2(-PillInset, -PillInset));
        }

        if (_extras != null)
        {
            float mode = _extras.Bind(entry, entry.Mature ? PillInset + 36f + 4f : PillInset);
            SettingsUI.SetOffsets(SettingsUI.Rect(_line.Slot), new float2(10f, 8f), new float2(-(8f + mode), 24f));
            string there = WorldCardExtras.WhoIsThere(entry);
            if (Button.Tip.Value != there)
                Button.Tip.Value = there;
        }

        int face = 0;
        foreach (var friend in entry.Friends)
        {
            if (face >= MaxFaces)
                break;
            ListingStyle.SetActive(_faces[face].Slot, true);
            _faces[face].Face.Bind(friend);
            face++;
        }
        for (int i = face; i < MaxFaces; i++)
        {
            if (!_faces[i].Slot.ActiveSelf.Value)
                continue;
            _faces[i].Face.Clear();
            ListingStyle.SetActive(_faces[i].Slot, false);
        }
    }

    public void SetPicked(bool picked)
    {
        if (_picked == picked)
            return;
        _picked = picked;
        Paint();
    }

    private void ShowPicture(IAssetProvider<TextureAsset>? texture)
    {
        if (!ReferenceEquals(_image.Texture.Target, texture))
            _image.Texture.Target = texture!;
        bool art = PeoplePictureCache.Ready(texture);
        ListingStyle.SetActive(_imageSlot, art);
        ListingStyle.SetActive(_standIn, !art);
    }

    private void Paint()
    {
        if (_panel.IsDestroyed)
            return;
        var hue = ActionColour.Of(ActionColour.Worlds);
        SettingsUI.SetPaint(_panel, _picked ? BigPaint.On(hue, _hovered) : _hovered ? BigPaint.CardHover : BigPaint.Card,
            _picked ? BigPaint.OnRim(hue) : _hovered ? BigPaint.SoftRim(hue) : BigPaint.CardRim, _picked ? 1.5f : DashTheme.OutlineWidth);
        // TextMuted gets lost on the lit card
        if (_extras != null)
            ListingStyle.SetTextColor(_line, _picked ? DashTheme.TextDim : DashTheme.TextMuted);
    }
}
