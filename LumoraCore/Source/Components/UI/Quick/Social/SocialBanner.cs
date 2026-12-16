// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialBanner : IQuickWaiting
{
    private readonly Slot _slot;
    private readonly QuickFaces _pictures;
    private readonly RawImage _ground;
    private readonly RawImage _image;
    private string? _hash;
    private bool _moving;

    public bool Shown => _image.Slot.ActiveSelf.Value;

    public SocialBanner(Dashboard dash, Slot host, float radius)
    {
        _slot = host;
        _pictures = QuickFaces.Of(dash);
        _ground = host.AttachComponent<RawImage>();
        _ground.CornerRadius.Value = radius;
        _ground.HitTarget.Value = false;
        _image = SettingsUI.Fill(host, "Image").AttachComponent<RawImage>();
        _image.HitTarget.Value = false;
        _image.Cover.Value = true;
        _image.CornerRadius.Value = radius;
        _image.Slot.ActiveSelf.Value = false;
    }

    public void Bind(string? hash, in color name, bool moving)
    {
        var ground = BigPaint.Mix(DashTheme.Panel, name, 0.3f);
        if (_ground.Tint.Value != ground)
            _ground.Tint.Value = ground;
        if (!PeopleFormat.IsHash(hash))
            hash = null;
        if (hash == _hash && moving == _moving)
            return;
        Let();
        _hash = hash;
        _moving = moving;
        if (hash == null)
            return;
        _pictures.Cache.Take(hash, PeoplePictureCache.BannerMaxSize);
        if (!Step(0f))
            _pictures.Wait(this);
    }

    private void Let()
    {
        if (_hash != null)
            _pictures.Cache.Return(_hash, PeoplePictureCache.BannerMaxSize);
        _pictures.Forget(this);
        ListingStyle.SetActive(_image.Slot, false);
        if (_image.Texture.Target != null)
            _image.Texture.Target = null!;
    }

    public bool Step(float delta)
    {
        if (_slot.IsDestroyed || _hash == null)
            return true;
        var picture = _pictures.Cache.Peek(_hash, PeoplePictureCache.BannerMaxSize);
        if (picture == null || picture.LoadFailure != null)
            return true;
        if (!PeoplePictureCache.Ready(picture))
            return false;
        _image.Texture.Target = picture;
        if (_image.Animate.Value != _moving)
            _image.Animate.Value = _moving;
        ListingStyle.SetActive(_image.Slot, true);
        return true;
    }
}
