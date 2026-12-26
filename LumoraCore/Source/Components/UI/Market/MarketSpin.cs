// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the item turned round from the sheet made at publish, one cell a frame. dragging across the whole picture is one full
// turn, the strip under it shows where in the turn it is and can be dragged too. the mesh never comes near a browser
internal sealed class MarketSpin
{
    public const int Columns = 6;
    private const float TrackHeight = 8f;
    private const float TrackGap = 14f;
    private const float Thumb = 26f;
    private const float HintHeight = 26f;

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Slot _standIn;
    private readonly Image _standInGlyph;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Slot _hint;
    private readonly Slot _track;
    private readonly Slot _thumb;
    private readonly Slot _turnGlyph;
    private int _frames = 36;
    private int _frame;
    private float _pressX;
    private int _pressFrame;
    private float _side = 1f;
    private bool _turned;

    public int Frame => _frame;
    public float Height => _side + TrackGap + TrackHeight;

    public MarketSpin(Dashboard dash, Slot host)
    {
        Slot = host;
        _dash = dash;
        host.AttachComponent<DrawBatchRoot>();
        var view = SettingsUI.Child(host, "View", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(view, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusCard);
        _standIn = SettingsUI.Fill(view, "StandIn");
        _standInGlyph = SettingsUI.Child(_standIn, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-26f, -26f), new float2(26f, 26f))
            .AttachComponent<Image>();
        _standInGlyph.PreserveAspect.Value = true;
        _standInGlyph.HitTarget.Value = false;
        _standInGlyph.Tint.Value = BigPaint.Mix(DashTheme.Field, DashTheme.TextMuted, 0.6f);
        _imageSlot = SettingsUI.Fill(view, "Image", 1f, 1f, 1f, 1f);
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.CornerRadius.Value = DashTheme.RadiusCard - 1f;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;

        _hint = SettingsUI.Child(view, "Hint", new float2(0.5f, 0f), new float2(0.5f, 0f), float2.Zero, float2.Zero);
        _hint.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_hint, DashTheme.Backdrop.WithAlpha(0.8f), color.Transparent, HintHeight * 0.5f);
        var row = QuickCentre.Row(_hint, "Group", 7f, left: 12f, right: 12f);
        QuickCentre.Glyph(row, dash, "Glyph", "rotate", 13f, DashTheme.Text);
        var words = QuickCentre.Word(row, "Word", dash.FontSemibold.Target ?? dash.Font.Target, 12.5f, DashTheme.Text);
        LocaleTextRegistry.Bind(words, MarketLocale.Spin);

        var drag = view.AttachComponent<PointerElement>();
        drag.Pressed += context => Press(context.PointIn(view).x);
        drag.Dragged += context => Drag(context.PointIn(view).x);

        _track = SettingsUI.Child(host, "Track", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _track.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_track, DashTheme.Field, BigPaint.CardRim, TrackHeight * 0.5f);
        _turnGlyph = SettingsUI.Child(host, "TurnGlyph", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var turn = _turnGlyph.AttachComponent<Image>();
        turn.Texture.Target = dash.IconProvider("rotate");
        turn.PreserveAspect.Value = true;
        turn.HitTarget.Value = false;
        turn.Tint.Value = DashTheme.TextMuted;
        _thumb = SettingsUI.Child(_track, "Thumb", new float2(0f, 0.5f), new float2(0f, 0.5f), float2.Zero, float2.Zero);
        SettingsUI.Panel(_thumb, MarketLook.Hue, color.Transparent, TrackHeight * 0.5f);
        var scrub = _track.AttachComponent<PointerElement>();
        scrub.HitOutset.Value = 8f;
        scrub.Pressed += context => Scrub(context.PointIn(_track).x);
        scrub.Dragged += context => Scrub(context.PointIn(_track).x);
    }

    public void Bind(IAssetProvider<TextureAsset>? sheet, int frames, string kind)
    {
        _frames = System.Math.Clamp(frames, 1, Columns * Columns);
        _standInGlyph.Texture.Target = _dash.IconProvider(MarketLook.IconOf(kind));
        if (!ReferenceEquals(_image.Texture.Target, sheet))
        {
            _image.Texture.Target = sheet!;
            _turned = false;
            Turn(0);
        }
        Refresh();
    }

    public void Refresh()
    {
        bool art = PeoplePictureCache.Ready(_image.Texture.Target);
        ListingStyle.SetActive(_imageSlot, art);
        ListingStyle.SetActive(_standIn, !art);
        ListingStyle.SetActive(_hint, art && !_turned);
    }

    // side = the square picture, the strip goes under it
    public void Layout(float side)
    {
        _side = side;
        SettingsUI.SetOffsets(SettingsUI.Rect(Slot.FindChild("View", recursive: false)!), new float2(0f, -side), float2.Zero);
        float hintWidth = MathF.Ceiling(BigAction.Letters(MarketLocale.Spin.Resolve()) * 12.5f / DashTheme.FontSmall) + 48f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_hint), new float2(-hintWidth * 0.5f, 12f), new float2(hintWidth * 0.5f, 12f + HintHeight));
        float top = side + TrackGap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_turnGlyph), new float2(0f, -(top + TrackHeight * 0.5f + 7f)), new float2(14f, -(top + TrackHeight * 0.5f - 7f)));
        SettingsUI.SetOffsets(SettingsUI.Rect(_track), new float2(22f, -(top + TrackHeight)), new float2(0f, -top));
        PlaceThumb();
    }

    private void Press(float x)
    {
        _pressX = x;
        _pressFrame = _frame;
    }

    // dragging right turns it to the right, the way a hand on a turntable would
    private void Drag(float x)
    {
        if (_side <= 1f)
            return;
        int moved = (int)MathF.Round((x - _pressX) / _side * _frames);
        Turn(_pressFrame - moved);
    }

    private void Scrub(float x)
    {
        var rect = SettingsUI.Rect(_track).ArrangedRect;
        if (rect.width <= 1f)
            return;
        Turn((int)MathF.Round(System.Math.Clamp((x - rect.x) / rect.width, 0f, 1f) * (_frames - 1)));
    }

    public void Turn(int frame)
    {
        _frame = ((frame % _frames) + _frames) % _frames;
        if (frame != 0)
            _turned = true;
        var cell = FrameSheet.FrameRect(_frame, _frames, Columns);
        if (!_image.UVRect.Value.Equals(cell))
            _image.UVRect.Value = cell;
        PlaceThumb();
        Refresh();
    }

    private void PlaceThumb()
    {
        float width = MathF.Max(1f, _side - 22f);
        float at = _frames <= 1 ? 0f : _frame / (float)(_frames - 1) * (width - Thumb);
        SettingsUI.SetOffsets(SettingsUI.Rect(_thumb), new float2(at, -TrackHeight * 0.5f), new float2(at + Thumb, TrackHeight * 0.5f));
    }
}
