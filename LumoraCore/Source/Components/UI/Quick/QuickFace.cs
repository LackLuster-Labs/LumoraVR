// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// a face with a picture never flashes the letter first, the disc waits empty until the picture fades in
// bind as often as you like, only a change does anything - xlinka
internal sealed class QuickFace : IQuickWaiting
{
    private const float FadeSeconds = 0.14f;
    // seconds before the letter stands in for a picture that hasnt loaded
    private const float PatienceSeconds = 4f;
    private const float DotRim = 2f;

    public readonly Slot Slot;
    private readonly QuickFaces _faces;
    private readonly float _size;
    private readonly RawImage _disc;
    private readonly Text _letter;
    private readonly RawImage _image;
    private readonly RawImage? _dotRim;
    private readonly RawImage? _dot;

    private string? _hash;
    private int _held;
    private bool _moving;
    private bool _shown;
    private bool _letterDue;
    private float _waited;
    private float _fade = 1f;

    public string LetterShown => _letter.Slot.ActiveSelf.Value ? _letter.Content.Value : string.Empty;
    public bool PictureShown => _shown;
    public string? Hash => _hash;

    // behind = colour of the plate under the face, the dots rim is painted in it
    public QuickFace(Dashboard dash, Slot host, float size, bool dot = true, color? behind = null)
    {
        Slot = host;
        _size = size;
        _faces = QuickFaces.Of(dash);
        _disc = Round(host, "Disc", float2.Zero, float2.One, float2.Zero, float2.Zero, size * 0.5f);
        _letter = SettingsUI.FillLabel(host, "Letter", dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target,
            MathF.Round(size * 0.4f), color.White, TextHorizontalAlignment.Center);
        _letter.HitTarget.Value = false;
        _letter.BlockMeasure.Value = TextBlockMeasure.Glyphs;
        _image = Round(host, "Picture", float2.Zero, float2.One, float2.Zero, float2.Zero, size * 0.5f);
        _image.Cover.Value = true;
        _image.Slot.ActiveSelf.Value = false;
        if (!dot)
            return;
        float across = MathF.Max(12f, MathF.Round(size * 0.2f));
        var corner = new float2(1f, 0f);
        _dotRim = Round(host, "DotRim", corner, corner, new float2(-across, 0f), new float2(0f, across), across * 0.5f);
        _dotRim.Tint.Value = behind ?? DashTheme.Panel;
        _dot = Round(host, "Dot", corner, corner, new float2(DotRim - across, DotRim), new float2(-DotRim, across - DotRim), across * 0.5f - DotRim);
    }

    public static QuickFace InRow(Dashboard dash, Slot row, float size, bool dot = true, color? behind = null)
        => new(dash, QuickCentre.Box(row, "Face", size, size), size, dot, behind);

    private static RawImage Round(Slot parent, string name, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin, in float2 offsetMax, float radius)
    {
        var image = SettingsUI.Child(parent, name, anchorMin, anchorMax, offsetMin, offsetMax).AttachComponent<RawImage>();
        image.HitTarget.Value = false;
        image.CornerRadius.Value = radius;
        return image;
    }

    public void Bind(FriendInfo friend)
        => Bind(friend.UserId, friend.Username, friend.AvatarHash, friend.AnimatedPictures, friend.Presence?.Mode ?? StatusModes.Offline);

