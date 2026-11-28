// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// Display values are driven locally. Only playback edits and seeks replicate.
[ComponentCategory("Utility/Inspectors")]
public class PlaybackMemberEditor : Component
{
    public readonly SyncRef<IWorldElement> Target;
    private readonly SyncRef<Slider> _slider;
    private readonly SyncRef<Text> _loop;
    private readonly SyncRef<Text> _time;
    private readonly SyncRef<TextInput> _speed;
    private readonly FieldDrive<float> _sliderValue;
    private readonly FieldDrive<string> _loopText;
    private readonly FieldDrive<string> _timeText;
    private readonly FieldDrive<string> _speedText;

    private static readonly LocaleText Once = "Inspector.Playback.Once".AsLocale("Once");
    private static readonly LocaleText Loop = "Inspector.Playback.Loop".AsLocale("Loop");
    private static readonly LocaleText PingPong = "Inspector.Playback.PingPong".AsLocale("Ping-pong");

    public PlaybackMemberEditor()
    {
        Target = new SyncRef<IWorldElement>(this);
        _slider = new SyncRef<Slider>(this);
        _loop = new SyncRef<Text>(this);
        _time = new SyncRef<Text>(this);
        _speed = new SyncRef<TextInput>(this);
        _sliderValue = new FieldDrive<float>(this) { LocalValueOnly = true };
        _loopText = new FieldDrive<string>(this) { LocalValueOnly = true };
        _timeText = new FieldDrive<string>(this) { LocalValueOnly = true };
        _speedText = new FieldDrive<string>(this) { LocalValueOnly = true };
    }

    private SyncPlayback? Playback => Target.Target is SyncPlayback { IsDestroyed: false } playback ? playback : null;

    public void Setup(SyncPlayback playback, UIBuilder ui)
    {
        Target.Target = playback;
        Glyph(ui, "▶", OnPlay);
        Glyph(ui, "II", OnPause);
        Glyph(ui, "■", OnStop);

        ui.PushStyle();
        ui.MinWidth(64f);
        ui.PreferredWidth(64f);
        ui.FlexibleWidth(0f);
        var loop = ui.Button("", OnLoop);
        _loop.Target = loop.Slot.GetComponentInChildren<Text>()!;
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var slider = ui.Slider(0f, 0f, 1f, OnScrub);
        if (slider.Slot.GetComponent<Helio.UI.Layout.LayoutElement>() is { } sliderLE)
        {
            sliderLE.MinWidth.Value = 30f;
            sliderLE.PreferredWidth.Value = 30f;
            sliderLE.FlexibleWidth.Value = 1f;
            sliderLE.MinHeight.Value = 0f;
            sliderLE.FlexibleHeight.Value = 1f;
        }
        _slider.Target = slider;
        ui.PopStyle();

        ui.PushStyle();
        ui.MinWidth(64f);
        ui.PreferredWidth(64f);
        ui.FlexibleWidth(0f);
        var time = ui.Text("", InspectorUI.FontSize - 2f, InspectorUI.MutedColor);
        InspectorUI.FillParent(time.RectTransform!);
        time.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        time.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _time.Target = time;
        ui.PopStyle();

        ui.PushStyle();
        ui.MinWidth(44f);
        ui.PreferredWidth(44f);
        ui.FlexibleWidth(0f);
        var speed = InspectorUI.CreateTextInput(ui, "Speed", TextHorizontalAlignment.Center);
        speed.SetSubmitAction(OnSpeed);
        speed.SubmitOnBlur.Value = true;
        speed.Tip.Value = FieldMath.Tip;
        _speed.Target = speed;
        ui.PopStyle();

        _sliderValue.DriveTarget(slider.Value);
        if (_loop.Target != null)
            _loopText.DriveTarget(_loop.Target.Content);
        _timeText.DriveTarget(time.Content);
        _speedText.DriveTarget(speed.Text);
        Refresh();
    }

    private static void Glyph(UIBuilder ui, string glyph, Action<Button, UIInteractionContext> pressed)
    {
        ui.PushStyle();
        ui.MinWidth(26f);
        ui.PreferredWidth(26f);
        ui.FlexibleWidth(0f);
        ui.Button(glyph, pressed);
        ui.PopStyle();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        Refresh();
    }

    // every machine for itself, each write is equality-gated by the field
    private void Refresh()
    {
        var playback = Playback;
        if (playback == null)
            return;
        if (_slider.Target is { IsDestroyed: false } slider && _sliderValue.IsLinkValid)
            _sliderValue.SetValue(playback.HasLength ? System.Math.Clamp(playback.NormalizedPosition, 0f, 1f) : 0f);
        if (_loopText.IsLinkValid)
            _loopText.SetValue(LoopName(playback.LoopMode));
        if (_timeText.IsLinkValid)
            _timeText.SetValue(playback.HasLength
                ? $"{Seconds(playback.Position)} / {Seconds(playback.Length)}"
                : Seconds(playback.Position));
        if (_speed.Target is { IsDestroyed: false, IsFocused: false } && _speedText.IsLinkValid)
            _speedText.SetValue(playback.Speed.ToString("R", CultureInfo.InvariantCulture));
    }

    private static string Seconds(float seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture);

    private static string LoopName(PlaybackLoopMode mode) => (mode switch
    {
        PlaybackLoopMode.Loop => Loop,
        PlaybackLoopMode.PingPong => PingPong,
        _ => Once,
    }).Resolve();

    [SyncMethod]
    public void OnPlay(Button button, UIInteractionContext context)
    {
        if (Playback is not { } playback)
            return;
        if (playback.IsFinished || !playback.Playing && playback.Position == playback.StartPosition)
            playback.Play();
        else
            playback.Resume();
    }

    [SyncMethod]
    public void OnPause(Button button, UIInteractionContext context) => Playback?.Pause();

    [SyncMethod]
    public void OnStop(Button button, UIInteractionContext context) => Playback?.Stop();

    [SyncMethod]
    public void OnLoop(Button button, UIInteractionContext context)
    {
        if (Playback is not { } playback)
            return;
        playback.LoopMode = playback.LoopMode switch
        {
            PlaybackLoopMode.Once => PlaybackLoopMode.Loop,
            PlaybackLoopMode.Loop => PlaybackLoopMode.PingPong,
            _ => PlaybackLoopMode.Once,
        };
    }

    [SyncMethod]
    public void OnScrub(Slider slider, float value)
    {
        if (Playback is { HasLength: true } playback && MathF.Abs(playback.NormalizedPosition - value) > 1e-4f)
            playback.NormalizedPosition = value;
    }

    [SyncMethod]
    public void OnSpeed(TextInput input, string text)
    {
        if (Playback is not { } playback)
            return;
        var result = FieldMath.Evaluate(text, playback.Speed);
        if (result.Ok && double.IsFinite(result.Value))
            playback.Speed = (float)result.Value;
        else if (result.Error != FieldMathError.Empty && input is { IsDestroyed: false })
            FieldHint.Show(input, text ?? "", result.Hint, () => { });
    }
}
