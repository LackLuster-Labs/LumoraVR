// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Boards;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// the controls over a players picture, a local slot every machine builds for itself. who points, the open card, the typed
// link and the size stay on this machine and are never sent or saved
// the slot is off while nothing shows, then the player only checks where the beams are - xlinka
[ComponentCategory("Hidden")]
public sealed partial class VideoFace : Component
{
    private const float FadeIn = 0.12f;
    private const float FadeOut = 0.3f;
    private const float Linger = 3f;
    // seconds, with the options or the link field open
    private const float LingerOpen = 15f;
    // a pointer that rests on the picture this long is someone watching, the controls go
    private const float StillAfter = 8f;
    private const float StillRadius = 12f;
    // presses this soon after the controls appear do nothing, so a first tap on a phone only shows them
    private const float FreshFor = 0.3f;
    private const float PollEvery = 0.1f;

    // metres per canvas unit at one metre from the eye, so a button looks the same size on a small player and in a cinema
    // LeastWidth and LeastHeight are what the controls need to fit, under that they scale with the picture
    // sized as seen from SeenFrom, never from where the viewer stands. held at one size on screen the controls grew
    // with distance till they covered the picture, a fixed share of it is the small close up look - xlinka
    private const float SeenFrom = 0.7f;
    private const float HeadsetUnit = 0.00095f;
    private const float ScreenUnit = 0.00125f;
    public const float LeastWidth = 520f;
    private const float LeastHeight = 330f;
    private const float MostWidth = 5200f;
    private const float Refit = 0.35f;
    private const float RefitOnShow = 0.12f;

    private VideoPlayer _player = null!;
    private BoardParts _parts = null!;
    private VideoFaceCanvas _canvas = null!;
    private RectTransform _root = null!;
    private readonly MediaPaint _controlsInk = new();
    private readonly MediaPaint _startInk = new();
    private readonly MediaPaint _middleInk = new();
    private float2 _screen;
    private float _width;
    private float _height;
    private bool _wanted;
    private float _idle = float.PositiveInfinity;
    private float _up;
    private float _still;
    private float2 _stillAt;
    private float _poll;
    private float _sizePoll;

    // 0 to 1
    public float Shown => _controlsInk.Shown;
    public bool Up => _wanted;
    internal VideoFaceCanvas Canvas => _canvas;
    public float2 Units => new(_width, _height);

    internal static VideoFace Make(VideoPlayer player)
    {
        var slot = player.Slot.AddLocalSlot("Controls over the picture");
        slot.Persistent.Value = false;
        var face = slot.AttachComponent<VideoFace>();
        face._player = player;
        face.Build();
        return face;
    }

    private void Build()
    {
        _root = Slot.GetOrAttachComponent<RectTransform>();
        SettingsUI.SetAnchors(_root, new float2(0.5f, 0.5f), new float2(0.5f, 0.5f));
        _canvas = Slot.AttachComponent<VideoFaceCanvas>();
        // the opaque picture is right behind, see Canvas.SortsFirst
        _canvas.OpaqueBehind = true;
        var fonts = Slot.AddSlot("Fonts");
        _parts = new BoardParts(fonts);
        Slot.AttachComponent<MediaWheel>().Turned = Wheel;

        var picture = SettingsUI.Fill(Slot, "Picture");
        _picture = picture.AttachComponent<Button>();
        _picture.ActOnRelease.Value = true;
        _picture.UnfocusOnPress.Value = true;
        _picture.Clicked += (_, _) => PressPicture();
        _canvas.Picture = _picture;
        _canvas.MayPress = MayPress;

        BuildMiddle(Layer("Middle"));
        _shades = Layer("Shades");
        BuildShades(_shades);
        _bar = Layer("Bar");
        BuildBar(_bar);
        _line = Layer("Timeline");
        BuildLine(_line);
        _start = Layer("Start");
        BuildStart(_start);
        _sound = Layer("Sound");
        _volume = new MediaVolume(_player, () => _player.AudioOutput.Target, _parts, _controlsInk, _sound, 22f, 150f);
        _controlsInk.Fade(0f);
        _startInk.Fade(0f);
        ShowLayers();
    }

    // a chunk each, so a change in one doesnt rebuild the mesh of the others
    private Slot Layer(string name)
    {
        var slot = SettingsUI.Fill(Slot, name);
        slot.AttachComponent<DrawBatchRoot>();
        return slot;
    }

