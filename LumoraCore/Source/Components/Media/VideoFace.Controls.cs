// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Twitch;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

public sealed partial class VideoFace
{
    private const float Side = 22f;
    private const float Foot = 12f;
    private const float StartSize = 44f;
    private const float ButtonGap = 4f;
    private const float RowMiddle = Foot + StartSize * 0.5f;
    private const float LineMiddle = Foot + StartSize + 8f + 2.5f;
    private const float TimeSize = 15f;
    private const float TitleSize = 17f;
    private const float SiteSize = 13f;

    private Slot _shades = null!;
    private Slot _bar = null!;
    private Slot _line = null!;
    private Slot _start = null!;
    private Slot _sound = null!;
    private Button _picture = null!;
    private MediaVolume _volume = null!;
    private MediaTimeline _timeline = null!;
    private MediaButton _play = null!;
    private MediaButton _back = null!;
    private MediaButton _forward = null!;
    private MediaButton _loop = null!;
    private MediaButton _captions = null!;
    private MediaButton _chat = null!;
    private MediaButton _link = null!;
    private MediaButton _gear = null!;
    private MediaButton[] _right = null!;
    private ShadePanel _topShade = null!;
    private ShadePanel _footShade = null!;
    private Text _title = null!;
    private Text _site = null!;
    private Slot _live = null!;
    private Text _liveText = null!;
    private Text _now = null!;
    private Text _length = null!;
    private Slot _toLive = null!;
    private Text _toLiveText = null!;
    private string _barFor = string.Empty;
    private float _barNeeds;
    private bool _playing;
    private bool _keepsStart;
    private bool _may = true;

    private VideoProvider? Video => _player.Provider is { IsDestroyed: false } video ? video : null;

