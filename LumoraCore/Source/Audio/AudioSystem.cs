// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Audio;

namespace Lumora.Core.Audio;

public enum AudioMixGroup
{
    [OldName("SoundEffect")]
    Effects,
    [OldName("Multimedia")]
    Media,
    Voice,
    UI,
}

// output distances in the slot's scale or in world metres
public enum AudioRangeSpace
{
    Local,
    Global,
}

public sealed class AudioSystem : IDisposable
{
    public AudioSimulator Simulator { get; } = new AudioSimulator();

    public bool IsInitialized { get; private set; }

    private bool _shutdown;

    private readonly List<AudioInput> _inputs = new List<AudioInput>();

    // cached from settings once a frame. outputs fold group volume into their params, 100 outputs can't mean 100 settings reads
    private float _master = 1f;
    private float _soundEffect = 1f;
    private float _multimedia = 1f;
    private float _voice = 1f;
    private float _ui = 1f;

    // seconds from mixer read to the ear, live, follows the device queue as it grows and shrinks. 0 headless
    public double OutputLatencySeconds => Simulator.PrimaryOutput.LatencySeconds;

    public void Initialize(IAudioDeviceOutput? device)
    {
        if (IsInitialized || _shutdown)
            return;

        _platformOutput = device;
        Simulator.PrimaryOutput.Device = device;
        Simulator.Start();
        IsInitialized = true;
    }

    // CAPTURE
    // registered by the platform at startup, ones plugged in later join when the device watch sees the lists change

    public IReadOnlyList<AudioInput> AudioInputs => _inputs;

    // platform default if it named one, else the first. null with no capture at all, headless or no input device
    public AudioInput? DefaultAudioInput
    {
        get
        {
            AudioInput? first = null;
            for (int i = 0; i < _inputs.Count; i++)
            {
                var input = _inputs[i];
                if (!input.IsConnected)
                    continue;
                if (input.IsSystemDefault)
                    return input;
                first ??= input;
            }
            return first;
        }
    }

    // DEVICE SELECTION

    public IAudioDevicePlatform? DevicePlatform { get; set; }

    public IReadOnlyList<string> InputDeviceNames => DevicePlatform?.InputDevices ?? Array.Empty<string>();

    public IReadOnlyList<string> OutputDeviceNames => DevicePlatform?.OutputDevices ?? Array.Empty<string>();

    public string CurrentInputDeviceName => DevicePlatform?.CurrentInputDevice ?? string.Empty;

    public string CurrentOutputDeviceName => DevicePlatform?.CurrentOutputDevice ?? string.Empty;

    public string DeviceLabel(string device) => DevicePlatform?.DeviceLabel(device) ?? device;

