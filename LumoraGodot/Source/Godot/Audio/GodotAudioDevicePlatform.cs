// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Audio;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot;

// platforms "Default" never resolves to a device so its an empty name going up and back going down
// unplugged choice falls back to system default. capture stops before the driver gets a replacement device;
// the generator playback is recreated on the main thread after an output switch
// listing, reading and setting devices all happen on the audio lane, the device name calls take the drivers lock
// and listing talks to the system audio service which takes its sweet time while a device is arriving -xlinka
public sealed class GodotAudioDevicePlatform : IAudioDevicePlatform
{
    private const string SystemDefault = "Default";

    private readonly GodotAudioDeviceInput? _input;
    private readonly GodotAudioDeviceOutput? _output;

    private volatile string[] _inputDevices = Array.Empty<string>();
    private volatile string[] _outputDevices = Array.Empty<string>();
    private volatile string _currentInput = SystemDefault;
    private volatile string _currentOutput = SystemDefault;
    private volatile IReadOnlyDictionary<string, string> _labels = NoLabels;

    private static readonly IReadOnlyDictionary<string, string> NoLabels = new Dictionary<string, string>();

    public GodotAudioDevicePlatform(GodotAudioDeviceInput? input, GodotAudioDeviceOutput? output)
    {
        _input = input;
        _output = output;
        // boot, nothing is drawing yet, and the settings page wants the lists the moment it builds
        RefreshOnLane();
    }

    public IReadOnlyList<string> InputDevices => _inputDevices;

    public IReadOnlyList<string> OutputDevices => _outputDevices;

    public string CurrentInputDevice => Shown(_currentInput);

    public string CurrentOutputDevice => Shown(_currentOutput);

    public string DeviceLabel(string device)
        => device != null && _labels.TryGetValue(device, out var label) ? label : device ?? string.Empty;

    public void Refresh() => GodotAudioLane.Lane.Post(RefreshOnLane);

    public void Settled(Action done)
    {
        if (done != null)
            GodotAudioLane.Lane.Post(done);
    }

    public void ApplyInput(string? deviceName) => GodotAudioLane.Lane.Post(() => ApplyInputOnLane(deviceName));

    public void ApplyOutput(string? deviceName) => GodotAudioLane.Lane.Post(() => ApplyOutputOnLane(deviceName));

    // LANE ONLY FROM HERE DOWN, the constructor aside

    // the core watch calls this every few seconds, so it only logs when something moved
    // on system default the driver follows a new default by itself but our stream and playback stay on the old one,
    // same as a switch, so they get recreated when the default moves. Windows says which device is default, off
    // Windows a change in the lists is taken as it moving -xlinka
    private void RefreshOnLane()
    {
        var inputs = Enumerate(static () => AudioServer.GetInputDeviceList());
        var outputs = Enumerate(static () => AudioServer.GetOutputDeviceList());
        bool first = !_listed;
        bool inputsChanged = first || !Same(inputs, _inputDevices);
        bool outputsChanged = first || !Same(outputs, _outputDevices);
        string? defaultOutput = DefaultOutputId();
        bool defaultMoved = !first && (defaultOutput != null ? !string.Equals(defaultOutput, _defaultOutput, StringComparison.Ordinal) : outputsChanged);
        _listed = true;
        _defaultOutput = defaultOutput;
        if (inputsChanged || outputsChanged)
            _labels = Labels(inputs, outputs);
        _inputDevices = inputs;
        _outputDevices = outputs;
        _currentInput = Read(() => AudioServer.InputDevice);
        _currentOutput = Read(() => AudioServer.OutputDevice);
        if (inputsChanged || outputsChanged)
            LumoraLogger.Log($"Audio devices: {_inputDevices.Length} input, {_outputDevices.Length} output"
                + (first ? $", {DriverName()} driver" : string.Empty));
        if (first)
            return;

        if (defaultMoved && IsSystemDefault(_currentOutput) && _output != null)
        {
            LumoraLogger.Log("Audio: system default output moved, playback follows it");
            _output.Stop();
            _output.Start();
        }
        if (inputsChanged && IsSystemDefault(_currentInput) && _input != null)
        {
            _input.ReadDevice();
            _input.Reopen();
        }
    }

    private bool _listed;
    private string? _defaultOutput;

    private static bool IsSystemDefault(string device)
        => string.IsNullOrEmpty(device) || string.Equals(device, SystemDefault, StringComparison.Ordinal);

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

