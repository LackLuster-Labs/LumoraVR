// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a world on a shelf: picture with its chips, fullness and friends' faces over it, name and one line under it
internal sealed class QuickWorldCard
{
    public const float Height = 140f;
    private const float ArtHeight = 94f;
    private const float ChipHeight = 18f;
    private const float ChipGap = 4f;
    private const float Inset = 6f;
    private const float PeopleWidth = 58f;
    private const float Face = 24f;
    private const float FaceStep = 17f;
    private const float FallbackWidth = 190f;
    private const int MaxChips = 3;
    private const int MaxFaces = 3;

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly RectTransform _rect;
    private readonly RoundedPanel _panel;
    private readonly Slot _placeholder;
    private readonly GradientPanel _placeholderFill;
    private readonly Text _letter;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Text _name;
    private readonly Text _meta;
    private readonly Slot _people;
    private readonly Text _peopleText;
    private readonly List<(Slot Slot, Text Text)> _chips = new();
    private readonly List<(Slot Slot, PeopleAvatar Avatar)> _faces = new();
    private bool _hovered;

    public QuickWorldEntry? Entry { get; private set; }
    public string NameShown => _name.Content.Value;
    public string MetaShown => _meta.Content.Value;
    public string PeopleShown => _people.ActiveSelf.Value ? _peopleText.Content.Value : string.Empty;
    public bool PictureShown => _imageSlot.ActiveSelf.Value;

    public List<string> ChipsShown
    {
        get
        {
            var words = new List<string>();
            foreach (var chip in _chips)
            {
                if (chip.Slot.ActiveSelf.Value)
                    words.Add(chip.Text.Content.Value);
            }
            return words;
        }
    }

    public int FacesShown
    {
        get
        {
            int count = 0;
            foreach (var face in _faces)
            {
                if (face.Slot.ActiveSelf.Value)
                    count++;
            }
            return count;
        }
    }

    public QuickWorldCard(Dashboard dash, Slot host, Action<QuickWorldEntry> open)
    {
        Slot = host;
        _rect = SettingsUI.Rect(host);
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        var bold = dash.FontBold.Target ?? semibold;
        _panel = SettingsUI.Panel(host, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusCard);

        var art = SettingsUI.Child(host, "Art", new float2(0f, 1f), new float2(1f, 1f), new float2(4f, -(ArtHeight + 4f)), new float2(-4f, -4f));
        SettingsUI.Panel(art, color.White, color.Transparent, DashTheme.RadiusCard - 3f);
        var mask = art.AttachComponent<Mask>();
        mask.StencilMasking.Value = true;
        mask.ShowShape.Value = false;
        _placeholder = SettingsUI.Fill(art, "Placeholder");
        _placeholderFill = _placeholder.AttachComponent<GradientPanel>();
        _letter = SettingsUI.FillLabel(_placeholder, "Letter", bold, 34f, DashTheme.TextMuted, TextHorizontalAlignment.Center);
        _letter.HitTarget.Value = false;
        _imageSlot = SettingsUI.Fill(art, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.Cover.Value = true;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;

        for (int i = 0; i < MaxChips; i++)
        {
            var slot = SettingsUI.Child(art, "Chip" + i, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
            SettingsUI.Panel(slot, DashTheme.Panel.WithAlpha(0.88f), color.Transparent, ChipHeight * 0.5f);
            var text = SettingsUI.FillLabel(slot, "Text", semibold, 11f, DashTheme.Text, TextHorizontalAlignment.Center);
            text.HitTarget.Value = false;
            slot.ActiveSelf.Value = false;
            _chips.Add((slot, text));
        }
        _people = SettingsUI.Child(art, "People", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(Inset + PeopleWidth), -(Inset + ChipHeight)), new float2(-Inset, -Inset));
        SettingsUI.Panel(_people, DashTheme.Panel.WithAlpha(0.88f), color.Transparent, ChipHeight * 0.5f);
        _peopleText = SettingsUI.FillLabel(_people, "Text", semibold, 11f, DashTheme.Text, TextHorizontalAlignment.Center, true);
        _peopleText.HitTarget.Value = false;
        _people.ActiveSelf.Value = false;
        for (int i = 0; i < MaxFaces; i++)
        {
            float right = Inset + i * FaceStep;
            var slot = SettingsUI.Child(art, "Face" + i, new float2(1f, 0f), new float2(1f, 0f),
                new float2(-(right + Face), Inset), new float2(-right, Inset + Face));
            var avatar = PeopleAvatar.Build(slot, semibold, Face, 2f, 0f, 11f);
            slot.ActiveSelf.Value = false;
            _faces.Add((slot, avatar));
        }

        _name = SettingsUI.Label(host, "Name", semibold, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), new float2(10f, 21f), new float2(-8f, 41f), shrinkToFit: true);
        _name.HitTarget.Value = false;
        _meta = SettingsUI.Label(host, "Meta", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 0f), new float2(10f, 5f), new float2(-8f, 22f), shrinkToFit: true);
        _meta.HitTarget.Value = false;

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

