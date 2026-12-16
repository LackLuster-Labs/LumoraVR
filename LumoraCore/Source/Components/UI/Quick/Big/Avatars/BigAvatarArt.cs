// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the avatar picture box on the card, its page and the worn page. a first letter stands in when theres no picture
// and nothing moves when one lands
internal sealed class BigAvatarArt
{
    private const float FadeSeconds = 0.14f;

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly Text _letter;
    private readonly float _letterSize;
    private Image? _glyph;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private BigAvatarPictures.Picture? _picture;
    private float _aspect = 1f;
    private float _fade = 1f;
    private bool _waited;

    public bool PictureShown => _imageSlot.ActiveSelf.Value;
    public string LetterShown => _letter.Slot.ActiveSelf.Value ? _letter.Content.Value : string.Empty;

    public bool Waiting => _picture is { Gone: false } && !PictureShown;

    public BigAvatarArt(Slot host, IAssetProvider<FontSet>? font, float radius, float letter)
    {
        Slot = host;
        _letterSize = letter;
        _plate = SettingsUI.Panel(host, DashTheme.Field, color.Transparent, radius);
        _letter = SettingsUI.FillLabel(host, "Letter", font, letter, DashTheme.TextDim, TextHorizontalAlignment.Center);
        _letter.HitTarget.Value = false;
        _imageSlot = SettingsUI.Fill(host, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.HitTarget.Value = false;
        _image.CornerRadius.Value = radius;
        _imageSlot.ActiveSelf.Value = false;
    }

    // aspect = width over height of the box
    public void Show(string name, BigAvatarPictures.Picture? picture, float aspect)
    {
        if (!ReferenceEquals(picture, _picture))
        {
            _picture = picture;
            ListingStyle.SetActive(_imageSlot, false);
        }
        _aspect = aspect;
        if (_glyph != null)
            ListingStyle.SetActive(_glyph.Slot, false);
        SettingsUI.SetFill(_plate, BigPaint.Mix(DashTheme.Field, ActionColour.Of(ActionColour.FromName(name)), 0.22f));
        ListingStyle.SetText(_letter, PeopleFormat.Initials(name));
        Refresh();
    }

    public void ShowNobody(Dashboard dash)
    {
        Show(string.Empty, null, _aspect);
        SettingsUI.SetFill(_plate, DashTheme.Field);
        ListingStyle.SetText(_letter, string.Empty);
        if (_glyph == null)
        {
            float half = _letterSize * 0.75f;
            _glyph = SettingsUI.Child(Slot, "Nobody", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-half, -half), new float2(half, half)).AttachComponent<Image>();
            _glyph.Texture.Target = dash.IconProvider("avatar");
            _glyph.PreserveAspect.Value = true;
            _glyph.HitTarget.Value = false;
            _glyph.Tint.Value = DashTheme.TextMuted;
        }
        ListingStyle.SetActive(_glyph.Slot, true);
    }

    public void Refresh()
    {
        // nothing loads until a picture box points at it, so the target goes on before its ready - xlinka
        if (_picture?.Provider is { IsDestroyed: false } provider && !ReferenceEquals(_image.Texture.Target, provider))
            _image.Texture.Target = provider;
        bool ready = _picture is { Ready: true };
        if (ready)
        {
            if (!PictureShown && _waited)
                _fade = 0f;
            _waited = false;
            bool fit = false;
            var window = _picture!.Shape?.Window(_aspect, out fit) ?? Rect.UnitRect;
            if (_image.UVRect.Value != window)
                _image.UVRect.Value = window;
            if (_image.PreserveAspect.Value != fit)
                _image.PreserveAspect.Value = fit;
            bool cover = _picture.Shape == null;
            if (_image.Cover.Value != cover)
                _image.Cover.Value = cover;
        }
        else
            _waited = Waiting;
        ListingStyle.SetActive(_imageSlot, ready);
        Tint();
        // empty plate while the picture loads, a letter that turns into a picture reads as a glitch
        ListingStyle.SetActive(_letter.Slot, !ready && !Waiting);
    }

    private void Tint()
    {
        var tint = new color(1f, 1f, 1f, _fade);
        if (_image.Tint.Value != tint)
            _image.Tint.Value = tint;
    }

    // call every frame, false once nothing is loading or fading
    public bool Look(float seconds)
    {
        if (!PictureShown)
        {
            if (!Waiting)
            {
                Refresh();
                return false;
            }
            if (_picture is { Ready: true } || _picture?.Provider is { } landed && !ReferenceEquals(_image.Texture.Target, landed))
                Refresh();
            return true;
        }
        if (_fade >= 1f)
            return false;
        _fade = System.MathF.Min(1f, _fade + seconds / FadeSeconds);
        Tint();
        return _fade < 1f;
    }
}
