// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;

namespace Lumora.Core.Components.Media;

// Just for me is AudioOutput.LocalGain, lasts till the world closes and is never sent or saved. For everyone is the synced
// Volume and the two multiply - xlinka
internal sealed class MediaVolume
{
    public const float Width = 52f;
    public const float Height = 236f;
    public const float LeastHeight = 186f;
    private const float Inner = Width - 12f;
    private const float Segment = 32f;
    private const float LowSegment = 28f;
    private const float KnobSize = 20f;
    private const float NotchStep = 0.05f;

    public readonly Slot Slot;

    private readonly Component _player;
    private readonly Func<WorldAudioOutput?> _output;
    private readonly BoardParts _parts;
    private readonly MediaPaint _paint;
    private readonly Side _mine;
    private readonly Side _room;
    private readonly Slider _slider;
    private readonly RoundedPanel _track;
    private readonly RoundedPanel _fill;
    private readonly RoundedPanel _knob;
    private readonly Text _number;
    private readonly MediaButton _speaker;
    private readonly Slot _seat;
    private readonly Slot _travel;
    private readonly Slot _name;
    private readonly RoundedPanel _namePlate;
    private readonly Text _nameText;
    private readonly Text _why;
    private float _mineBefore = 1f;
    private float _roomBefore = 0.7f;
    private bool _may = true;
    private bool _writing;
    private string? _told;

    public bool ForRoom { get; private set; }
    public bool Held => _slider.Pushed.Value;

    private sealed class Side
    {
        public required Button Button;
        public required RoundedPanel Plate;
        public required Image Icon;
        public bool Over;
    }

    // right and top count from the hosts upper right corner
    public MediaVolume(Component player, Func<WorldAudioOutput?> output, BoardParts parts, MediaPaint paint, Slot host, float right, float top)
    {
        _player = player;
        _output = output;
        _parts = parts;
        _paint = paint;
        Slot = SettingsUI.Child(host, "Volume", new float2(1f, 1f), new float2(1f, 1f), new float2(-right - Width, -top - Height), new float2(-right, -top));
        var plate = SettingsUI.Panel(Slot, color.Transparent, color.White, 15f);
        paint.Ink(plate.Color, MediaLook.Pill);
        paint.Ink(plate.OutlineColor, MediaLook.Rim);
        Slot.AttachComponent<PointerBlocker>();

        var seat = _seat = BoardParts.Box(Slot, "Switch", 6f, 6f, Inner, Segment * 2f);
        paint.Ink(SettingsUI.Panel(seat, color.Transparent, color.Transparent, 11f).Color, MediaLook.Seat);
        _mine = MakeSide(seat, "Mine", "avatar", 0f, () => Switch(false));
        _room = MakeSide(seat, "Room", "groups", Segment, () => Switch(true));

        var travel = _travel = SettingsUI.Child(Slot, "Level", float2.Zero, float2.One, float2.Zero, float2.Zero);
        _slider = travel.AttachComponent<Slider>();
        _slider.Direction.Value = LayoutDirection.Vertical;
        _slider.HandleBias.Value = new float2(0.5f, 0f);
        _slider.HitOutset.Value = 8f;
        var line = SettingsUI.Child(travel, "Track", new float2(0.5f, 0f), new float2(0.5f, 1f), new float2(-4f, -KnobSize * 0.5f), new float2(4f, KnobSize * 0.5f));
        _track = SettingsUI.Panel(line, color.Transparent, color.Transparent, 4f);
        paint.Ink(_track.Color, MediaLook.Track);
        var reach = SettingsUI.Child(travel, "Reach", new float2(0.5f, 0f), new float2(0.5f, 1f), new float2(-4f, 0f), new float2(4f, 0f));
        var filled = SettingsUI.Child(reach, "Fill", float2.Zero, float2.One, new float2(0f, -KnobSize * 0.5f), float2.Zero);
        _fill = SettingsUI.Panel(filled, color.Transparent, color.Transparent, 4f);
        _slider.FillMaxAnchor.DriveTarget(SettingsUI.Rect(filled).AnchorMax);
        var knob = SettingsUI.Child(travel, "Knob", new float2(0.5f, 0f), new float2(0.5f, 0f),
            new float2(-KnobSize, -KnobSize) * 0.5f, new float2(KnobSize, KnobSize) * 0.5f);
        _knob = SettingsUI.Panel(knob, color.Transparent, color.White, KnobSize * 0.5f);
        _knob.OutlineThickness.Value = 5f;
        paint.Ink(_knob.Color, color.White);
        _slider.HandleMinAnchor.DriveTarget(SettingsUI.Rect(knob).AnchorMin);
        _slider.HandleMaxAnchor.DriveTarget(SettingsUI.Rect(knob).AnchorMax);
        _slider.ValueChanged += (_, value) =>
        {
            if (!_writing)
                SetLevel(value);
        };

        _number = SettingsUI.Label(Slot, "Number", parts.Strong, 12.5f, MediaLook.Text, TextHorizontalAlignment.Center,
            float2.Zero, new float2(1f, 0f), float2.Zero, float2.Zero);
        _number.HitTarget.Value = false;
        paint.Ink(_number.Color, MediaLook.Text);
        var mute = SettingsUI.Child(Slot, "Mute", float2.Zero, new float2(1f, 0f), new float2(6f, 5f), new float2(-6f, 35f));
        _speaker = new MediaButton(parts, paint, mute, "volume", 21f, 9f, ToggleMute);

        _name = SettingsUI.Child(Slot, "Name", new float2(0f, 1f), new float2(0f, 1f), new float2(-110f, -38f), new float2(-10f, -8f));
        _namePlate = SettingsUI.Panel(_name, color.Transparent, color.White, 9f);
        paint.Ink(_namePlate.Color, MediaLook.Pill);
        _nameText = parts.Label(_name, "Text", 13f, MediaLook.Text, 10f, 6f, 80f, 18f, strong: true, shrink: false);
        _why = parts.Words(_name, "Why", 12f, MediaLook.Dim, 10f, 26f, 180f, 30f);
        paint.Ink(_why.Color, MediaLook.Dim);
        Fit(top, Height);
    }