    internal void Step(float delta, bool pointed, float3 at)
    {
        _poll -= delta;
        bool look = _poll <= 0f;
        if (look)
        {
            _poll = PollEvery;
            Look();
        }

        if (!pointed)
            PointerGone();
        if (pointed && !Resting(delta, at))
            _idle = 0f;
        else
            _idle += delta;
        bool busy = _volume.Held || _timeline.Held || Typing || _card is { Held: true };
        if (busy)
            _idle = 0f;
        bool wanted = _idle < (CardOpen || SheetOpen ? LingerOpen : Linger);
        if (wanted != _wanted)
        {
            _wanted = wanted;
            if (wanted)
            {
                _up = 0f;
                FitScreen(RefitOnShow);
                Refresh();
            }
        }
        _up += delta;

        float shown = System.Math.Clamp(_controlsInk.Shown + (wanted ? delta / FadeIn : -delta / FadeOut), 0f, 1f);
        _controlsInk.Fade(shown);
        _startInk.Fade(MathF.Max(shown, _keepsStart ? 1f : 0f));
        if (shown <= 0f && !wanted)
        {
            CloseCard();
            CloseSheet();
        }
        ShowLayers();
        Spin(delta);
        if (look && (shown > 0f || _wanted))
            Refresh();
        _sizePoll -= delta;
        if (_sizePoll <= 0f)
        {
            _sizePoll = 1f;
            FitScreen(Refit);
        }
    }

    private bool Resting(float delta, float3 at)
    {
        if (!_playing || !Rests(at) || _still <= StillAfter && !_picture.Hovered.Value)
        {
            var local = Slot.GlobalPointToLocal(at);
            _stillAt = new float2(local.x, local.y);
            _still = 0f;
            return false;
        }
        _still += delta;
        return _still > StillAfter;
    }

    private bool Rests(float3 at)
    {
        var local = Slot.GlobalPointToLocal(at);
        return (new float2(local.x, local.y) - _stillAt).Length <= StillRadius;
    }

    // hidden because the pointer rested, and it hasnt moved since
    internal bool AsleepUnder(float3 at) => _still > StillAfter && Rests(at);

    internal void PointerGone() => _still = 0f;

    // false = the slot can go off
    internal bool Needed => _wanted || _controlsInk.Shown > 0f || _keepsStart || _middleKind != MiddleKind.None;

    internal void Wake()
    {
        _poll = 0f;
        Look();
        FitScreen(RefitOnShow);
    }

    // metres
    internal void SetScreen(float2 size)
    {
        if (size == _screen)
            return;
        _screen = size;
        FitScreen(0f);
    }

    private void FitScreen(float slack)
    {
        if (_screen.x <= 0f || _screen.y <= 0f)
            return;
        float wide = WantedWidth();
        if (_width > 0f && MathF.Abs(wide / _width - 1f) <= slack && MathF.Abs(_height / _width - _screen.y / _screen.x) < 0.0001f)
            return;
        _width = wide;
        _height = wide * _screen.y / _screen.x;
        SettingsUI.SetOffsets(_root, new float2(-_width, -_height) * 0.5f, new float2(_width, _height) * 0.5f);
        float scale = _screen.x / _width;
        Slot.LocalScale.Value = new float3(scale, scale, scale);
        // in front of the picture, a big one is seen from further away and needs more or it z-fights
        Slot.LocalPosition.Value = new float3(0f, 0f, 0.003f + _screen.x * 0.0015f);
        LayMiddle();
        LayBar();
        LaySound();
        _card?.Lay(_width, _height);
    }

    private float WantedWidth()
    {
        float least = MathF.Max(MathF.Max(LeastWidth, _barNeeds), LeastHeight * _screen.x / _screen.y);
        return System.Math.Clamp(_screen.x / (SeenFrom * Unit()), least, MathF.Max(least, MostWidth));
    }

    private static float Unit()
    {
        var input = Engine.Current?.InputInterface;
        return input == null || input.IsVRActive
            ? HeadsetUnit
            : ScreenUnit * MathF.Tan(input.DesktopCameraFovY * 0.5f * (MathF.PI / 180f)) / 0.7f;
    }

    private bool MayPress(IUIPointerTarget? under)
    {
        if (_wanted && _up >= FreshFor)
            return true;
        for (var slot = (under as Component)?.Slot; slot != null && !ReferenceEquals(slot, Slot); slot = slot.Parent)
        {
            // these were already visible before the pointer came
            if (ReferenceEquals(slot, _middle) || ReferenceEquals(slot, _start) && _keepsStart)
                return true;
        }
        return false;
    }

    private void PressPicture()
    {
        if (CardOpen || SheetOpen)
        {
            CloseCard();
            CloseSheet();
            return;
        }
        if (_middleKind is MiddleKind.None or MiddleKind.AudioOnly && _has)
            Do(MediaPress.PlayPause);
    }

    private void Do(MediaPress press)
    {
        _player.Press(press);
        Look();
        Refresh();
    }

    private bool Wheel(UIInteractionContext context, float2 axis)
    {
        if (!_wanted || axis.y == 0f)
            return false;
        bool over = SettingsUI.Rect(_volume.Slot).ArrangedRect.Contains(context.LocalPoint);
        if (!over)
        {
            // in a headset the stick scrolls and walks at once, so there it only counts right on the volume
            if (Engine.Current?.InputInterface?.IsVRActive == true || _card is { } card && CardOpen && card.Covers(context.LocalPoint))
                return false;
        }
        return _volume.Turn(axis.y);
    }
}
