// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;

namespace Lumora.Core.Components.Media;

// the middle of the screen, shown without pointing too. empty, loading, failed and audio only
public sealed partial class VideoFace
{
    private enum MiddleKind : byte
    {
        None,
        Empty,
        Loading,
        Failed,
        AudioOnly,
    }

    private const float SpinPerSecond = 300f;
    private const float SpinEvery = 1f / 30f;

    private Slot _middle = null!;
    private RoundedPanel _ground = null!;
    private Image _mark = null!;
    private Text _big = null!;
    private Text _small = null!;
    private Slot _ringSlot = null!;
    private ArcSegment _ring = null!;
    private Slot _emptyField = null!;
    private MediaLinkField _emptyLink = null!;
    private Slot _again = null!;
    private Text _againText = null!;
    private MiddleKind _middleKind;
    private string _middleFor = string.Empty;
    private bool _has;
    private bool _runs;
    private bool _bare;
    private float _spin;
    private float _spinWait;
    private Slot? _sheet;
    private MediaLinkField? _sheetField;

    private bool SheetOpen => _sheet is { IsDestroyed: false };

    private bool Typing => _emptyLink.Typing || _sheetField is { Typing: true };

    private void BuildMiddle(Slot host)
    {
        _middle = host;
        _ground = SettingsUI.Panel(SettingsUI.Fill(host, "Ground"), color.Transparent, color.Transparent, 0f);
        _middleInk.Ink(_ground.Color, MediaLook.Dark);
        _mark = _parts.Icon(host, "media-play", MediaLook.Mark, 54f);
        _mark.HitTarget.Value = false;
        _big = Centred(host, "Big", 24f, MediaLook.Text, strong: true);
        _small = Centred(host, "Small", 16f, MediaLook.Dim);

        _ringSlot = SettingsUI.Child(host, "Ring", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-26f, 22f), new float2(26f, 74f));
        _ringSlot.AttachComponent<DrawBatchRoot>();
        _ring = _ringSlot.AttachComponent<ArcSegment>();
        _ring.InnerRadius.Value = 20f;
        _ring.OuterRadius.Value = 24f;
        _ring.CornerRadius.Value = 2f;
        _ring.OutlineThickness.Value = 0f;
        _ring.EdgeSoftness.Value = 0.6f;
        _ring.ArcLength.Value = 270f;
        _ring.HitTarget.Value = false;
        _middleInk.Ink(_ring.Tint, MediaLook.Text.WithAlpha(0.8f));

