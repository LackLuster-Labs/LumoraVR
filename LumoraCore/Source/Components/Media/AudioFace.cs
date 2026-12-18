// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// the audio players controls, a local slot every machine builds for itself like VideoFace
[ComponentCategory("Hidden")]
public sealed class AudioFace : Component
{
    public const float Width = 640f;
    public const float Height = 222f;
    public const float Corner = 18f;

    private const float Side = 18f;
    private const float Foot = 14f;
    private const float StartSize = 44f;
    private const float RowMiddle = Foot + StartSize * 0.5f;
    private const float LineMiddle = Foot + StartSize + 17f;
    private const float RightEnd = Width - Side - MediaVolume.Width - 14f;

    // where the waveform goes, canvas units from the middle of the card
    public static readonly Rect Trace = new(-Width * 0.5f + Side + 4f, -Height * 0.5f + LineMiddle + 16f, RightEnd - Side - 8f, Height - LineMiddle - 16f - 52f);

    private AudioPlayer _player = null!;
    private BoardParts _parts = null!;
    private readonly MediaPaint _ink = new();
    private MediaVolume _volume = null!;
    private MediaTimeline _timeline = null!;
    private MediaButton _play = null!;
    private MediaButton _back = null!;
    private MediaButton _forward = null!;
    private MediaButton _around = null!;
    private MediaButton _stop = null!;
    private MediaButton _loop = null!;
    private Text _title = null!;
    private Text _state = null!;
    private Text _error = null!;
    private Text _now = null!;
    private Text _length = null!;
    private int _laid = -2;

    internal static AudioFace Make(AudioPlayer player)
    {
        var slot = player.Slot.AddLocalSlot("Card");
        slot.Persistent.Value = false;
        var face = slot.AttachComponent<AudioFace>();
        face._player = player;
        face.Build();
        return face;
    }

    private void Build()
    {
        var root = Slot.GetOrAttachComponent<RectTransform>();
        SettingsUI.SetAnchors(root, new float2(0.5f, 0.5f), new float2(0.5f, 0.5f));
        SettingsUI.SetOffsets(root, new float2(-Width, -Height) * 0.5f, new float2(Width, Height) * 0.5f);
        var canvas = Slot.AttachComponent<Canvas>();
        canvas.OpaqueBehind = true;
        _parts = new BoardParts(Slot.AddSlot("Fonts"));
        Slot.AttachComponent<MediaWheel>().Turned = (_, axis) => _volume.Turn(axis.y);
        SettingsUI.Panel(Slot, color.Transparent, MediaLook.CardRim, Corner);

        var host = Layer("Row");
        _title = Words(host, "Title", 17f, MediaLook.Text, strong: true);
        _state = Words(host, "State", 12.5f, MediaLook.Dim, strong: true);
        _state.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
        _error = Words(host, "Error", 14f, DashTheme.Negative);
        _error.WordWrap.Value = true;
        _error.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _now = Words(host, "Now", 15f, MediaLook.Text, strong: true);
        _length = Words(host, "Length", 15f, MediaLook.Dim);

        _play = new MediaButton(_parts, _ink, Spot(host, "PlayPause", Side, StartSize), "media-play", 24f, StartSize * 0.5f, () => Do(MediaPress.PlayPause), solid: true);
        _back = Round(host, "Back", "back-5", 26f, Side + StartSize + 4f, MediaPress.Back);
        _forward = Round(host, "Forward", "forward-5", 26f, Side + StartSize + 48f, MediaPress.Forward);
        _loop = Round(host, "Loop", "refresh", 21f, RightEnd - 128f, MediaPress.Loop);
        _stop = Round(host, "Stop", "media-stop", 24f, RightEnd - 84f, MediaPress.Stop);
        _around = Round(host, "Around", "location", 21f, RightEnd - 40f, MediaPress.AllAround);

        var line = Layer("Timeline");
        _timeline = new MediaTimeline(_parts, _ink, SettingsUI.Child(line, "Line", float2.Zero, float2.Zero,
            new float2(Side + 4f, LineMiddle - MediaTimeline.Reach * 0.5f), new float2(RightEnd - 4f, LineMiddle + MediaTimeline.Reach * 0.5f)),
            () => _player.Transport, share => _player.SeekTo(share));
        _volume = new MediaVolume(_player, () => _player.AudioOutput.Target, _parts, _ink, Layer("Sound"), Side, 9f);
        _volume.Fit(9f, Height - 18f);
        _volume.ShowName(false);
        Refresh();
    }

    private Slot Layer(string name)
    {
        var slot = SettingsUI.Fill(Slot, name);
        slot.AttachComponent<DrawBatchRoot>();
        return slot;
    }