    // key picks the colour, the account id where there is one. hue = a colour the thing picked itself (a groups #RRGGBB),
    // wins over the friends name colour. mode null = no dot
    public void Bind(string? key, string name, string? hash, bool moving, string? mode, string? hue = null)
    {
        var own = PeopleFormat.ParseColor(hue ?? (string.IsNullOrEmpty(key) ? null : Engine.Current?.Social?.FindFriend(key!)?.NameColor), color.Transparent);
        SetTint(_disc, own.a > 0f ? BigPaint.Mix(DashTheme.Panel, own, Calm) : ColourOf(string.IsNullOrEmpty(key) ? name : key!));
        ListingStyle.SetText(_letter, PeopleFormat.Initials(name));
        if (_dot != null && _dotRim != null)
        {
            ListingStyle.SetActive(_dotRim.Slot, mode != null);
            ListingStyle.SetActive(_dot.Slot, mode != null);
            if (mode != null)
                SetTint(_dot, PeopleFormat.StatusColor(mode));
        }
        if (!PeopleFormat.IsHash(hash))
            hash = null;
        if (string.Equals(hash, _hash, StringComparison.Ordinal) && moving == _moving)
            return;
        Let();
        _hash = hash;
        _moving = moving;
        _letterDue = hash == null;
        _waited = 0f;
        if (hash != null)
        {
            _held = QuickFaces.SizeFor(_size, moving);
            var picture = _faces.Cache.Take(hash, _held);
            if (PeoplePictureCache.Ready(picture))
                Show(picture!, fade: false);
            else if (_faces.Cache.Loaded(hash) is { } other)
            {
                Show(other, fade: false);
                _faces.Wait(this);
            }
            else
                _faces.Wait(this);
        }
        PaintLetter();
    }

    // call when a face leaves the screen for good, the cache counts its picture as in use until then - xlinka
    public void Clear()
    {
        Let();
        _hash = null;
        _letterDue = true;
        PaintLetter();
    }

    private void Let()
    {
        if (_hash != null && _held > 0)
            _faces.Cache.Return(_hash, _held);
        _held = 0;
        _faces.Forget(this);
        _shown = false;
        _fade = 1f;
        ListingStyle.SetActive(_image.Slot, false);
        if (_image.Texture.Target != null)
            _image.Texture.Target = null!;
    }

    private void Show(ImageProvider picture, bool fade)
    {
        if (!ReferenceEquals(_image.Texture.Target, picture))
            _image.Texture.Target = picture;
        if (_image.Animate.Value != _moving)
            _image.Animate.Value = _moving;
        bool first = !_shown;
        _shown = true;
        _fade = fade && first ? 0f : 1f;
        SetTint(_image, new color(1f, 1f, 1f, _fade));
        ListingStyle.SetActive(_image.Slot, true);
        PaintLetter();
    }

    private void PaintLetter()
    {
        bool letter = _letterDue && (!_shown || _fade < 1f);
        ListingStyle.SetActive(_letter.Slot, letter);
        ListingStyle.SetActive(_disc.Slot, !_shown || _fade < 1f);
    }

    // true when there is nothing more to wait for
    public bool Step(float delta)
    {
        if (Slot.IsDestroyed)
        {
            if (_hash != null && _held > 0)
                _faces.Cache.Return(_hash, _held);
            _held = 0;
            return true;
        }
        if (_hash == null)
            return true;
        if (_fade < 1f)
        {
            _fade = MathF.Min(1f, _fade + delta / FadeSeconds);
            SetTint(_image, new color(1f, 1f, 1f, _fade));
            if (_fade >= 1f)
                PaintLetter();
            return _fade >= 1f;
        }
        var picture = _faces.Cache.Peek(_hash, _held);
        if (picture == null)
            return true;
        if (PeoplePictureCache.Ready(picture))
        {
            Show(picture, fade: true);
            return _fade >= 1f;
        }
        _waited += delta;
        if (_letterDue || !(picture.LoadFailure != null || _waited > PatienceSeconds))
            return false;
        _letterDue = true;
        PaintLetter();
        return false;
    }

    private static color ColourOf(string key)
    {
        uint hash = 2166136261;
        for (int i = 0; i < key.Length; i++)
            hash = (hash ^ char.ToLowerInvariant(key[i])) * 16777619;
        return BigPaint.Mix(DashTheme.Panel, Hues[(int)(hash % (uint)Hues.Length)], Calm);
    }

    private const float Calm = 0.62f;

    private static readonly color[] Hues =
    {
        ActionColour.Of(ActionColour.Avatar), ActionColour.Of(ActionColour.Worlds), ActionColour.Of(ActionColour.Inventory),
        ActionColour.Of(ActionColour.Groups), ActionColour.Of(ActionColour.Messages), ActionColour.Of(ActionColour.Friends),
        ActionColour.Of(ActionColour.Camera),
    };

    private static void SetTint(RawImage image, in color tint)
    {
        if (image.Tint.Value != tint)
            image.Tint.Value = tint;
    }
}
