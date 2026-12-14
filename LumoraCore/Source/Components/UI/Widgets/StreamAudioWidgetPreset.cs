// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Audio;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class StreamAudioWidgetPreset : HomeWidgetPreset
{
    private Text? _title;
    private Text? _hint;
    private Button? _button;
    private StateTint? _driver;
    private bool _lastStreaming;
    private bool? _compact;
    private bool _stateKnown;

    public override string Tip => (FindLocalStream() != null
        ? "Widget.Voice.StopStreaming".AsLocale("Stop streaming") : "Widget.Voice.StreamAudio".AsLocale("Stream audio")).Resolve();

    protected override color IconTint => ActionColour.Of(ActionColour.StreamAudio);
    protected override bool IsSwitch => true;

    public StreamAudioWidgetPreset()
    {
        MinSize.Value = new float2(150f, 32f);
        PreferredSize.Value = new float2(250f, 42f);
        MaxSize.Value = new float2(560f, 120f);
    }

    protected override void Build(Widget widget, Slot root)
    {
        if (IconOnly)
        {
            IconOnlyGlyphAt(root, "stream-audio");
            _button = AddCardButton(Toggle);
            _driver = DriveCard(_button, color.Transparent, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
            _stateKnown = false;
            Poll();
            return;
        }
        IconTileAt(root, "stream-audio", IconTint, Pad - 6f, IconTile);
        _title = Label(root, "Title", "Widget.Voice.StreamAudio".AsLocale("Stream audio").Resolve(), DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 0f), new float2(0.62f, 1f), new float2(IconTitleLeft, 0f), float2.Zero, SemiboldFont);
        _title.AutoSizeHorizontal.Value = true;
        _title.AutoSizeFloor.Value = 11f;
        _hint = Label(root, "Hint", string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Right, new float2(0.62f, 0f), new float2(1f, 1f), float2.Zero, new float2(-Pad, 0f));
        _button = AddCardButton(Toggle);
        _driver = DriveCard(_button, DashTheme.GlassCard, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
        _stateKnown = false;
        Poll();
    }

    protected override void Poll()
    {
        if (_button == null || _button.IsDestroyed)
            return;
        ListingStyle.SetInteractable(_button, !WidgetPanel.EditMode);
        ApplyCompact();
        bool streaming = FindLocalStream() != null;
        if (_stateKnown && streaming == _lastStreaming)
            return;
        _stateKnown = true;
        _lastStreaming = streaming;

        if (IconOnly)
        {
            PaintIcon(_driver, streaming, true);
            Repaint();
            return;
        }

        var tint = IconTint;
        color fill = streaming ? color.Lerp(DashTheme.Surface, tint, 0.62f) : DashTheme.GlassCard;
        SetCardRamp(_driver, fill, streaming ? color.Lerp(DashTheme.Surface, tint, 0.72f) : DashTheme.GlassCardHover,
            streaming ? color.Lerp(DashTheme.Surface, tint, 0.52f) : DashTheme.GlassCardPressed);
        if (_title != null && !_title.IsDestroyed)
        {
            ListingStyle.SetText(_title, (streaming ? "Widget.Voice.StopStreaming".AsLocale("Stop streaming") : "Widget.Voice.StreamAudio".AsLocale("Stream audio")).Resolve());
            ListingStyle.SetTextColor(_title, WidgetScreen.OnFill(fill));
        }
        if (_hint != null && !_hint.IsDestroyed)
            ListingStyle.SetText(_hint, streaming ? "Widget.Voice.Streaming".AsLocale("Streaming").Resolve() : string.Empty);
        Repaint();
    }

    private void ApplyCompact()
    {
        float width = Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        if (width <= 1f || _title == null || _title.IsDestroyed)
            return;
        bool compact = width < 210f;
        if (_compact == compact)
            return;
        _compact = compact;
        var rect = SettingsUI.Rect(_title.Slot);
        SettingsUI.SetAnchors(rect, float2.Zero, new float2(compact ? 1f : 0.62f, 1f));
        SettingsUI.SetOffsets(rect, new float2(IconTitleLeft, 0f), new float2(compact ? -Pad * 0.5f : 0f, 0f));
        if (_hint != null && !_hint.IsDestroyed)
            SetActive(_hint.Slot, !compact);
    }

    // focused world never the cards, userspace streams are local, inaudible to the room and not grabbable there
    private void Toggle()
    {
        var world = FocusedWorld;
        if (world == null || world.IsDestroyed)
            return;

        // queue onto that world, dont write from here. this runs on userspaces update and session threads may be
        // holding the focused world
        var existing = FindLocalStream();
        if (existing != null)
        {
            world.RunSynchronously(() =>
            {
                if (!existing.IsDestroyed)
                    existing.Slot?.Destroy();
            });
            _stateKnown = false;
            return;
        }

        AskForDevice(world);
    }

    // default input is the microphone, not the machine's playback -xlinka
    private void AskForDevice(World world)
    {
        var audio = Engine.Current?.AudioSystem;
        var inputs = audio?.AudioInputs;
        if (audio == null || inputs == null || inputs.Count == 0)
        {
            ModalHost.For(Slot)?.Open(new ModalRequest
            {
                Title = "Widget.Voice.StreamAudio".AsLocale("Stream audio"),
                Message = "Widget.Voice.NoDevices".AsLocale("This machine has no audio input devices."),
                Invoker = Slot,
                CancelIndex = 0,
            }.AddOption("Dialog.Close".AsLocale("Close")));
            return;
        }

        // if the platform enumerated endpoints those are the list, every output loopback, whole machine minus this
        // program, every mic. the engines voice input is one of those mics under another name so keep it off or it shows twice
        bool haveEndpoints = false;
        for (int i = 0; i < inputs.Count; i++)
            haveEndpoints |= inputs[i] != null && inputs[i].IsConnected && inputs[i].EndpointKind != null;

        var candidates = new List<Lumora.Core.Audio.AudioInput>();
        for (int i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            if (input != null && input.IsConnected && (!haveEndpoints || input.EndpointKind != null))
                candidates.Add(input);
        }
        candidates.Sort((a, b) =>
        {
            int byRank = Rank(a).CompareTo(Rank(b));
            return byRank != 0 ? byRank : string.Compare(a.Name, b.Name, System.StringComparison.OrdinalIgnoreCase);
        });

        if (candidates.Count == 0)
            candidates.AddRange(inputs);

        int remembered = 0;
        string last = EngineSettings.StreamDevice;
        for (int i = 0; i < candidates.Count && last.Length > 0; i++)
        {
            if (string.Equals(candidates[i].DeviceId, last, System.StringComparison.Ordinal))
            {
                remembered = i;
                break;
            }
        }

        bool anyLoopback = false;
        for (int i = 0; i < candidates.Count; i++)
            anyLoopback |= candidates[i].IsLoopback;

        var request = new ModalRequest
        {
            Title = "Widget.Voice.StreamAudio".AsLocale("Stream audio"),
            Message = anyLoopback
                ? "Widget.Voice.PickDevice".AsLocale("Which device should the room hear?")
                : Lumora.Core.Audio.MachineAudioHint.PickDevice(Lumora.Core.Audio.MachineAudioHint.Current),
            Invoker = Slot,
            CancelIndex = 0,
            SelectedChoice = remembered,
        };

        for (int i = 0; i < candidates.Count; i++)
            request.AddChoice(candidates[i].Name, Describe(candidates[i]));

        request.AddOption("Dialog.Cancel".AsLocale("Cancel"));
        request.AddOption("Widget.Voice.StartStreaming".AsLocale("Start streaming"), ModalOptionStyle.Accent);

        var captured = candidates;
        request.Completed = result =>
        {
            if (result.Index != 1)
                return;
            int pick = result.Choice;
            if (pick < 0 || pick >= captured.Count)
                return;
            if (world.IsDestroyed)
                return;
            EngineSettings.StreamDevice = captured[pick].DeviceId;
            world.RunSynchronously(() =>
            {
                if (!world.IsDestroyed)
                    AudioStreamSlots.SpawnForLocalUser(world, EngineSettings.DefaultStreamBitrateKbps, captured[pick]);
            });
            _stateKnown = false;
        };

        ModalHost.For(Slot)?.Open(request);
    }

    private static int Rank(Lumora.Core.Audio.AudioInput input) => input.EndpointKind switch
    {
        Lumora.Audio.AudioEndpointKind.SystemLoopback => -2,
        Lumora.Audio.AudioEndpointKind.OutputLoopback => -1,
        _ => Lumora.Core.Audio.AudioInputTypes.StreamOrder(input.InputType),
    };

    private static string Describe(Lumora.Core.Audio.AudioInput input) => input.EndpointKind switch
    {
        Lumora.Audio.AudioEndpointKind.SystemLoopback =>
            "Widget.Voice.SystemAudioHint".AsLocale("Everything this PC plays, except LumoraVR").Resolve(),
        Lumora.Audio.AudioEndpointKind.OutputLoopback =>
            "Widget.Voice.OutputHint".AsLocale("What this output plays, the room included").Resolve(),
        _ => Lumora.Core.Audio.AudioInputTypes.Describe(input.InputType),
    };

    // direct children of the world root only, that's where the spawner parents it
    private AudioStreamController? FindLocalStream()
    {
        var root = FocusedWorld?.RootSlot;
        if (root == null || root.IsDestroyed)
            return null;
        foreach (var child in root.Children)
        {
            var controller = child.GetComponent<AudioStreamController>();
            if (controller != null && !controller.IsDestroyed && controller.IsOwnedByLocalUser)
                return controller;
        }
        return null;
    }
}
