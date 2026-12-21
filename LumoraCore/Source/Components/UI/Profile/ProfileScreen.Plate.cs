// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// ABOVE YOUR HEAD
// the real plate built by the nameplate's own preview on a rig far from anything, photographed into the page.
// the feed only draws when asked. a still look gets drawn for a moment after it changes, then nothing. a look with
// something moving in it gets drawn 30 times a second while the page shows. the rig goes when the page closes -xlinka
public sealed partial class ProfileScreen
{
    private static readonly float3 RigAt = new(0f, 2100f, 0f);
    private const int FeedWidth = 512;
    private const int FeedHeight = 250;
    private const float DrawInterval = 1f / 30f;
    // long enough for the name to shape, the font atlas to land and a picture to load
    private const float SettleSeconds = 1.5f;
    // the rig sees the plate from this far along +Z
    private const float CameraBack = 1f;

    private Slot? _rig;
    private NameplatePreview? _platePreview;
    private RenderTextureProvider? _plateFeed;
    private RawImage? _plateImage;
    private NameplateLook _plateLook;
    private bool _plateShown;
    private float _plateSettle;
    private float _plateClock;
    private bool _plateOwed;
    private bool _plateFaceSeen;
    private int _plateDraws;

    internal NameplatePreview? PlatePreview => _platePreview;
    internal bool PlateRendering => _plateFeed?.Asset is RenderTexture { RenderEnabled: true };
    internal bool PlateMoving => PlateMoves();
    internal int PlateDraws => _plateDraws;

    private void BuildPlateImage(Slot box)
    {
        _plateImage = SettingsUI.Fill(box, "Plate").AttachComponent<RawImage>();
        _plateImage.HitTarget.Value = false;
        _plateImage.Tint.Value = color.White;
    }

    private void ShowPlate(in NameplateLook look)
    {
        if (_plateShown && look.Equals(_plateLook))
            return;
        if (!EnsureRig())
            return;
        _plateLook = look;
        _plateShown = true;
        _platePreview!.Show(look);
        _plateSettle = SettleSeconds;
        _plateClock = DrawInterval;
    }

    private bool EnsureRig()
    {
        if (_rig is { IsDestroyed: false } && _platePreview is { IsDestroyed: false } && _plateFeed is { IsDestroyed: false })
            return true;
        var world = World;
        if (world?.RootSlot == null || _plateImage == null)
            return false;
        // a plain slot of the dash's own world, the page's picture can't point into a local one. that world is never
        // shared, so nothing here goes anywhere, and Persistent off keeps it out of saves
        _rig = world.RootSlot.AddSlot("Profile Plate Rig");
        _rig.Persistent.Value = false;
        _rig.GlobalPosition = RigAt;
        _rig.GlobalRotation = floatQ.Identity;
        _rig.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.HiddenLayer;
        _platePreview = _rig.AddSlot("Preview").AttachComponent<NameplatePreview>();
        _plateFeed = _rig.AttachComponent<RenderTextureProvider>();
        _plateFeed.Size.Value = new int2(FeedWidth, FeedHeight);
        _plateFeed.ClearColor.Value = color.Transparent;
        _plateFeed.CullMask.Value = RenderLayerOverride.HiddenLayer;
        _plateFeed.CameraRotation.Value = floatQ.Identity;
        _plateImage.Texture.Target = _plateFeed;
        FramePlate();
        return true;
    }

    // the whole plate with its picture and chips in the upper part of the picture, the head under it in the box
    private void FramePlate()
    {
        if (_plateFeed == null || _platePreview == null)
            return;
        var face = _platePreview.FaceSize;
        float aspect = FeedWidth / (float)FeedHeight;
        float wide = MathF.Max(0.3f, face.x + _platePreview.PictureRadius * 2f + 0.08f);
        float tall = MathF.Max(0.2f, MathF.Max(face.y * 3.2f, wide / aspect));
        // the camera sits a little under the plate so the chips over it stay in and the head shows under it
        var centre = RigAt + new float3(-_platePreview.PictureRadius * 0.5f, -tall * 0.08f, CameraBack);
        if (!_plateFeed.OrthographicSize.Value.Equals(tall))
            _plateFeed.OrthographicSize.Value = tall;
        if (!_plateFeed.CameraPosition.Value.Equals(centre))
            _plateFeed.CameraPosition.Value = centre;
    }

    private void SetPlateRender(bool on)
    {
        if (_plateFeed?.Asset is RenderTexture texture && texture.RenderEnabled != on)
            texture.SetRenderEnabled(on);
    }

    private void StepPlate(float delta)
    {
        if (_plateFeed?.Asset is not RenderTexture feed)
            return;
        // the dash picture only redraws when asked, so it takes the plate's last frame one update after it was drawn
        if (_plateOwed)
        {
            _plateOwed = false;
            Slot.GetComponentInParents<Canvas>()?.RequestRender();
        }
        // the picture turning up is a change of its own
        bool face = _cardFace?.PictureShown == true;
        if (face && !_plateFaceSeen)
            _plateSettle = SettleSeconds;
        _plateFaceSeen = face;

        bool live = Slot.IsActive && (_plateSettle > 0f || PlateMoves());
        _plateSettle = MathF.Max(0f, _plateSettle - delta);
        SetPlateRender(live);
        if (!live)
            return;
        _plateClock += delta;
        if (_plateClock < DrawInterval)
            return;
        _plateClock = MathF.Min(_plateClock - DrawInterval, DrawInterval);
        FramePlate();
        feed.RequestRender();
        _plateOwed = true;
        _plateDraws++;
    }

    // an effect, a staff or moving tier ring, or a picture with frames that the account may play
    private bool PlateMoves()
    {
        if (!_plateShown)
            return false;
        if (!string.IsNullOrEmpty(_plateLook.Effect))
            return true;
        if (NameplateBody.FrameOf(_plateLook) is NameplateBody.PlateFrame.Staff or NameplateBody.PlateFrame.Animated)
            return true;
        return _plateLook.PictureMoves && _dashboard != null && QuickFaces.Of(_dashboard).Cache.IsAnimated(_plateLook.PictureHash);
    }

    private void DropPlate()
    {
        if (_plateImage is { IsDestroyed: false })
            _plateImage.Texture.Target = null!;
        if (_rig is { IsDestroyed: false })
            _rig.Destroy();
        _rig = null;
        _platePreview = null;
        _plateFeed = null;
        _plateShown = false;
        _plateSettle = 0f;
        _plateOwed = false;
        _plateFaceSeen = false;
    }

    // the plate as the room would draw it from the saved card with the draft's changes on top
    private NameplateLook DraftLook(string? hex)
    {
        var saved = _saved!;
        bool supporter = saved.Tags.Contains("supporter");
        string? picture = PeopleFormat.IsHash(_draft.Avatar) ? _draft.Avatar : null;
        var look = NameplateLook.ForAccount(saved.Username, saved.Id, AccountCard.ParseHex(hex), guest: false, saved.IsStaff,
            supporter, AccountCard.ParseHex(saved.SupporterColor), saved.SupporterStyle, _draft.Effect, picture, saved.AnimatedPictures,
            Nexus.Cloud.Cdn.StaffTitles.Join(saved.Titles, saved.IsQa));
        if (saved.RepresentedGroup is { } group && !string.IsNullOrWhiteSpace(group.Id))
            look = look.WithGroup(group.Id, group.Tag, group.IconHash, group.BannerHash, AccountCard.ParseHex(group.Color), false);
        return look;
    }
}