    private void BuildShades(Slot host)
    {
        var foot = SettingsUI.Child(host, "Foot", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, 170f));
        _footShade = foot.AttachComponent<ShadePanel>();
        _footShade.Bottom.Value = 0.82f;
        _controlsInk.Ink(_footShade.Color, color.Black);
        var top = SettingsUI.Child(host, "Top", new float2(0f, 1f), float2.One, new float2(0f, -96f), float2.Zero);
        _topShade = top.AttachComponent<ShadePanel>();
        _topShade.Top.Value = 0.74f;
        _controlsInk.Ink(_topShade.Color, color.Black);
    }

    private void BuildBar(Slot host)
    {
        _title = Words(host, "Title", TitleSize, MediaLook.Text, new float2(0f, 1f), strong: true);
        _site = Words(host, "Site", SiteSize, MediaLook.Text.WithAlpha(0.85f), new float2(0f, 1f));
        _live = SettingsUI.Child(host, "Live", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _controlsInk.Ink(SettingsUI.Panel(_live, color.Transparent, color.Transparent, 5f).Color, DashTheme.Negative);
        _liveText = SettingsUI.FillLabel(_live, "Text", _parts.Strong, 11.5f, color.White);
        _controlsInk.Ink(_liveText.Color, color.White);

        _back = Round(host, "Back", "back-10", 26f, () => Do(MediaPress.Back));
        _forward = Round(host, "Forward", "forward-10", 26f, () => Do(MediaPress.Forward));
        _now = Words(host, "Now", TimeSize, MediaLook.Text, float2.Zero, strong: true);
        _length = Words(host, "Length", TimeSize, MediaLook.Dim, float2.Zero);

        _toLive = SettingsUI.Child(host, "ToLive", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var chip = SettingsUI.Panel(_toLive, color.Transparent, color.White, 9f);
        _controlsInk.Ink(chip.Color, DashTheme.Negative.WithAlpha(0.22f));
        _controlsInk.Ink(chip.OutlineColor, DashTheme.Negative);
        var press = _toLive.AttachComponent<Button>();
        press.Clicked += (_, _) => BackToLive();
        press.HoverEntered += _ => _controlsInk.Ink(chip.Color, DashTheme.Negative.WithAlpha(0.4f));
        press.HoverExited += _ => _controlsInk.Ink(chip.Color, DashTheme.Negative.WithAlpha(0.22f));
        _toLiveText = SettingsUI.FillLabel(_toLive, "Text", _parts.Strong, 13f, MediaLook.Text);
        _controlsInk.Ink(_toLiveText.Color, MediaLook.Text);
        _toLive.ActiveSelf.Value = false;

        _loop = Round(host, "Loop", "refresh", 21f, () => Do(MediaPress.Loop));
        _captions = Round(host, "Subtitles", "subtitles", 24f, () => OpenCard(VideoOptionsPage.Subtitles));
        _chat = Round(host, "Chat", "chat", 21f, () => Do(MediaPress.Chat));
        _link = Round(host, "Link", "paste", 21f, ToggleSheet);
        _gear = Round(host, "Options", "settings", 22f, ToggleCard);
        _right = new[] { _gear, _link, _chat, _captions, _loop };
    }

    private Text Words(Slot host, string name, float size, in color ink, in float2 anchor, bool strong = false)
    {
        var text = SettingsUI.Label(host, name, strong ? _parts.Strong : _parts.Regular, size, ink, TextHorizontalAlignment.Left,
            anchor, anchor, float2.Zero, float2.Zero);
        text.HitTarget.Value = false;
        _controlsInk.Ink(text.Color, ink);
        return text;
    }

    private MediaButton Round(Slot host, string name, string icon, float size, Action press)
    {
        var slot = SettingsUI.Child(host, name, float2.Zero, float2.Zero, float2.Zero, new float2(MediaButton.Side, MediaButton.Side));
        return new MediaButton(_parts, _controlsInk, slot, icon, size, 11f, press);
    }

    private void BuildLine(Slot host)
    {
        var slot = SettingsUI.Child(host, "Line", float2.Zero, new float2(1f, 0f),
            new float2(Side + 4f, LineMiddle - MediaTimeline.Reach * 0.5f), new float2(-Side - 4f, LineMiddle + MediaTimeline.Reach * 0.5f));
        _timeline = new MediaTimeline(_parts, _controlsInk, slot, () => Video, Seek);
    }

    // separate because a paused player keeps it on screen when the rest fades
    private void BuildStart(Slot host)
    {
        var slot = SettingsUI.Child(host, "PlayPause", float2.Zero, float2.Zero, new float2(Side, Foot), new float2(Side + StartSize, Foot + StartSize));
        _play = new MediaButton(_parts, _startInk, slot, "media-play", 24f, StartSize * 0.5f, () => Do(MediaPress.PlayPause), solid: true);
    }

    private void Seek(float share)
    {
        _player.SeekTo(share);
        Refresh();
    }

    private void BackToLive()
    {
        Video?.Reload();
        Look();
        Refresh();
    }

    private static void PutAt(Slot slot, float left, float middle, float width, float height)
        => SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(left, middle - height * 0.5f), new float2(left + width, middle + height * 0.5f));

    private static void PutText(Text text, float left, float middle, float width, float height) => PutAt(text.Slot, left, middle, width, height);

    private float Wide(string words, float size, bool strong) => MathF.Ceiling(_parts.Width(words, size, strong)) + 2f;

    // measured with zeros so the row doesnt shift every second
    private float TimeWide(string time, bool strong)
    {
        var digits = time.ToCharArray();
        for (int i = 0; i < digits.Length; i++)
        {
            if (char.IsDigit(digits[i]))
                digits[i] = '0';
        }
        return Wide(new string(digits), TimeSize, strong);
    }

    private void LayBar()
    {
        float radius = _width * MediaLook.CornerShare;
        if (_topShade.CornerRadius.Value != radius)
        {
            _topShade.CornerRadius.Value = radius;
            _footShade.CornerRadius.Value = radius;
        }

        string site = _site.Content.Value ?? string.Empty;
        float siteWide = site.Length > 0 ? Wide(site, SiteSize, false) : 0f;
        float liveWide = _live.ActiveSelf.Value ? Wide(_liveText.Content.Value ?? string.Empty, 11.5f, true) + 14f : 0f;
        float after = (siteWide > 0f ? siteWide + 10f : 0f) + (liveWide > 0f ? liveWide + 10f : 0f);
        float room = (Card?.TitleRoom(_height - 44f) ?? _width) - 48f;
        // next to an open card the site name goes before the title gets cut
        Show(_site.Slot, room - after > 160f || siteWide <= 0f);
        if (!_site.Slot.ActiveSelf.Value)
            after -= siteWide + 10f;
        float titleWide = MathF.Min(Wide(_title.Content.Value ?? string.Empty, TitleSize, true), MathF.Max(40f, room - after));
        float x = 24f;
        PutText(_title, x, -28f, titleWide, 26f);
        x += titleWide + 10f;
        if (siteWide > 0f && _site.Slot.ActiveSelf.Value)
        {
            PutText(_site, x, -27f, siteWide, 20f);
            x += siteWide + 10f;
        }
        PutAt(_live, x, -27.5f, liveWide, 18f);

        x = Side + StartSize + ButtonGap;
        float half = MediaButton.Side;
        if (_back.Slot.ActiveSelf.Value)
        {
            PutAt(_back.Slot, x, RowMiddle, half, half);
            x += half + ButtonGap;
            PutAt(_forward.Slot, x, RowMiddle, half, half);
            x += half + ButtonGap;
        }
        x += 8f;
        if (_now.Slot.ActiveSelf.Value)
        {
            float now = TimeWide(_now.Content.Value ?? string.Empty, true), length = TimeWide(_length.Content.Value ?? string.Empty, false);
            PutText(_now, x, RowMiddle, now, 24f);
            x += now + 3f;
            PutText(_length, x, RowMiddle, length, 24f);
            x += length;
        }
        if (_toLive.ActiveSelf.Value)
        {
            float wide = Wide(_toLiveText.Content.Value ?? string.Empty, 13f, true) + 22f;
            PutAt(_toLive, x, RowMiddle, wide, 30f);
            x += wide;
        }
        float right = Side;
        foreach (var button in _right)
        {
            if (!button.Slot.ActiveSelf.Value)
                continue;
            PutAt(button.Slot, _width - right - half, RowMiddle, half, half);
            right += half + ButtonGap;
        }
        _barNeeds = x + right + 8f;
    }

    private void LaySound()
    {
        float foot = LineMiddle + MediaTimeline.Reach * 0.5f + 8f;
        float room = _height - foot - 44f;
        float tall = System.Math.Clamp(room, MediaVolume.LeastHeight, MediaVolume.Height);
        float top = System.Math.Clamp((_height - tall) * 0.43f, 44f, MathF.Max(44f, _height - foot - tall));
        _volume.Fit(top, tall);
    }

    private void Refresh()
    {
        var video = Video;
        if (video == null)
            return;
        _parts.Measure();
        bool live = video.IsStreaming;
        bool has = video.URL.Value != null;
        double length = video.ClipLength;
        _may = _player.MayDrive;
        string refused = _may ? string.Empty : "\n" + MediaLocale.Refused.Resolve();

        Say(_title, has ? _player.ShownTitle(out _) : string.Empty);
        _player.ShownTitle(out string site);
        Say(_site, has ? site : string.Empty);
        Say(_liveText, MediaLocale.Live.Resolve());
        Show(_live, live);

        bool runs = _runs && !live;
        Show(_start, _runs);
        Show(_back.Slot, runs);
        Show(_forward.Slot, runs);
        Show(_now.Slot, runs);
        Show(_length.Slot, runs);
        double behind = video.BehindLive;
        Show(_toLive, live && behind >= 2.0);
        if (_toLive.ActiveSelf.Value)
        {
            Say(_toLiveText, MediaLocale.BackToLive.Resolve());
            Tip(_toLive.GetComponent<Button>()!, MediaLocale.BehindLive(MediaLook.Time(behind)).Resolve());
        }
        double at = _timeline.Dragged >= 0f && length > 0.0 ? _timeline.Dragged * length : video.Position;
        Say(_now, MediaLook.Time(at));
        Say(_length, "/ " + MediaLook.Time(length > 0.0 ? length : 0.0));
        _back.Tip(MediaLocale.Back(10).Resolve() + refused);
        _back.Show(false, _may);
        _forward.Tip(MediaLocale.Forward(10).Resolve() + refused);
        _forward.Show(false, _may);
        RefreshStart(refused);

        bool loop = video.Loop;
        Show(_loop.Slot, runs);
        _loop.Tip((loop ? MediaLocale.LoopOn : MediaLocale.Loop).Resolve() + refused);
        _loop.Show(loop, _may);
        Show(_captions.Slot, _runs);
        bool some = video.Tracks.SubtitleTracks.Count > 0;
        _captions.Tip((some ? MediaLocale.Subtitles : MediaLocale.NoSubtitles).Resolve());
        _captions.Show(some && (video.Tracks.CurrentSubtitle >= 0 || video.ChosenSubtitle != null), some);
        Show(_chat.Slot, TwitchChat.ChannelFromUrl(video.URL.Value).Length > 0);
        _chat.Tip(MediaLocale.Chat.Resolve() + refused);
        _chat.Show(_player.ShowChat.Value, _may);
        Show(_link.Slot, has);
        _link.Tip(MediaLocale.PasteLink.Resolve() + refused);
        _link.Show(SheetOpen, _may);
        _gear.Tip(MediaLocale.Options.Resolve());
        _gear.Show(CardOpen);

        Show(_line, runs && length > 0.0);
        _timeline.Refresh(_may, video.LoadedShare);
        Show(_volume.Slot, _player.AudioOutput.Target is { IsDestroyed: false });
        _volume.ShowName(!CardOpen);
        _volume.Refresh();
        _card?.Refresh();
        _sheetField?.Lay();

        // only laid out again when a part changed width, appeared or went
        string bar = string.Concat(_title.Content.Value, "\n", site, "\n", TimeWide(_now.Content.Value ?? string.Empty, true).ToString(), _length.Content.Value,
            (live ? "l" : "-") + (_toLive.ActiveSelf.Value ? "b" : "-") + (runs ? "r" : "-") + (has ? "h" : "-") + (_chat.Slot.ActiveSelf.Value ? "c" : "-")
            + (Card?.TitleRoom(_height - 44f) ?? 0f) + _parts.Generation + _liveText.Content.Value + _toLiveText.Content.Value);
        if (bar == _barFor)
            return;
        _barFor = bar;
        LayBar();
        if (_barNeeds > _width + 0.5f)
            FitScreen(0f);
    }

    private void RefreshStart(string refused)
    {
        _play.Draw(_playing ? "media-pause" : "media-play");
        _play.Tip((_playing ? MediaLocale.Pause : MediaLocale.Play).Resolve() + refused);
        _play.Show(false, _may);
    }

    private static void Say(Text text, string words)
    {
        if (text.Content.Value != words)
            text.Content.Value = words;
    }

    private static void Tip(PointerElement element, string words)
    {
        if (element.Tip.Value != words)
            element.Tip.Value = words;
    }

    private static void Show(Slot slot, bool show)
    {
        if (slot.ActiveSelf.Value != show)
            slot.ActiveSelf.Value = show;
    }

    private void ShowLayers()
    {
        bool controls = _controlsInk.Shown > 0f;
        Show(_shades, controls && !_bare);
        Show(_bar, controls);
        Show(_sound, controls);
        if (!controls)
            Show(_line, false);
        Show(_start, _startInk.Shown > 0f && _runs);
    }
}