    private Side MakeSide(Slot seat, string name, string icon, float top, Action press)
    {
        var slot = BoardParts.Box(seat, name, 0f, top, Inner, Segment);
        var side = new Side
        {
            Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 9f),
            Button = slot.AttachComponent<Button>(),
            Icon = _parts.Icon(slot, icon, MediaLook.Text, 18f),
        };
        side.Icon.HitTarget.Value = false;
        side.Button.Clicked += (_, _) => press();
        side.Button.HoverEntered += _ => { side.Over = true; Paint(); };
        side.Button.HoverExited += _ => { side.Over = false; Paint(); };
        return side;
    }

    private void Switch(bool room)
    {
        ForRoom = room;
        Refresh();
    }

    private static float Travel(float gain) => MathF.Sqrt(System.Math.Clamp(gain, 0f, 1f));

    private float Level(WorldAudioOutput output) => Travel(ForRoom ? output.Volume.Value : output.LocalGain);

    private void SetLevel(float travel)
    {
        if (_output() is not { IsDestroyed: false } output)
            return;
        travel = System.Math.Clamp(travel, 0f, 1f);
        if (!ForRoom)
            output.LocalGain = travel * travel;
        else if (!_may)
            MediaRights.Tell(_player.World);
        else
            MediaRights.Do(_player, () => output.Volume.Value = travel * travel);
        Refresh();
    }

    public bool Turn(float notches)
    {
        if (_output() is not { IsDestroyed: false } output || notches == 0f || ForRoom && !_may)
            return false;
        SetLevel(Level(output) + notches * NotchStep);
        return true;
    }

    private void ToggleMute()
    {
        if (_output() is not { IsDestroyed: false } output)
            return;
        float level = Level(output);
        ref float before = ref ForRoom ? ref _roomBefore : ref _mineBefore;
        if (level > 0f)
            before = level;
        SetLevel(level > 0f ? 0f : before);
    }

    // under full height the gaps shrink first so the slider stays long enough to hit
    public void Fit(float top, float height)
    {
        bool low = height < Height;
        float segment = low ? LowSegment : Segment;
        SettingsUI.Place(_seat, 6f, 6f, Inner, segment * 2f);
        SettingsUI.Place(_mine.Button.Slot, 0f, 0f, Inner, segment);
        SettingsUI.Place(_room.Button.Slot, 0f, segment, Inner, segment);
        float number = low ? 33f : 38f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_number.Slot), new float2(0f, number), new float2(0f, number + 16f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_travel), new float2(6f, number + 16f + (low ? 4f : 8f) + KnobSize * 0.5f),
            new float2(-6f, -(6f + segment * 2f + (low ? 9f : 14f) + KnobSize * 0.5f)));
        var rect = SettingsUI.Rect(Slot);
        SettingsUI.SetOffsets(rect, new float2(rect.OffsetMin.Value.x, -top - height), new float2(rect.OffsetMax.Value.x, -top));
    }

    public void ShowName(bool show)
    {
        if (_name.ActiveSelf.Value != show)
            _name.ActiveSelf.Value = show;
    }

    public void Refresh()
    {
        if (Slot.IsDestroyed || _output() is not { IsDestroyed: false } output)
            return;
        _may = !ForRoom || MediaRights.May(_player, output.Volume);
        float level = Level(output);
        if (!Held && MathF.Abs(_slider.Value.Value - level) > 0.002f)
        {
            _writing = true;
            _slider.Value.Value = level;
            _writing = false;
        }
        Say(_number, MathF.Round(level * 100f).ToString("0"));
        _speaker.Draw(level > 0f ? "volume" : "volume-off");
        _speaker.Tip((level > 0f ? ForRoom ? MediaLocale.MuteRoom : MediaLocale.MuteMine : ForRoom ? MediaLocale.SoundRoom : MediaLocale.SoundMine).Resolve());
        _speaker.Show(level <= 0f, _may, ForRoom ? MediaLook.Room : MediaLook.Mine);
        Tip(_mine.Button, MediaLocale.MineTip.Resolve());
        Tip(_room.Button, MediaLocale.RoomTip.Resolve());
        Tip(_slider, (!_may ? MediaLocale.RoomRefused : ForRoom ? MediaLocale.VolumeRoom : MediaLocale.VolumeMine).Resolve());
        NameIt();
        Paint();
    }

    private void NameIt()
    {
        string name = (ForRoom ? MediaLocale.Room : MediaLocale.Mine).Resolve();
        string why = _may ? string.Empty : MediaLocale.RoomRefused.Resolve();
        string told = name + "\n" + why + "\n" + _parts.Generation;
        if (told == _told)
            return;
        _told = told;
        Say(_nameText, name);
        Say(_why, why);
        float words = MathF.Ceiling(_parts.Width(name, 13f, strong: true)) + 2f;
        float wide = why.Length == 0 ? words : MathF.Max(words, 170f);
        float tall = why.Length == 0 ? 0f : _parts.Height(why, 12f, wide) + 4f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_name), new float2(-10f - wide - 20f, -8f - 30f - tall), new float2(-10f, -8f));
        SettingsUI.Place(_nameText.Slot, 10f, 6f, wide, 18f);
        SettingsUI.Place(_why.Slot, 10f, 26f, wide, tall);
        if (_why.Slot.ActiveSelf.Value != why.Length > 0)
            _why.Slot.ActiveSelf.Value = why.Length > 0;
    }

    private void Paint()
    {
        color hue = ForRoom ? MediaLook.Room : MediaLook.Mine;
        float can = _may ? 1f : 0.35f;
        _paint.Ink(_fill.Color, hue.WithAlpha(can));
        _paint.Ink(_knob.OutlineColor, hue.WithAlpha(can));
        _paint.Ink(_nameText.Color, hue);
        _paint.Ink(_namePlate.OutlineColor, hue.WithAlpha(0.4f));
        PaintSide(_mine, !ForRoom, MediaLook.Mine);
        PaintSide(_room, ForRoom, MediaLook.Room);
    }

    private void PaintSide(Side side, bool on, in color hue)
    {
        float ring = on ? 1.5f : 0f;
        if (side.Plate.OutlineThickness.Value != ring)
            side.Plate.OutlineThickness.Value = ring;
        _paint.Ink(side.Plate.Color, on ? hue.WithAlpha(0.17f) : side.Over ? MediaLook.Hover : color.Transparent);
        _paint.Ink(side.Plate.OutlineColor, on ? hue : color.Transparent);
        _paint.Ink(side.Icon.Tint, on ? hue : side.Over ? MediaLook.Text : MediaLook.Dim);
    }

    private static void Tip(PointerElement element, string words)
    {
        if (element.Tip.Value != words)
            element.Tip.Value = words;
    }

    private static void Say(Text text, string words)
    {
        if (text.Content.Value != words)
            text.Content.Value = words;
    }
}
