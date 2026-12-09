// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Godot;
using Lumora.Audio;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot;

// polled, opened, closed and named on the audio lane only. every one of those calls can wait on the platform drivers
// lock and a device reopening holds it for seconds, so the frame only ever reads what the lane last saw
// upper layers treat the lane as the capture thread so never touch the datamodel from it -xlinka
public sealed class GodotAudioDeviceInput : IAudioDeviceInput
{
    private const string SystemDefault = "Default";

    private volatile bool _started;
    private volatile bool _open;
    private volatile int _sampleRate = 48000;
    private volatile string _device = SystemDefault;

    public GodotAudioDeviceInput()
    {
        GodotAudioLane.Lane.Tick = Poll;
        GodotAudioLane.Lane.Post(ReadDevice);
    }

    public event AudioSamplesHandler? SamplesCaptured;

    public string Name => _device;

    public string DeviceId => Name;

    // input device rate the server fills its ring at, not the mixer rate. the voice chain resamples
    public int SampleRate => _sampleRate;

    public bool IsSystemDefault => string.Equals(_device, SystemDefault, StringComparison.Ordinal);

    public bool IsCapturing => _started;

    public void Start()
    {
        if (_started)
            return;
        _started = true;
        GodotAudioLane.Lane.Post(Open);
    }

    public void Stop()
    {
        if (!_started)
            return;
        _started = false;
        GodotAudioLane.Lane.Post(Close);
    }

    // LANE ONLY FROM HERE DOWN

    internal void ReadDevice()
    {
        try
        {
            var device = AudioServer.InputDevice;
            _device = string.IsNullOrEmpty(device) ? SystemDefault : device;
        }
        catch (Exception)
        {
            _device = SystemDefault;
        }
    }

    internal void ChangeDevice(string device)
    {
        // stop before asking the driver to replace the capture client - xlinka
        CloseDevice();
        try
        {
            AudioServer.InputDevice = device;
        }
        finally
        {
            if (_started)
                Open();
            else
                ReadDevice();
        }
    }

    // a device-list change can require recreating the default capture stream
    internal void Reopen()
    {
        if (!_started)
            return;
        CloseDevice();
        Open();
    }

    private void Open()
    {
        if (!_started)
            return;

        try
        {
            if (!_open)
            {
                var error = AudioServer.SetInputDeviceActive(true);
                if (error != Error.Ok)
                {
                    LumoraLogger.Warn($"GodotAudioDeviceInput: the audio server would not open the microphone ({error}); it stays closed");
                    _started = false;
                    return;
                }
                _open = true;
            }

            int rate;
            try
            {
                rate = (int)AudioServer.GetInputMixRate();
                if (rate <= 0)
                    rate = (int)AudioServer.GetMixRate();
            }
            catch
            {
                rate = 48000;
            }
            _sampleRate = rate > 0 ? rate : 48000;
            ReadDevice();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"GodotAudioDeviceInput: could not open the microphone: {ex.Message}");
            _started = false;
        }
    }

    private void Close()
    {
        // a Start that landed after this close was posted wins, its device stays open
        if (_started)
            return;
        CloseDevice();
    }

    private void CloseDevice()
    {
        if (!_open)
            return;
        _open = false;
        try
        {
            AudioServer.SetInputDeviceActive(false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotAudioDeviceInput: could not close the microphone cleanly: {ex.Message}");
        }
    }

    // ring drains with or without a listener so a late listener skips seconds of old room
    private void Poll()
    {
        if (!_started || !_open)
            return;

        try
        {
            int available = AudioServer.GetInputFramesAvailable();
            if (available <= 0)
                return;

            var frames = AudioServer.GetInputFrames(available);
            var handler = SamplesCaptured;
            if (frames == null || frames.Length == 0 || handler == null)
                return;

            // StereoSample and Vector2 are both two sequential floats, so cast the span, no copy
            handler(MemoryMarshal.Cast<Vector2, StereoSample>(frames.AsSpan()));
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotAudioDeviceInput: dropped a capture block: {ex.Message}");
        }
    }
}