    // empty = system default. platform drops an unknown name, so an unplugged device falls back to system default
    public void ApplyDeviceSelection()
    {
        var platform = DevicePlatform;
        if (platform == null)
            return;

        try
        {
            platform.ApplyInput(EngineSettings.AudioInputDevice);
            platform.ApplyOutput(EngineSettings.AudioOutputDevice);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"AudioSystem: could not apply the device selection: {ex.Message}");
        }
    }

    // returns before the refresh finishes and done runs off the world thread once the device selection is applied - xlinka
    public void RefreshDevices(Action? done = null)
    {
        var platform = DevicePlatform;
        if (platform == null)
        {
            done?.Invoke();
            return;
        }

        try
        {
            platform.Refresh();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"AudioSystem: could not re-enumerate the audio devices: {ex.Message}");
            done?.Invoke();
            return;
        }

        ApplyDeviceSelection();
        if (done != null)
            platform.Settled(done);
    }

    // DEVICE WATCH
    // the platform lists its devices again every few seconds, on its own thread. a device arriving or leaving
    // re-applies the choice, so a picked headset plugged back in is taken again and one pulled out falls back to
    // system default. while system default is what plays the platform follows it moving itself -xlinka
    private const long DeviceWatchEveryMs = 3000;
    private long _nextDeviceWatchAt;
    private bool _deviceWatchInFlight;
    private volatile bool _deviceWatchSettled;
    private bool _devicesSeen;
    private string[] _seenInputs = Array.Empty<string>();
    private string[] _seenOutputs = Array.Empty<string>();
    private Task<IReadOnlyList<IAudioEndpointInput>>? _endpointScan;

    public int DeviceListVersion { get; private set; }

    private void WatchDevices()
    {
        var platform = DevicePlatform;
        if (platform == null || _shutdown)
            return;
        TakeEndpointScan();
        if (_deviceWatchInFlight)
        {
            if (!_deviceWatchSettled)
                return;
            _deviceWatchInFlight = false;
            CompareDevices(platform);
            return;
        }
        long now = Environment.TickCount64;
        if (now < _nextDeviceWatchAt)
            return;
        _nextDeviceWatchAt = now + DeviceWatchEveryMs;
        _deviceWatchSettled = false;
        _deviceWatchInFlight = true;
        try
        {
            platform.Refresh();
            platform.Settled(() => _deviceWatchSettled = true);
        }
        catch (Exception ex)
        {
            _deviceWatchInFlight = false;
            Logging.Logger.Warn($"AudioSystem: the device watch could not list the audio devices: {ex.Message}");
        }
    }

    private void CompareDevices(IAudioDevicePlatform platform)
    {
        var inputs = Snapshot(platform.InputDevices);
        var outputs = Snapshot(platform.OutputDevices);
        if (!_devicesSeen)
        {
            _devicesSeen = true;
            _seenInputs = inputs;
            _seenOutputs = outputs;
            return;
        }
        bool inputsChanged = !Same(inputs, _seenInputs);
        bool outputsChanged = !Same(outputs, _seenOutputs);
        if (!inputsChanged && !outputsChanged)
            return;
        Logging.Logger.Log($"AudioSystem: audio devices changed{Difference("input", _seenInputs, inputs)}{Difference("output", _seenOutputs, outputs)}");
        _seenInputs = inputs;
        _seenOutputs = outputs;
        DeviceListVersion++;
        ApplyDeviceSelection();
        ScanEndpoints();
    }

    private static string[] Snapshot(IReadOnlyList<string> names)
    {
        var copy = new string[names.Count];
        for (int i = 0; i < copy.Length; i++)
            copy[i] = names[i];
        Array.Sort(copy, StringComparer.Ordinal);
        return copy;
    }

    private static bool Same(string[] a, string[] b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static string Difference(string kind, string[] before, string[] now)
    {
        var text = new System.Text.StringBuilder();
        foreach (var name in now)
            if (Array.BinarySearch(before, name, StringComparer.Ordinal) < 0)
                text.Append($", {kind} in: {name}");
        foreach (var name in before)
            if (Array.BinarySearch(now, name, StringComparer.Ordinal) < 0)
                text.Append($", {kind} gone: {name}");
        return text.ToString();
    }

    private void ScanEndpoints()
    {
        if (_endpointScan != null)
            return;
        if (OperatingSystem.IsWindows())
            _endpointScan = Task.Run(Lumora.Audio.Wasapi.WasapiEndpoints.Enumerate);
        else if (OperatingSystem.IsLinux() && !Engine.IsMobilePlatform)
            _endpointScan = Task.Run(Lumora.Audio.Pulse.PulseEndpoints.Enumerate);
    }

    private void TakeEndpointScan()
    {
        var scan = _endpointScan;
        if (scan == null || !scan.IsCompleted)
            return;
        _endpointScan = null;
        if (!scan.IsCompletedSuccessfully)
            return;
        foreach (var endpoint in scan.Result)
        {
            bool known = false;
            for (int i = 0; i < _inputs.Count && !known; i++)
            {
                known = _inputs[i].Device is IAudioEndpointInput had && had.Kind == endpoint.Kind
                    && string.Equals(had.DeviceId, endpoint.DeviceId, StringComparison.Ordinal);
            }
            if (known || _shutdown)
            {
                (endpoint as IDisposable)?.Dispose();
                continue;
            }
            Logging.Logger.Log($"AudioSystem: {endpoint.Name} can be captured now");
            RegisterAudioInput(new AudioInput(endpoint));
        }
    }

    public event Action<AudioInput>? AudioInputAdded;

    public void RegisterAudioInput(AudioInput input)
    {
        if (input == null || _shutdown || _inputs.Contains(input))
            return;

        input.TargetSampleRate = Simulator.SampleRate;
        input.ApplySettings(_voiceFilter);
        _inputs.Add(input);
        AudioInputAdded?.Invoke(input);
    }

    private VoiceFilterSettings _voiceFilter = VoiceFilterSettings.Default;

    // CHANNEL VIEWS
    // a pick out of an input wider than stereo is an input of its own over the same device, made once per pick and
    // kept
    // so a stream flipping its pick back and forth isnt a new device thread every time -xlinka
    private readonly Dictionary<(AudioInput Input, int First, int Count), AudioInput> _channelViews = new();

    // channels of an input wider than stereo, count of them from first where 0 runs to the last, as an input of its
    // own
    // null for an input thats stereo or less, pick from its frames instead
    public AudioInput? ChannelView(AudioInput input, int first, int count)
    {
        if (input == null || _shutdown || input.ChannelCount <= 2 || input.Device is not IAudioChannelCapture)
            return null;
        var key = (input, System.Math.Max(0, first), System.Math.Max(0, count));
        if (_channelViews.TryGetValue(key, out var view))
            return view;
        view = new AudioInput(new AudioChannelPick(input.Device, key.Item2, key.Item3))
        {
            TargetSampleRate = Simulator.SampleRate,
        };
        view.ApplySettings(_voiceFilter);
        _channelViews[key] = view;
        return view;
    }

    // on windows a wider than stereo device gets a native layout stream with platform output stopped, stereo keeps
    // platform output
    // reprobe for device changes, the system default moving and failures - xlinka
    private const long ProbeEveryMs = 5000;
    private const long ProbeFailedEveryMs = 1000;

    private IAudioDeviceOutput? _platformOutput;
    private Lumora.Audio.Wasapi.WasapiEndpointOutput? _speakerOutput;
    private Task<SpeakerProbe>? _probe;
    private long _nextProbeAt;
    private long _nextFailedProbeAt;
    private bool _probed;
    private AudioSpeakerSetup _probedSetup;
    private string _probedDevice = string.Empty;

    private readonly record struct SpeakerProbe(string? EndpointId, string? Name, uint Mask, AudioSpeakerSetup Setup, string Device);

    // what is playing now
    public AudioSpeakerLayout SpeakerLayout => Simulator.PrimaryOutput.Layout;

    // layout the output device reports, null before the probe or where it can't be read
    public AudioSpeakerLayout? DeviceSpeakers { get; private set; }

    // only Windows can be fed past stereo, everything else plays stereo
    public static bool CanPlaySurround => OperatingSystem.IsWindows();

    private void ApplySpeakers()
    {
        if (_platformOutput == null || !CanPlaySurround)
            return;

        if (_probe != null)
        {
            if (!_probe.IsCompleted)
                return;
            var result = _probe.IsCompletedSuccessfully ? _probe.Result : default;
            _probe = null;
            Route(result);
        }

        var setup = EngineSettings.SpeakerLayout;
        string device = EngineSettings.AudioOutputDevice;
        long now = Environment.TickCount64;
        bool changed = !_probed || setup != _probedSetup || !string.Equals(device, _probedDevice, StringComparison.Ordinal);
        bool failed = _speakerOutput != null && (_speakerOutput.HasFailed || !_speakerOutput.IsPlaying);
        bool due = now >= _nextProbeAt || (failed && now >= _nextFailedProbeAt);
        if (!changed && !due)
            return;

        _probed = true;
        _probedSetup = setup;
        _probedDevice = device;
        if (setup == AudioSpeakerSetup.Stereo)
        {
            UsePlatformOutput();
            _nextProbeAt = long.MaxValue;
            return;
        }
        _nextFailedProbeAt = now + ProbeFailedEveryMs;
        _nextProbeAt = device.Length == 0 ? now + ProbeEveryMs : long.MaxValue;
        _probe = Task.Run(() => Probe(setup, device));
    }

    // worker thread. finds the endpoint for the picker's device name and its speaker setup
    private static SpeakerProbe Probe(AudioSpeakerSetup setup, string device)
    {
        var endpoint = Lumora.Audio.Wasapi.WasapiEndpoints.FindOutput(device);
        if (endpoint is not { } found)
            return new SpeakerProbe(null, null, 0, setup, device);
        uint mask = Lumora.Audio.Wasapi.WasapiEndpoints.ProbeSpeakerMask(found.Id);
        return new SpeakerProbe(found.Id, found.Name, mask, setup, device);
    }

    private void Route(SpeakerProbe probe)
    {
        // choice changed during the probe, it gets probed again separately
        if (probe.Setup != EngineSettings.SpeakerLayout || !string.Equals(probe.Device, EngineSettings.AudioOutputDevice, StringComparison.Ordinal))
            return;
        DeviceSpeakers = probe.Mask != 0 ? AudioSpeakerLayout.FromMask(probe.Mask & FloorSpeakers) : null;
        var layout = Choose(probe.Setup, probe.Mask);
        if (probe.EndpointId == null || !layout.IsSurround)
        {
            UsePlatformOutput();
            return;
        }
        var current = _speakerOutput;
        if (current != null && current.IsPlaying && !current.HasFailed
            && string.Equals(current.EndpointId, probe.EndpointId, StringComparison.Ordinal) && ReferenceEquals(current.Layout, layout))
            return;

        var next = new Lumora.Audio.Wasapi.WasapiEndpointOutput(probe.EndpointId, probe.Name, layout, Engine.IsMobilePlatform ? 3072 : 1536);
        _speakerOutput = next;
        // the setter stops whatever played before and starts this one, on this thread
        Simulator.PrimaryOutput.Device = next;
        if (!next.IsPlaying)
        {
            Logging.Logger.Warn($"AudioSystem: {probe.Name} would not open in {layout.Name}, staying on stereo");
            _speakerOutput = null;
            Simulator.PrimaryOutput.Device = _platformOutput;
            next.Dispose();
        }
        else
        {
            Logging.Logger.Log($"AudioSystem: playing {layout.Name} on {probe.Name}");
        }
        current?.Dispose();
    }

    private void UsePlatformOutput()
    {
        var speakers = _speakerOutput;
        if (speakers == null)
            return;
        _speakerOutput = null;
        Simulator.PrimaryOutput.Device = _platformOutput;
        speakers.Dispose();
        Logging.Logger.Log("AudioSystem: playing stereo on the platform device");
    }

    // floor speakers only, the mixer has nothing for ceiling ones and Windows folds them away
    private const uint FloorSpeakers = 0x7FF;

    private static AudioSpeakerLayout Choose(AudioSpeakerSetup setup, uint deviceMask)
    {
        switch (setup)
        {
            case AudioSpeakerSetup.Stereo:
                return AudioSpeakerLayout.Stereo;
            case AudioSpeakerSetup.Quad:
                return AudioSpeakerLayout.Quad;
            case AudioSpeakerSetup.Surround51:
                // whichever 5.1 the device is, else the side one Windows sets up by default
                return deviceMask == AudioSpeakerLayout.Surround51Mask ? AudioSpeakerLayout.Surround51 : AudioSpeakerLayout.Surround51Side;
            case AudioSpeakerSetup.Surround71:
                return AudioSpeakerLayout.Surround71;
            default:
                if (deviceMask == 0)
                    return AudioSpeakerLayout.Stereo;
                var device = AudioSpeakerLayout.FromMask(deviceMask & FloorSpeakers);
                return device.IsSurround ? device : AudioSpeakerLayout.Stereo;
        }
    }

    // PER-CATEGORY VOLUMES -xlinka
    private readonly Dictionary<string, float> _categoryVolumes = new(StringComparer.Ordinal);

    // not persisted, EngineSettings has no collection shape, annoyingly. a block lasts the session -xlinka
    private readonly HashSet<string> _blockedAudioUsers = new(StringComparer.Ordinal);

    public float WhisperAttenuationVolume => Clamp01(EngineSettings.WhisperAttenuationVolume);

    public bool IsMuted => EngineSettings.MicrophoneMuted;

    public void SetCategoryVolume(string category, float volume)
    {
        if (string.IsNullOrEmpty(category))
            return;
        _categoryVolumes[category] = float.IsNaN(volume) ? 0f : System.Math.Clamp(volume, 0f, User.MaxLocalVolume);
    }

    public bool TryGetCategoryVolume(string category, out float volume)
    {
        if (!string.IsNullOrEmpty(category))
            return _categoryVolumes.TryGetValue(category, out volume);
        volume = 1f;
        return false;
    }

    public float GetCategoryVolume(string category)
        => TryGetCategoryVolume(category, out float volume) ? volume : 1f;

    public bool IsAudioBlocked(string key)
        => !string.IsNullOrEmpty(key) && _blockedAudioUsers.Contains(key);

    public void SetAudioBlocked(string key, bool blocked)
    {
        if (string.IsNullOrEmpty(key))
            return;
        if (blocked)
            _blockedAudioUsers.Add(key);
        else
            _blockedAudioUsers.Remove(key);
    }

    private string _streamDeviceId = string.Empty;
    private IAudioDeviceOutput? _streamDevice;

    public bool HasStreamOutput => _streamDevice != null;

    private void ApplyStreamOutput()
    {
        string wanted = EngineSettings.StreamOutputDevice;
        if (string.Equals(wanted, _streamDeviceId, StringComparison.Ordinal))
            return;
        _streamDeviceId = wanted;
        var previous = _streamDevice;
        _streamDevice = StreamOutputs.Open(wanted);
        Simulator.StreamOutput.Device = _streamDevice;
        (previous as IDisposable)?.Dispose();
    }

    // ears sending to the stream device, while any do the machine's own ears stay off it
    internal readonly HashSet<Lumora.Core.Components.Audio.AudioListener> StreamingEars = new();

    public void Update()
    {
        _master = EngineSettings.MasterMuted ? 0f : Level(EngineSettings.MasterVolume, SettingsCatalog.MasterVolume);
        _soundEffect = EngineSettings.SoundEffectMuted ? 0f : Level(EngineSettings.SoundEffectVolume, SettingsCatalog.SoundEffectVolume);
        _multimedia = EngineSettings.MultimediaMuted ? 0f : Level(EngineSettings.MultimediaVolume, SettingsCatalog.MultimediaVolume);
        _voice = EngineSettings.VoiceMuted ? 0f : Level(EngineSettings.VoiceVolume, SettingsCatalog.VoiceVolume);
        _ui = EngineSettings.UIMuted ? 0f : Level(EngineSettings.UIVolume, SettingsCatalog.UIVolume);

        if (IsLocalUserWhispering())
        {
            float attenuation = WhisperAttenuationVolume;
            _soundEffect *= attenuation;
            _multimedia *= attenuation;
            _ui *= attenuation;
        }

        Simulator.PrimaryOutput.Volume = _master;
        Simulator.PrimaryOutput.MonoAudio = EngineSettings.MonoAudio;
        Simulator.PrimaryOutput.Balance = EngineSettings.AudioBalance;
        Simulator.StreamOutput.Volume = _master;
        ApplyStreamOutput();
        ApplySpeakers();
        WatchDevices();
        StreamingEars.RemoveWhere(static ear => ear.IsDestroyed || ear.Voice == null);

        if (_inputs.Count > 0)
        {
            _voiceFilter.Normalization = EngineSettings.VoiceNormalization;
            _voiceFilter.NoiseSuppression = EngineSettings.NoiseSuppression;
            _voiceFilter.GateThreshold = EngineSettings.NoiseGateThreshold;
            _voiceFilter.GateAttack = EngineSettings.NoiseGateAttack;
            _voiceFilter.GateHold = EngineSettings.NoiseGateHold;
            _voiceFilter.GateRelease = EngineSettings.NoiseGateRelease;
            _voiceFilter.TargetLevel = EngineSettings.VoiceTargetLevel;
            _voiceFilter.MicrophoneGain = EngineSettings.MicrophoneGain;

            for (int i = 0; i < _inputs.Count; i++)
                _inputs[i].ApplySettings(_voiceFilter);
        }
    }

    private static bool IsLocalUserWhispering()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        var user = world?.LocalUser;
        return user != null && user.ActiveVoiceMode == VoiceMode.Whisper;
    }

    public float GetGroupVolume(AudioMixGroup group) => group switch
    {
        AudioMixGroup.Effects => _soundEffect,
        AudioMixGroup.Media => _multimedia,
        AudioMixGroup.Voice => _voice,
        AudioMixGroup.UI => _ui,
        _ => 1f,
    };

    public void Shutdown()
    {
        if (_shutdown)
            return;
        _shutdown = true;
        IsInitialized = false;

        for (int i = 0; i < _inputs.Count; i++)
            _inputs[i].Dispose();
        _inputs.Clear();
        foreach (var view in _channelViews.Values)
            view.Dispose();
        _channelViews.Clear();
        AudioInputAdded = null;
        _categoryVolumes.Clear();
        _blockedAudioUsers.Clear();

        Simulator.Stop();
        Simulator.Dispose();
        (_streamDevice as IDisposable)?.Dispose();
        _streamDevice = null;
        _speakerOutput?.Dispose();
        _speakerOutput = null;
    }

    public void Dispose() => Shutdown();

    private static float Clamp01(float value)
        => float.IsNaN(value) ? 0f : (value < 0f ? 0f : (value > 1f ? 1f : value));

    private static float Level(float value, in SettingRange range)
        => float.IsNaN(value) ? 0f : range.Clamp(value);
}