        _emptyField = SettingsUI.Child(host, "FirstLink", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        _emptyLink = new MediaLinkField(_parts, _middleInk, _emptyField, TakeLink);

        _again = SettingsUI.Child(host, "Again", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        var plate = SettingsUI.Panel(_again, color.Transparent, color.Transparent, 12f);
        _middleInk.Ink(plate.Color, DashTheme.Accent);
        var press = _again.AttachComponent<Button>();
        press.Clicked += (_, _) =>
        {
            Video?.Reload();
            Look();
        };
        press.HoverEntered += _ => _middleInk.Ink(plate.Color, DashTheme.AccentHover);
        press.HoverExited += _ => _middleInk.Ink(plate.Color, DashTheme.Accent);
        _againText = SettingsUI.FillLabel(_again, "Text", _parts.Strong, 17f, color.White);
        _middleInk.Ink(_againText.Color, color.White);
    }

    private Text Centred(Slot host, string name, float size, in color ink, bool strong = false)
    {
        var text = SettingsUI.Label(host, name, strong ? _parts.Strong : _parts.Regular, size, ink, TextHorizontalAlignment.Center,
            new float2(0f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        text.WordWrap.Value = true;
        text.HitTarget.Value = false;
        _middleInk.Ink(text.Color, ink);
        return text;
    }

    private bool TakeLink(string words)
    {
        if (VideoPlayer.ParseSource(words) == null)
            return false;
        if (_player.PlayLink(words))
            CloseSheet();
        Look();
        return true;
    }

    // reads the players state, runs while nobody points too
    private void Look()
    {
        var video = Video;
        bool has = video?.URL.Value != null;
        string error = video?.LoadError.Value ?? string.Empty;
        var asset = video?.Asset;
        bool ready = asset is { IsReady: true };
        bool picture = ready && asset!.VideoWidth > 0 && asset.VideoHeight > 0;
        _has = has;
        _playing = video is { IsPlaying: true };
        _runs = has && ready && error.Length == 0;
        _keepsStart = _runs && !_playing;

        string big = string.Empty, small = string.Empty;
        var kind = MiddleKind.None;
        if (video == null || !has)
        {
            kind = MiddleKind.Empty;
            big = MediaLocale.Nothing.Resolve();
            small = MediaLocale.NothingHint.Resolve();
        }
        else if (error.Length > 0)
        {
            kind = MiddleKind.Failed;
            big = MediaLocale.CantPlay(error).Resolve();
        }
        else if (video.IsLoadPending || video.Looking != VideoLookup.None)
        {
            kind = MiddleKind.Loading;
            big = MediaLocale.Loading.Resolve();
            small = (video.Looking switch
            {
                VideoLookup.Link => MediaLocale.StepLink,
                VideoLookup.File => MediaLocale.StepFile,
                _ => MediaLocale.StepOpen,
            }).Resolve();
        }
        else if (!picture)
        {
            kind = MiddleKind.AudioOnly;
            big = MediaLocale.AudioOnly.Resolve();
        }
        string shown = $"{(int)kind}\n{big}\n{small}\n{picture}\n{_parts.Generation}";
        if (shown == _middleFor)
            return;
        _middleFor = shown;
        _middleKind = kind;
        Say(_big, big);
        Say(_small, small);
        Say(_againText, MediaLocale.TryAgain.Resolve());
        // while the next link loads the last video keeps playing under the ring
        _bare = !picture || kind == MiddleKind.Failed;
        Show(_ground.Slot, _bare);
        _emptyLink.Lay();
        if (kind != MiddleKind.Empty && _emptyLink.Typing)
            _emptyLink.Input.Cancel();
        LayMiddle();
        RefreshStart(string.Empty);
    }

    private void LayMiddle()
    {
        float radius = _width * MediaLook.CornerShare;
        if (_ground.CornerRadius.Value != radius)
            _ground.CornerRadius.Value = radius;
        // leaves the right edge free for the volume
        float room = MathF.Min(_width - 184f, 600f);
        Show(_middle, _middleKind != MiddleKind.None);
        Show(_mark.Slot, _middleKind is MiddleKind.Empty or MiddleKind.AudioOnly or MiddleKind.Failed);
        Show(_big.Slot, _middleKind != MiddleKind.None);
        Show(_small.Slot, _small.Content.Value?.Length > 0);
        Show(_ringSlot, _middleKind == MiddleKind.Loading);
        Show(_emptyField, _middleKind == MiddleKind.Empty);
        Show(_again, _middleKind == MiddleKind.Failed);
        _parts.Draw(_mark, _middleKind switch { MiddleKind.AudioOnly => "volume", MiddleKind.Failed => "alert", _ => "media-play" });

        bool fails = _middleKind == MiddleKind.Failed;
        float bigSize = fails ? 18f : _middleKind == MiddleKind.Loading ? 17f : 24f;
        if (_big.Size.Value != bigSize)
            _big.Size.Value = bigSize;
        float words = _width - 60f;
        float big = fails ? MathF.Min(_parts.Height(_big.Content.Value ?? string.Empty, bigSize, words, strong: true), _height - 170f) : 30f;
        float small = _parts.Height(_small.Content.Value ?? string.Empty, 16f, words);
        float x = -room * 0.5f;
        // top of the icon, chosen so the whole group is centred
        float y = _middleKind switch { MiddleKind.Empty => 102f, MiddleKind.Failed => (54f + 14f + big + 18f + 44f) * 0.5f, MiddleKind.Loading => 74f, _ => 50f };
        var mark = SettingsUI.Rect(_mark.Slot);
        SettingsUI.SetOffsets(mark, new float2(-27f, y - 54f), new float2(27f, y));
        float at = y - 54f - 14f;
        Band(_big.Slot, at, big);
        at -= big + 6f;
        Band(_small.Slot, at, small);
        if (_middleKind == MiddleKind.Empty)
            SettingsUI.SetOffsets(SettingsUI.Rect(_emptyField), new float2(x, at - small - 20f - MediaLinkField.Height), new float2(x + room, at - small - 20f));
        float again = Wide(_againText.Content.Value ?? string.Empty, 17f, true) + 48f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_again), new float2(-again * 0.5f, at - 12f - 44f), new float2(again * 0.5f, at - 12f));
    }

    private static void Band(Slot slot, float top, float height)
        => SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(30f, top - height), new float2(-30f, top));

    private void Spin(float delta)
    {
        if (_middleKind != MiddleKind.Loading)
            return;
        _spin = (_spin - delta * SpinPerSecond) % 360f;
        _spinWait -= delta;
        if (_spinWait > 0f)
            return;
        _spinWait = SpinEvery;
        _ring.AngleStart.Value = _spin;
    }

    private void ToggleSheet()
    {
        if (SheetOpen)
        {
            CloseSheet();
            Refresh();
            return;
        }
        if (!_may)
        {
            MediaRights.Tell(World);
            return;
        }
        CloseCard();
        _sheet = Layer("Sheet");
        float wide = MathF.Min(_width - 40f, 640f);
        var card = SettingsUI.Child(_sheet, "Card", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-wide * 0.5f, -57f), new float2(wide * 0.5f, 57f));
        var plate = SettingsUI.Panel(card, color.Transparent, color.White, 18f);
        _controlsInk.Ink(plate.Color, MediaLook.Card);
        _controlsInk.Ink(plate.OutlineColor, MediaLook.CardRim);
        card.AttachComponent<PointerBlocker>();
        var hint = SettingsUI.Label(card, "Hint", _parts.Regular, 14f, MediaLook.Dim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(22f, -36f), new float2(-22f, -12f));
        hint.Content.Value = MediaLocale.NothingHint.Resolve();
        hint.HitTarget.Value = false;
        _controlsInk.Ink(hint.Color, MediaLook.Dim);
        var host = SettingsUI.Child(card, "Link", float2.Zero, new float2(1f, 0f), new float2(20f, 20f), new float2(-20f, 20f + MediaLinkField.Height));
        _sheetField = new MediaLinkField(_parts, _controlsInk, host, TakeLink, hint, MediaLocale.NothingHint);
        Refresh();
    }

    private void CloseSheet()
    {
        if (_sheetField is { Typing: true } field)
            field.Input.Cancel();
        _sheetField = null;
        _sheet?.Destroy();
        _sheet = null;
    }
}
