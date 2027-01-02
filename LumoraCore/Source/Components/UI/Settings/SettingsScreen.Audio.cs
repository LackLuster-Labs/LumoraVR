// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Networking.Web;
using FontFallback = Lumora.Core.Assets.FontFallback;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string MicPath = "audio.mic";
    private const string ListeningPath = "audio.listening";
    private const string SpeakersPath = "audio.speakers";

    private void BuildAudio()
    {
        const string path = AudioPath;
        Describe(path, "Settings.Page.Audio.Blurb".AsLocale("How loud things are, your microphone and how you hear others"));
        AddPage(path, MicPath, "mic", "Settings.Audio.Section.Input".AsLocale("Microphone"),
            "Settings.Page.Microphone.Blurb".AsLocale("What others hear of you"),
            card: "Settings.Page.Microphone.Card".AsLocale("Push to talk, which microphone, noise"));
        AddPage(path, ListeningPath, "whisper", "Settings.Audio.Section.Listening".AsLocale("Listening"),
            "Settings.Page.Listening.Blurb".AsLocale("How you hear other people. Nobody else notices a change here"),
            card: "Settings.Page.Listening.Card".AsLocale("Where voices come from and how far you hear them"));
        // phones and standalone headsets cant pick an output, only the bitrate is left there
        if (HasDesktopWindow)
            AddPage(path, SpeakersPath, "stream-audio", "Settings.Page.Speakers".AsLocale("Speakers & Streaming"),
                "Settings.Page.Speakers.Blurb".AsLocale("Where the sound comes out and what a stream gets"));
        else
            AddPage(path, SpeakersPath, "stream-audio", "Settings.Page.StreamSound".AsLocale("Streaming"),
                "Settings.Page.StreamSound.Blurb".AsLocale("Sound you stream into a world"));

        AddVolumeControls(path);

        BuildMicrophonePage();
        BuildListeningPage();
        BuildSpeakersPage();
    }

    private void BuildMicrophonePage()
    {
        const string path = MicPath;
        Header(path, "Talking", "Settings.Audio.Section.Talking".AsLocale("Talking"));
        Toggle(path, "micmute", "Settings.Audio.MicrophoneMuted".AsLocale("Mute Microphone"),
            () => EngineSettings.MicrophoneMuted, v => EngineSettings.MicrophoneMuted = v,
            "Settings.Audio.MicrophoneMuted.Hint".AsLocale("Nothing is captured or sent while this is on"));
        var start = ListingChoice.FromEnum<Lumora.Core.Audio.MicStart>("micstart", "Settings.Audio.MicStart".AsLocale("Microphone at Start"),
            () => EngineSettings.MicStart, v => EngineSettings.MicStart = v);
        start.Options = new[]
        {
            "Settings.Audio.MicStart.Remember".AsLocale("Remember Last").Resolve(),
            "Settings.Audio.MicStart.Muted".AsLocale("Muted").Resolve(),
            "Settings.Audio.MicStart.Talking".AsLocale("Talking").Resolve(),
        };
        start.DetailText = "Settings.Audio.MicStart.Hint".AsLocale("Each time the game opens. Remember Last keeps the mute as you left it");
        _entries.Add(path, start);
        var micMode = ListingChoice.FromEnum<Lumora.Core.Audio.MicMode>("micmode", "Settings.Audio.MicMode".AsLocale("Microphone Mode"),
            () => EngineSettings.MicMode, v => EngineSettings.MicMode = v);
        micMode.Options = new[]
        {
            "Settings.Audio.MicMode.Open".AsLocale("Open").Resolve(),
            "Settings.Audio.MicMode.PushToTalk".AsLocale("Push to Talk").Resolve(),
        };
        micMode.DetailText = "Settings.Audio.MicMode.Hint".AsLocale("Push to Talk sends only while you hold its key, V or mouse button 5 to start with. In a headset, give it a button under Controls first");
        _entries.Add(path, micMode);
        BuildDeviceChoices(input: true);

        Header(path, "Sound", "Settings.Audio.Section.Sound".AsLocale("How you sound"));
        // first in the chain, so with normalizing on it only matters for a mic too quiet or too hot for the
        // leveller's range
        Slider(path, "micgain", "Settings.Audio.MicrophoneGain".AsLocale("Microphone Gain"),
            SettingsCatalog.MicrophoneGain,
            () => EngineSettings.MicrophoneGain, v => EngineSettings.MicrophoneGain = v,
            v => $"{v:+0.0;-0.0;0} dB").DetailText =
            "Settings.Audio.MicrophoneGain.Hint".AsLocale("Only for a microphone that stays too quiet or too loud with Normalize Voice on");
        Func<float, string> level = v => $"{v:0.0} dB";
        SwitchOpens(path, "voicenormalize", "Settings.Audio.VoiceNormalization".AsLocale("Normalize Voice"),
            "Settings.Audio.VoiceNormalization.Hint".AsLocale("Evens out a quiet or a loud microphone"),
            () => EngineSettings.VoiceNormalization, v => EngineSettings.VoiceNormalization = v,
            () => EngineSettings.VoiceNormalization ? level(EngineSettings.VoiceTargetLevel) : string.Empty,
            inside => Slider(inside, "voicetargetlevel", "Settings.Audio.VoiceTargetLevel".AsLocale("Voice Level"),
                SettingsCatalog.VoiceTargetLevel,
                () => EngineSettings.VoiceTargetLevel, v => EngineSettings.VoiceTargetLevel = v, level).DetailText =
                "Settings.Audio.VoiceTargetLevel.Hint".AsLocale("How loud Normalize Voice makes you for others"));
        // noise suppression runs ahead of the gate, removes noise per band and doesnt switch the whole frame off
        Toggle(path, "noisesuppression", "Settings.Audio.NoiseSuppression".AsLocale("Noise Suppression"),
            () => EngineSettings.NoiseSuppression, v => EngineSettings.NoiseSuppression = v,
            "Settings.Audio.NoiseSuppression.Hint".AsLocale("Removes background noise like fans, typing and hum"));
        // gate cuts room noise between words, not noise carried over speech
        Func<float, string> loud = v => v <= 0f ? OffLabel.Resolve() : $"{v * 100f:0.0}%";
        Opens(path, "noisegate", "Settings.Audio.NoiseGate".AsLocale("Noise Gate & Timing"),
            "Settings.Audio.NoiseGate.Hint".AsLocale("Sends nothing while it is quieter than you set here, so the room between your words stays out"),
            () => loud(EngineSettings.NoiseGateThreshold), inside =>
            {
                Slider(inside, "gatethreshold", "Settings.Audio.NoiseGateThreshold".AsLocale("Noise Gate"),
                    SettingsCatalog.NoiseGateThreshold,
                    () => EngineSettings.NoiseGateThreshold, v => EngineSettings.NoiseGateThreshold = v, loud).DetailText =
                    "Settings.Audio.NoiseGateThreshold.Hint".AsLocale("How loud you have to be to get through");
                GateTime(inside, "gateattack", "Settings.Audio.NoiseGateAttack".AsLocale("Gate Attack"),
                    "Settings.Audio.NoiseGateAttack.Hint".AsLocale("How quickly it opens when you start to talk"),
                    SettingsCatalog.NoiseGateAttack, () => EngineSettings.NoiseGateAttack, v => EngineSettings.NoiseGateAttack = v);
                GateTime(inside, "gatehold", "Settings.Audio.NoiseGateHold".AsLocale("Gate Hold"),
                    "Settings.Audio.NoiseGateHold.Hint".AsLocale("How long it stays open after you stop"),
                    SettingsCatalog.NoiseGateHold, () => EngineSettings.NoiseGateHold, v => EngineSettings.NoiseGateHold = v);
                GateTime(inside, "gaterelease", "Settings.Audio.NoiseGateRelease".AsLocale("Gate Release"),
                    "Settings.Audio.NoiseGateRelease.Hint".AsLocale("How long it takes to close after that"),
                    SettingsCatalog.NoiseGateRelease, () => EngineSettings.NoiseGateRelease, v => EngineSettings.NoiseGateRelease = v);
            });
    }

    private void GateTime(string path, string key, LocaleText label, LocaleText hint, in SettingRange range, Func<float> read, Action<float> write)
        => Slider(path, key, label, range, read, write, v => $"{v * 1000f:0} ms").DetailText = hint;

    private void BuildListeningPage()
    {
        const string path = ListeningPath;
        Header(path, "Voices", "Settings.Audio.Section.Voices".AsLocale("Voices around you"));
        Slider(path, "voicedirectionality", "Settings.Audio.VoiceDirectionality".AsLocale("Voice directionality"), SettingsCatalog.VoiceDirectionality,
            () => EngineSettings.VoiceDirectionality, v => EngineSettings.VoiceDirectionality = v, v => $"{v:0.00}x")
            .DetailText = "Settings.Audio.VoiceDirectionality.Hint".AsLocale("How clearly you hear where a voice is, left, right, in front or behind. On headphones and speakers");
        Slider(path, "voicefalloff", "Settings.Audio.VoiceFalloff".AsLocale("Voice distance falloff"), SettingsCatalog.VoiceFalloff,
            () => EngineSettings.VoiceFalloff, v => EngineSettings.VoiceFalloff = v, v => $"{v:0.00}x")
            .DetailText = "Settings.Audio.VoiceFalloff.Hint".AsLocale("Higher makes distant voices quieter. Nearby voices stay as loud as they are");
        Slider(path, "voicehearingrange", "Settings.Audio.VoiceHearingRange".AsLocale("Voice hearing range"), SettingsCatalog.VoiceHearingRange,
            () => EngineSettings.VoiceHearingRange, v => EngineSettings.VoiceHearingRange = v, v => $"{v:0} m")
            .DetailText = "Settings.Audio.VoiceHearingRange.Hint".AsLocale("Voices farther away fade out, measured against your size. Whispers don't reach farther, broadcasts stay as they are");

        Header(path, "Whisper", "Settings.Audio.Section.Whisper".AsLocale("While you whisper"));
        Slider(path, "whisperattenuation", "Settings.Audio.WhisperAttenuation".AsLocale("Whisper Attenuation"),
            SettingsCatalog.WhisperAttenuationVolume,
            () => EngineSettings.WhisperAttenuationVolume, v => EngineSettings.WhisperAttenuationVolume = v,
            v => $"{v * 100f:0}%").DetailText =
            "Settings.Audio.WhisperAttenuation.Hint".AsLocale("How loud everything else stays, 100% leaves it as it is");
    }

    private void BuildSpeakersPage()
    {
        const string path = SpeakersPath;
        if (HasDesktopWindow)
        {
            Header(path, "Speakers", "Settings.Audio.Section.Speakers".AsLocale("Speakers"));
            BuildDeviceChoices(input: false);
            BuildSpeakerChoice(path);
            // the device watch finds new ones within seconds, this asks at once and applies the choice again
            _entries.Add(path, new ListingAction("reloaddevices",
                "Settings.Audio.ReloadDevices".AsLocale("Look again for audio devices"))
            {
                DetailText = "Settings.Audio.ReloadDevices.Hint".AsLocale("New speakers and microphones show up by themselves after a moment, this looks right away"),
                Invoke = ReloadAudioDevices,
                ButtonLabel = "Settings.Audio.ReloadDevicesButton".AsLocale("Reload"),
            });
        }
        Header(path, "Stream", "Settings.Audio.Section.Stream".AsLocale("Stream"));
        // where the camera sends stream audio. the audio system only opens an output by id on Windows
        BuildStreamDeviceChoices();
        // encode bitrate for audio streams you START. costs upstream per listener, hence a setting
        Slider(path, "streambitrate", "Settings.Audio.StreamBitrate".AsLocale("Stream Bitrate"),
            SettingsCatalog.DefaultStreamBitrateKbps,
            () => EngineSettings.DefaultStreamBitrateKbps, v => EngineSettings.DefaultStreamBitrateKbps = (int)v,
            v => $"{v:0} kbps").DetailText =
            "Settings.Audio.StreamBitrate.Hint".AsLocale("For sound you stream into a world. Higher is clearer and uses more of your upload for each listener");
    }

    // device IDs stay separate from display labels, empty ID = system default

    private static bool HasLoopbackDevice(IReadOnlyList<string> devices)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (Lumora.Core.Audio.AudioInputTypes.IsLoopback(Lumora.Core.Audio.AudioInputTypes.Classify(DeviceLabel(devices[i]))))
                return true;
        }
        return false;
    }

    private static string DeviceLabel(string device) => Engine.Current?.AudioSystem?.DeviceLabel(device) ?? device;

    private static IReadOnlyList<string> AudioDevices(bool input)
    {
        var audio = Engine.Current?.AudioSystem;
        if (audio == null)
            return Array.Empty<string>();
        return input ? audio.InputDeviceNames : audio.OutputDeviceNames;
    }

    private static string SavedDevice(bool input)
        => input ? EngineSettings.AudioInputDevice : EngineSettings.AudioOutputDevice;

    private static void SaveDevice(bool input, string name)
    {
        if (input)
            EngineSettings.AudioInputDevice = name;
        else
            EngineSettings.AudioOutputDevice = name;
    }

    private static int IndexIn(IReadOnlyList<string> devices, string name)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (string.Equals(devices[i], name, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    // updates existing items in place so reloads keep page order and scroll
    private void BuildDeviceChoices(bool input)
    {
        if (!HasDesktopWindow)
            return;

        var devices = AudioDevices(input);
        var ordered = new List<string>(devices);
        if (input)
        {
            ordered.Sort((a, b) =>
            {
                string labelA = DeviceLabel(a), labelB = DeviceLabel(b);
                int byType = Lumora.Core.Audio.AudioInputTypes.CaptureOrder(Lumora.Core.Audio.AudioInputTypes.Classify(labelA))
                    .CompareTo(Lumora.Core.Audio.AudioInputTypes.CaptureOrder(Lumora.Core.Audio.AudioInputTypes.Classify(labelB)));
                return byType != 0 ? byType : string.Compare(labelA, labelB, StringComparison.OrdinalIgnoreCase);
            });
        }

        var names = new List<string> { "Settings.Audio.SystemDefault".AsLocale("System default").Resolve() };
        var ids = new List<string> { string.Empty };
        var details = new List<string>
        {
            (devices.Count == 0 ? "Settings.Audio.NoDevices".AsLocale("No devices found")
                : "Settings.Audio.UseSystemInput.Hint".AsLocale("Follows whatever the machine is set to")).Resolve(),
        };
        foreach (string name in ordered)
        {
            string label = DeviceLabel(name);
            ids.Add(name);
            names.Add(label);
            details.Add(input ? Lumora.Core.Audio.AudioInputTypes.Describe(Lumora.Core.Audio.AudioInputTypes.Classify(label)) : string.Empty);
        }
        string saved = SavedDevice(input);
        if (saved.Length > 0 && IndexIn(ids, saved) < 0)
        {
            ids.Add(saved);
            names.Add("Settings.Audio.DeviceUnplugged".AsLocale("{0} (not here)", saved).Resolve());
            details.Add(string.Empty);
        }

        var choice = input ? _inputDeviceChoice : _outputDeviceChoice;
        if (choice == null)
        {
            choice = _entries.Add(input ? MicPath : SpeakersPath, new ListingDropdown(input ? "inputdevice" : "outputdevice",
                input ? "Settings.Audio.Section.InputDevice".AsLocale("Input Device")
                    : "Settings.Audio.Section.OutputDevice".AsLocale("Output Device"))
            {
                Options = names,
                Read = () => IndexIn(ids, SavedDevice(input)),
                Write = _ => { },
            });
            if (input) _inputDeviceChoice = choice;
            else _outputDeviceChoice = choice;
        }
        choice.Options = names;
        choice.OptionDetails = details;
        choice.Read = () => IndexIn(ids, SavedDevice(input));
        choice.Write = index =>
        {
            if (index < 0 || index >= ids.Count)
                return;
            SaveDevice(input, ids[index]);
            BuildDeviceChoices(input);
            _entryView?.RefreshValues();
        };
        var host = Lumora.Core.Audio.MachineAudioHint.Current;
        choice.ListHint = input && Lumora.Core.Audio.MachineAudioHint.ShowsSettingsHint(host, HasLoopbackDevice(devices), Engine.Current?.AudioSystem?.AudioInputs)
            ? Lumora.Core.Audio.MachineAudioHint.SettingsHint(host)
            : default;
    }

    // multichannel output is Windows-only and other platforms must label it as stereo - xlinka
    private void BuildSpeakerChoice(string path)
    {
        _entries.Add(path, new ListingChoice("speakerlayout", "Settings.Audio.SpeakerLayout".AsLocale("Speakers"))
        {
            Options = new[]
            {
                "Settings.Audio.SpeakerLayout.Auto".AsLocale("Auto").Resolve(),
                "Settings.Audio.SpeakerLayout.Stereo".AsLocale("Stereo").Resolve(),
                "Settings.Audio.SpeakerLayout.Quad".AsLocale("Quad").Resolve(),
                "Settings.Audio.SpeakerLayout.Surround51".AsLocale("5.1").Resolve(),
                "Settings.Audio.SpeakerLayout.Surround71".AsLocale("7.1").Resolve(),
            },
            Read = () => (int)EngineSettings.SpeakerLayout,
            Write = index =>
            {
                if (index < 0 || index > (int)Lumora.Audio.AudioSpeakerSetup.Surround71)
                    return;
                EngineSettings.SpeakerLayout = (Lumora.Audio.AudioSpeakerSetup)index;
                _entryView?.RefreshValues();
            },
            DetailText = Lumora.Core.Audio.AudioSystem.CanPlaySurround
                ? "Settings.Audio.SpeakerLayout.Hint".AsLocale("Auto plays what the output device is set up as in Windows")
                : "Settings.Audio.SpeakerLayout.StereoOnly".AsLocale("Plays in stereo on this system"),
        });
    }

    // listing waits on the system audio service and the drivers lock, seconds while a device arrives, so it all
    // happens off this thread and the page fills in when the new lists are back -xlinka
    private void ReloadAudioDevices()
    {
        var audio = Engine.Current?.AudioSystem;
        if (audio == null)
            return;
        audio.RefreshDevices(ListAudioDevices);
    }

    private void ListAudioDevices()
    {
        IReadOnlyList<Lumora.Audio.Wasapi.AudioOutputEndpoint>? outputs = null;
        if (HasStreamDevices)
        {
            try { outputs = Lumora.Audio.StreamOutputs.Enumerate(); }
            catch (Exception) { outputs = null; }
        }
        World?.RunSynchronously(() =>
        {
            if (IsDestroyed)
                return;
            BuildDeviceChoices(input: true);
            BuildDeviceChoices(input: false);
            BuildStreamDeviceChoices(outputs);
            _entryView?.RefreshValues();
            MarkDirty();
        });
    }

    private int _audioDevicesShown = -1;

    // devices plugged in or pulled out while the page is open show up without a press - xlinka
    private void FollowAudioDevices()
    {
        int version = Engine.Current?.AudioSystem?.DeviceListVersion ?? 0;
        if (version == _audioDevicesShown)
            return;
        bool changed = _audioDevicesShown >= 0;
        _audioDevicesShown = version;
        if (changed)
            System.Threading.Tasks.Task.Run(ListAudioDevices);
    }

    private static bool HasStreamDevices => HasDesktopWindow && Lumora.Audio.StreamOutputs.Supported;

    private bool _streamOutputsAsked;

    private void BuildStreamDeviceChoices(IReadOnlyList<Lumora.Audio.Wasapi.AudioOutputEndpoint>? listed = null)
    {
        if (!HasStreamDevices)
            return;

        // linux lists them with sound server round trips, so the page shows the last list and asks again off this
        // thread, the answer rebuilds it
        var outputs = listed ?? (OperatingSystem.IsWindows() ? Lumora.Audio.StreamOutputs.Enumerate() : Lumora.Audio.StreamOutputs.Known);
        if (listed == null && !OperatingSystem.IsWindows() && !_streamOutputsAsked)
        {
            _streamOutputsAsked = true;
            System.Threading.Tasks.Task.Run(ListAudioDevices);
        }
        var ids = new List<string> { string.Empty };
        var names = new List<string> { "Settings.Audio.StreamNone".AsLocale("No Stream Device").Resolve() };
        foreach (var output in outputs)
        {
            ids.Add(output.Id);
            names.Add(output.Name);
        }
        string saved = EngineSettings.StreamOutputDevice;
        if (saved.Length > 0 && IndexIn(ids, saved) < 0)
        {
            ids.Add(saved);
            names.Add("Settings.Audio.StreamDeviceUnplugged".AsLocale("Saved device (not here)").Resolve());
        }
        _streamDeviceChoice ??= _entries.Add(SpeakersPath, new ListingDropdown("streamdevice",
            "Settings.Audio.StreamDevice".AsLocale("Stream Device"))
        {
            Options = names,
            Read = () => IndexIn(ids, EngineSettings.StreamOutputDevice),
            Write = _ => { },
            DetailText = "Settings.Audio.StreamDevice.Hint".AsLocale("A copy of the sound for a streaming program"),
            ListHint = "Settings.Audio.StreamNone.Hint".AsLocale("A virtual audio cable lets a streaming program pick the stream's sound up"),
        });
        _streamDeviceChoice.Options = names;
        _streamDeviceChoice.Read = () => IndexIn(ids, EngineSettings.StreamOutputDevice);
        _streamDeviceChoice.Write = index =>
        {
            if (index < 0 || index >= ids.Count)
                return;
            EngineSettings.StreamOutputDevice = ids[index];
            BuildStreamDeviceChoices();
            _entryView?.RefreshValues();
        };
    }

    private void AddVolumeControls(string path)
    {
        Header(path, "Volume", "Settings.Audio.Section.Volume".AsLocale("Volume"));
        // master = gain on the mixer's output device. the four below are per-group gains AudioOutput applies by
        // purpose, so a loud video can be turned down alone
        Volume(path, "volume", "Settings.Audio.MasterVolume".AsLocale("Master Volume"), SettingsCatalog.MasterVolume,
            () => EngineSettings.MasterVolume, v => EngineSettings.MasterVolume = v,
            () => EngineSettings.MasterMuted, v => EngineSettings.MasterMuted = v);
        Volume(path, "sfxvolume", "Settings.Audio.SoundEffectVolume".AsLocale("Sound Effects"), SettingsCatalog.SoundEffectVolume,
            () => EngineSettings.SoundEffectVolume, v => EngineSettings.SoundEffectVolume = v,
            () => EngineSettings.SoundEffectMuted, v => EngineSettings.SoundEffectMuted = v);
        Volume(path, "mediavolume", "Settings.Audio.MultimediaVolume".AsLocale("Multimedia"), SettingsCatalog.MultimediaVolume,
            () => EngineSettings.MultimediaVolume, v => EngineSettings.MultimediaVolume = v,
            () => EngineSettings.MultimediaMuted, v => EngineSettings.MultimediaMuted = v);
        Volume(path, "voicevolume", "Settings.Audio.VoiceVolume".AsLocale("Voice"), SettingsCatalog.VoiceVolume,
            () => EngineSettings.VoiceVolume, v => EngineSettings.VoiceVolume = v,
            () => EngineSettings.VoiceMuted, v => EngineSettings.VoiceMuted = v);
        Volume(path, "uivolume", "Settings.Audio.UIVolume".AsLocale("Interface"), SettingsCatalog.UIVolume,
            () => EngineSettings.UIVolume, v => EngineSettings.UIVolume = v,
            () => EngineSettings.UIMuted, v => EngineSettings.UIMuted = v);
    }
}