    private QuickPictures? _pictures;

    // a picture that was still loading at the last bind shows once it has pixels
    public void RefreshPicture()
    {
        if (Entry != null && _pictures != null && !PictureShown)
            ShowPicture(_pictures.For(Entry), Entry.Name);
    }

    public void Bind(QuickWorldEntry entry, QuickPictures pictures, PeoplePictureCache faces, string meta)
    {
        Entry = entry;
        _pictures = pictures;
        ListingStyle.SetText(_name, entry.Name);
        ListingStyle.SetText(_meta, meta);
        ShowPicture(pictures.For(entry), entry.Name);

        bool live = entry.Sessions.Count > 0;
        ListingStyle.SetActive(_people, live);
        if (live)
        {
            int capacity = entry.Capacity;
            ListingStyle.SetText(_peopleText, capacity > 0 ? entry.People + " / " + capacity : entry.People.ToString());
        }

        // chips fill the top edge left of the fullness chip, one that won't fit is left off rather than squeezed
        float width = _rect.ArrangedRect.width > 1f ? _rect.ArrangedRect.width : FallbackWidth;
        float room = width - 8f - Inset - (live ? PeopleWidth + ChipGap + Inset : Inset);
        float x = Inset;
        int shown = 0;
        foreach (var (word, tone) in QuickWorldWords.Chips(entry))
        {
            if (shown >= MaxChips)
                break;
            float chipWidth = MathF.Max(30f, 6.4f * word.Length + 14f);
            if (x - Inset + chipWidth > room)
                continue;
            var (slot, text) = _chips[shown];
            ListingStyle.SetText(text, word);
            ListingStyle.SetTextColor(text, tone);
            SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(x, -(Inset + ChipHeight)), new float2(x + chipWidth, -Inset));
            ListingStyle.SetActive(slot, true);
            x += chipWidth + ChipGap;
            shown++;
        }
        for (int i = shown; i < MaxChips; i++)
            ListingStyle.SetActive(_chips[i].Slot, false);

        int face = 0;
        foreach (var friend in entry.Friends)
        {
            if (face >= MaxFaces)
                break;
            ListingStyle.SetActive(_faces[face].Slot, true);
            _faces[face].Avatar.Bind(faces, friend.AvatarHash, friend.Username, PeopleFormat.NameColor(friend.NameColor), null);
            face++;
        }
        for (int i = face; i < MaxFaces; i++)
            ListingStyle.SetActive(_faces[i].Slot, false);
    }

    // picture once it has pixels, else the first letter on a dim wash of the name's colour
    private void ShowPicture(IAssetProvider<TextureAsset>? texture, string name)
    {
        if (!ReferenceEquals(_image.Texture.Target, texture))
            _image.Texture.Target = texture!;
        bool art = PeoplePictureCache.Ready(texture);
        ListingStyle.SetActive(_imageSlot, art);
        ListingStyle.SetActive(_placeholder, !art);
        if (art)
            return;
        var tone = ActionColour.Of(ActionColour.FromName(name));
        var dim = new color(tone.r * 0.35f, tone.g * 0.35f, tone.b * 0.35f, 1f);
        SetColor(_placeholderFill.TopLeft, dim);
        SetColor(_placeholderFill.TopRight, dim);
        SetColor(_placeholderFill.BottomLeft, DashTheme.Field);
        SetColor(_placeholderFill.BottomRight, DashTheme.Field);
        ListingStyle.SetText(_letter, Initial(name));
    }

    private static void SetColor(Sync<color> field, in color value)
    {
        if (field.Value != value)
            field.Value = value;
    }

    internal static string Initial(string name)
    {
        foreach (char c in name)
        {
            if (!char.IsWhiteSpace(c))
                return char.ToUpperInvariant(c).ToString();
        }
        return "?";
    }

    private void Paint()
    {
        if (_panel.IsDestroyed)
            return;
        SettingsUI.SetPaint(_panel, _hovered ? DashTheme.GlassCardHover : DashTheme.GlassCard,
            _hovered ? ActionColour.Of(ActionColour.Worlds).WithAlpha(0.55f) : DashTheme.Outline, _hovered ? 1.5f : DashTheme.OutlineWidth);
    }
}
