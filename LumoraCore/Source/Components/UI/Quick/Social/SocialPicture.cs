// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialPicture : IQuickWaiting
{
    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly RawImage _ground;
    private readonly Image _glyph;
    private readonly RawImage _image;
    private string _icon = string.Empty;
    private ImageProvider? _provider;

    public bool Shown => _image.Slot.ActiveSelf.Value;

    public SocialPicture(Dashboard dash, Slot host, float radius)
    {
        Slot = host;
        _dash = dash;
        _ground = host.AttachComponent<RawImage>();
        _ground.CornerRadius.Value = radius;
        _ground.HitTarget.Value = true;
        var glyph = SettingsUI.Child(host, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-11f, -11f), new float2(11f, 11f));
        _glyph = glyph.AttachComponent<Image>();
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _image = SettingsUI.Fill(host, "Image").AttachComponent<RawImage>();
        _image.HitTarget.Value = false;
        _image.Cover.Value = true;
        _image.CornerRadius.Value = radius;
        _image.Slot.ActiveSelf.Value = false;
    }

    public void Bind(QuickWorldEntry? world, string name, string icon)
    {
        var hue = PeopleScreen.WorldTint(name);
        SetTint(_ground, BigPaint.Mix(DashTheme.Panel, hue, 0.24f));
        if (_icon != icon)
        {
            _icon = icon;
            _glyph.Texture.Target = _dash.IconProvider(icon);
        }
        SettingsUI.SetTint(_glyph, BigPaint.Mix(DashTheme.Panel, hue, 0.8f));
        _provider = world == null ? null : QuickWorldFeed.Of(_dash)?.Pictures.For(world, Large);
        if (!Step(0f))
            QuickFaces.Of(_dash).Wait(this);
    }

    public bool Large { get; init; }

    public bool Step(float delta)
    {
        if (Slot.IsDestroyed)
            return true;
        // has to be the target before its loaded, thats what makes it load
        if (_provider != null && !ReferenceEquals(_image.Texture.Target, _provider))
            _image.Texture.Target = _provider;
        bool ready = PeoplePictureCache.Ready(_provider);
        ListingStyle.SetActive(_image.Slot, ready);
        ListingStyle.SetActive(_glyph.Slot, !ready);
        return ready || _provider == null;
    }

    private static void SetTint(RawImage image, in color tint)
    {
        if (image.Tint.Value != tint)
            image.Tint.Value = tint;
    }
}