    // null where the platform cant say
    private static string? DefaultOutputId()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            foreach (var output in Lumora.Audio.Wasapi.WasapiEndpoints.EnumerateOutputs())
            {
                if (output.IsDefault)
                    return output.Id;
            }
            return string.Empty;
        }
        catch
        {
            return null;
        }
    }

    private static string DriverName()
    {
        try
        {
            string name = AudioServer.GetDriverName();
            return string.IsNullOrEmpty(name) ? "no" : name;
        }
        catch
        {
            return "unknown";
        }
    }

    // the linux sound server lists devices by node name, alsa_output.pci-0000_0c_00.4.analog-stereo and the like,
    // which reads as raw ALSA even on pipewire. the servers own description goes in the lists instead and the name
    // stays the id. two alike, a pair of the same headset, keep the node name on so theyre told apart. the PipeWire
    // driver lists the same node names -xlinka
    private static IReadOnlyDictionary<string, string> Labels(string[] inputs, string[] outputs)
    {
        if (!OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() || DriverName() is not ("PulseAudio" or "PipeWire"))
            return NoLabels;
        var known = Lumora.Audio.Pulse.PulseEndpoints.DeviceLabels();
        if (known.Count == 0)
            return NoLabels;
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        Add(inputs);
        Add(outputs);
        return labels;

        void Add(string[] devices)
        {
            var uses = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string device in devices)
            {
                if (known.TryGetValue(device, out var label))
                    uses[label] = uses.GetValueOrDefault(label) + 1;
            }
            foreach (string device in devices)
            {
                if (known.TryGetValue(device, out var label))
                    labels[device] = uses[label] > 1 ? $"{label} ({device})" : label;
            }
        }
    }

    // resolved here not when posted, a refresh posted just before has its lists in by now
    private void ApplyInputOnLane(string? deviceName)
    {
        string target = Resolve(deviceName, _inputDevices);
        try
        {
            if (AudioServer.InputDevice == target)
            {
                // current can lag the last request, picking it again has to cancel that request - xlinka
                AudioServer.InputDevice = target;
                _currentInput = target;
                return;
            }
            LumoraLogger.Log($"Audio: switching input to {Describe(target)}");
            if (_input != null)
                _input.ChangeDevice(target);
            else
                AudioServer.InputDevice = target;
            _currentInput = target;

            LumoraLogger.Debug($"Audio: input device -> {Describe(target)}");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotAudioDevicePlatform: could not switch the input device: {ex.Message}");
        }
    }

    private void ApplyOutputOnLane(string? deviceName)
    {
        string target = Resolve(deviceName, _outputDevices);
        try
        {
            if (AudioServer.OutputDevice == target)
            {
                AudioServer.OutputDevice = target;
                _currentOutput = target;
                return;
            }
            LumoraLogger.Log($"Audio: switching output to {Describe(target)}");
            AudioServer.OutputDevice = target;
            _currentOutput = target;

            // the player is node work so these hand themselves to the main thread, in order
            var output = _output;
            if (output != null)
            {
                output.Stop();
                output.Start();
            }

            LumoraLogger.Debug($"Audio: output device -> {Describe(target)}");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotAudioDevicePlatform: could not switch the output device: {ex.Message}");
        }
    }

    private static string Describe(string device)
        => string.Equals(device, SystemDefault, StringComparison.Ordinal) ? "system default" : device;

    private static string Shown(string device)
        => string.IsNullOrEmpty(device) || string.Equals(device, SystemDefault, StringComparison.Ordinal) ? string.Empty : device;

    private static string Resolve(string? deviceName, string[] known)
    {
        if (string.IsNullOrEmpty(deviceName))
            return SystemDefault;
        for (int i = 0; i < known.Length; i++)
        {
            if (string.Equals(known[i], deviceName, StringComparison.Ordinal))
                return deviceName;
        }
        return SystemDefault;
    }

    private static string[] Enumerate(Func<string[]> read)
    {
        string[] raw;
        try
        {
            raw = read() ?? Array.Empty<string>();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotAudioDevicePlatform: could not list the audio devices: {ex.Message}");
            return Array.Empty<string>();
        }

        var kept = new List<string>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            string name = raw[i];
            if (string.IsNullOrEmpty(name) || string.Equals(name, SystemDefault, StringComparison.Ordinal))
                continue;
            kept.Add(name);
        }
        return kept.ToArray();
    }

    private static string Read(Func<string> get)
    {
        try
        {
            string device = get();
            return string.IsNullOrEmpty(device) ? SystemDefault : device;
        }
        catch
        {
            return SystemDefault;
        }
    }
}