    private static Slot Spot(Slot host, string name, float x, float size)
        => SettingsUI.Child(host, name, float2.Zero, float2.Zero, new float2(x, RowMiddle - size * 0.5f), new float2(x + size, RowMiddle + size * 0.5f));

    private MediaButton Round(Slot host, string name, string icon, float size, float x, MediaPress press)
        => new(_parts, _ink, Spot(host, name, x, MediaButton.Side), icon, size, 11f, () => Do(press));

    private Text Words(Slot host, string name, float size, in color ink, bool strong = false)
    {
        var text = SettingsUI.Label(host, name, strong ? _parts.Strong : _parts.Regular, size, ink, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        text.HitTarget.Value = false;
        return text;
    }

    private void Do(MediaPress press)
    {
        _player.Press(press);
        Refresh();
    }

    internal void Refresh()
    {
        if (Slot is not { IsDestroyed: false, IsActive: true })
            return;
        bool may = _player.MayDrive;
        string refused = may ? string.Empty : "\n" + MediaLocale.Refused.Resolve();
        var clip = _player.Provider;
        string? error = _player.Transport?.LoadError;
        bool failed = !string.IsNullOrEmpty(error);
        Say(_title, _player.ShownTitle());
        Say(_state, failed ? MediaLocale.CantPlayBadge.Resolve() : clip is { IsLoadPending: true } ? MediaLocale.Loading.Resolve() : string.Empty);
        Ink(_state, failed ? DashTheme.Negative : MediaLook.Dim);
        Say(_error, failed ? MediaLocale.CantPlay(error!).Resolve() : string.Empty);

        bool playing = _player.IsPlaying;
        _play.Draw(playing ? "media-pause" : "media-play");
        _play.Tip((playing ? MediaLocale.Pause : MediaLocale.Play).Resolve() + refused);
        _play.Show(false, may);
        _back.Tip(MediaLocale.Back(5).Resolve() + refused);
        _back.Show(false, may);
        _forward.Tip(MediaLocale.Forward(5).Resolve() + refused);
        _forward.Show(false, may);
        bool loop = _player.Loop;
        _loop.Tip((loop ? MediaLocale.LoopOn : MediaLocale.Loop).Resolve() + refused);
        _loop.Show(loop, may);
        _stop.Tip(MediaLocale.StopTip.Resolve() + refused);
        _stop.Show(false, may);
        bool here = _player.AudioOutput.Target is { IsDestroyed: false, Spatialize.Value: true };
        _around.Tip((here ? MediaLocale.FromHere : MediaLocale.AroundHint).Resolve() + refused);
        _around.Show(here, may);

        double length = _player.ClipLength;
        Say(_now, MediaLook.Time(length <= 0.0 ? 0.0 : _timeline.Dragged >= 0f ? _timeline.Dragged * length : _player.Position));
        Say(_length, "/ " + MediaLook.Time(length > 0.0 ? length : 0.0));
        _timeline.Refresh(may, clip?.Asset != null ? 1f : -1f);
        _volume.Refresh();
        Lay();
    }

    private void Lay()
    {
        _parts.Measure();
        int shape = HashCode.Combine(_parts.Generation, _now.Content.Value?.Length, _length.Content.Value, _state.Content.Value);
        if (shape == _laid)
            return;
        _laid = shape;
        float state = _state.Content.Value is { Length: > 0 } words ? MathF.Ceiling(_parts.Width(words, 12.5f, strong: true)) + 2f : 0f;
        Put(_title, Side + 4f, Height - 30f, RightEnd - Side - 8f - (state > 0f ? state + 12f : 0f), 26f);
        Put(_state, RightEnd - 4f - state, Height - 30f, state, 20f);
        Put(_error, Side + 4f, Height - 72f, RightEnd - Side - 8f, 44f);
        float x = Side + StartSize + 48f + MediaButton.Side + 12f;
        string widest = _now.Content.Value?.Length > 4 ? new string('0', _now.Content.Value.Length - 1) + ":" : "0:00";
        float now = MathF.Ceiling(_parts.Width(widest, 15f, strong: true)) + 2f;
        Put(_now, x, RowMiddle, now, 24f);
        Put(_length, x + now + 3f, RowMiddle, MathF.Ceiling(_parts.Width(_length.Content.Value ?? string.Empty, 15f)) + 2f, 24f);
    }

    private static void Put(Text text, float left, float middle, float width, float height)
        => SettingsUI.SetOffsets(SettingsUI.Rect(text.Slot), new float2(left, middle - height * 0.5f), new float2(left + width, middle + height * 0.5f));

    private static void Say(Text text, string words)
    {
        if (text.Content.Value != words)
            text.Content.Value = words;
    }

    private static void Ink(Text text, in color ink)
    {
        if (!text.Color.Value.Equals(ink))
            text.Color.Value = ink;
    }
}
