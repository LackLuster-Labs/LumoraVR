// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core.Media;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks.Video;

// godot players only output to buses, so each video gets its own muted bus and the samples go through our
// mixer. bus effects run before the mute - xlinka
public sealed class TheoraBackend : IVideoDecoderBackend
{
    private const string BusPrefix = "LumoraVideo";
    private const float CaptureSeconds = 0.5f;

    private static int _busCount;

    private readonly Node _host;
    private string _bus = string.Empty;
    private AudioEffectCapture? _capture;
    private IVideoAudioSink? _sink;
    private float[] _samples = Array.Empty<float>();

    private VideoStreamPlayer? _player;
    private bool _readyRaised;
    private bool _failed;
    private bool _finished;
    private string _source = string.Empty;

    private bool _wantPlay = true;
    private bool _wantLoop;
    private double _wantPosition;
    private float _wantSpeed = 1f;
    private float _volume = 1f;
    private double _lastSeekSeconds;
    private float _clockError;

    public TheoraBackend(Node host)
    {
        _host = host;
    }

    public string EngineName => MediaServices.EngineNative;

    public float ClockDrift => _clockError;
    public VideoStats Stats => default;

    public event Action<VideoReadyInfo>? Ready;
    public event Action<string>? Failed;
    // never raised, Godot's player lists no tracks and draws no subtitles so the player shows nothing to pick
    public event Action<VideoTrackState>? TracksChanged
    {
        add { }
        remove { }
    }

    public void Open(string source, string? audioSource, int? audioTrackIndex, int? subtitleTrackIndex, bool isStream, bool isLive, int maxWidth, int maxHeight, VideoSourceHints hints)
    {
        _source = source ?? string.Empty;

        string path = ResolvePath(_source);
        if (path.Length == 0)
        {
            Fail("the built-in decoder plays local Ogg Theora files only");
            return;
        }
        if (!FileAccess.FileExists(path))
        {
            Fail($"file not found: {path}");
            return;
        }

        try
        {
            OpenBus();
            _player = new VideoStreamPlayer
            {
                Name = "VideoTheora",
                Visible = false,
                Expand = false,
                Bus = _capture != null ? _bus : "Master",
                VolumeDb = 0f,
                ProcessMode = Node.ProcessModeEnum.Always,
                Stream = new VideoStreamTheora { File = path },
            };
            _player.Finished += OnFinished;
            _host.AddChild(_player);

            if (audioTrackIndex.HasValue)
                _player.AudioTrack = audioTrackIndex.Value;

            ConfigureSink();
            ApplyFlatVolume();
            _player.Play();
        }
        catch (Exception ex)
        {
            Fail($"the built-in decoder could not open the file: {ex.Message}");
        }
    }

    public void UpdateState(bool play, bool loop, double position, float speed)
    {
        _wantPlay = play;
        _wantLoop = loop;
        _wantPosition = position;
        _wantSpeed = speed;
    }

    public void SetVolume(float volume)
    {
        _volume = volume;
        _sink?.SetVolume(volume);
        ApplyFlatVolume();
    }

    // only when no bus of its own could be made and the player plays straight to the master bus
    private void ApplyFlatVolume()
    {
        if (_capture != null || _player == null || !GodotObject.IsInstanceValid(_player)) return;
        _player.VolumeDb = _volume <= 0.0001f ? -80f : (float)(20.0 * System.Math.Log10(System.Math.Clamp(_volume, 0.0001f, 4f)));
    }

    // takes effect on the next buffer
    public void SetAudioTrack(int? index)
    {
        if (_player == null || index == null || !GodotObject.IsInstanceValid(_player)) return;
        _player.AudioTrack = index.Value;
    }

    public void SetSubtitleTrack(int? index)
    {
    }

    public void SetAudioSink(IVideoAudioSink? sink)
    {
        if (ReferenceEquals(sink, _sink))
            return;
        _sink?.Flush();
        _sink = sink;
        ConfigureSink();
    }

    private void ConfigureSink()
    {
        var sink = _sink;
        if (sink == null)
            return;
        sink.Configure(2, (int)AudioServer.GetMixRate());
        sink.SetVolume(_volume);
    }

    private void OpenBus()
    {
        if (_capture != null)
            return;
        try
        {
            _bus = $"{BusPrefix}{++_busCount}";
            int index = AudioServer.BusCount;
            AudioServer.AddBus(index);
            AudioServer.SetBusName(index, _bus);
            AudioServer.SetBusSend(index, "Master");
            AudioServer.SetBusMute(index, true);
            var capture = new AudioEffectCapture { BufferLength = CaptureSeconds };
            AudioServer.AddBusEffect(index, capture);
            _capture = capture;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TheoraBackend: no bus of its own ({ex.Message}), the sound plays flat on the master bus");
            CloseBus();
        }
    }

    private void CloseBus()
    {
        _capture = null;
        if (_bus.Length == 0)
            return;
        int index = AudioServer.GetBusIndex(_bus);
        if (index > 0)
            AudioServer.RemoveBus(index);
        _bus = string.Empty;
    }

    // main thread once a frame. what the bus heard since the last frame, stereo at the mix rate
    private void PumpAudio()
    {
        var capture = _capture;
        if (capture == null)
            return;
        int frames = capture.GetFramesAvailable();
        if (frames <= 0)
            return;
        var buffer = capture.GetBuffer(frames);
        var sink = _sink;
        if (sink == null || buffer.Length == 0)
            return;
        int count = buffer.Length * 2;
        if (_samples.Length < count)
            _samples = new float[count];
        for (int i = 0; i < buffer.Length; i++)
        {
            _samples[i * 2] = buffer[i].X;
            _samples[i * 2 + 1] = buffer[i].Y;
        }
        sink.Push(new ReadOnlySpan<float>(_samples, 0, count));
    }

    private void DropAudio()
    {
        _capture?.ClearBuffer();
        _sink?.Flush();
    }

    public void Tick(IVideoFrameTarget target)
    {
        var player = _player;
        if (player == null || !GodotObject.IsInstanceValid(player)) return;

        var texture = player.GetVideoTexture();
        if (texture != null && texture.GetWidth() > 0)
        {
            target.PresentTexture(texture, texture.GetWidth(), texture.GetHeight());

            if (!_readyRaised)
            {
                _readyRaised = true;
                double length = player.GetStreamLength();
                bool live = length <= 0.0;
                Ready?.Invoke(new VideoReadyInfo(
                    live ? double.PositiveInfinity : length,
                    texture.GetWidth(),
                    texture.GetHeight(),
                    false,
                    EngineName,
                    Array.Empty<VideoAudioTrack>(),
                    live));
            }
        }

        ApplyTransport(player);
        PumpAudio();
    }

    private void ApplyTransport(VideoStreamPlayer player)
    {
        player.Loop = _wantLoop;

        float speed = _wantSpeed <= 0f ? 1f : _wantSpeed;
        if (System.Math.Abs(player.SpeedScale - speed) > 0.01f)
            player.SpeedScale = speed;

        if (_finished)
        {
            _finished = false;
            if (_wantLoop)
                player.Play();
        }

        if (_wantPlay)
        {
            if (!player.IsPlaying())
                player.Play();
            else if (player.Paused)
                player.Paused = false;
        }
        else if (player.IsPlaying() && !player.Paused)
        {
            player.Paused = true;
        }

        ChaseClock(player);
    }

    private void ChaseClock(VideoStreamPlayer player)
    {
        if (!_wantPlay || !player.IsPlaying())
        {
            _clockError = 0f;
            return;
        }

        double decoderPosition = player.StreamPosition;
        double drift = decoderPosition - _wantPosition;
        _clockError = (float)drift;

        if (System.Math.Abs(drift) <= 0.5)
            return;

        double now = global::Godot.Time.GetTicksMsec() / 1000.0;
        if (now - _lastSeekSeconds < 1.0)
            return;

        _lastSeekSeconds = now;
        player.StreamPosition = _wantPosition;
        DropAudio();
    }

    private void OnFinished() => _finished = true;

    public void Stop()
    {
        DropAudio();
        if (_player == null || !GodotObject.IsInstanceValid(_player)) return;
        _player.Stop();
    }

    public void Dispose()
    {
        var player = _player;
        _player = null;
        DropAudio();
        _sink = null;
        if (player != null && GodotObject.IsInstanceValid(player))
        {
            player.Finished -= OnFinished;
            player.Stop();
            player.QueueFree();
        }
        CloseBus();
    }

    // FileAccess takes res://, user:// and plain OS paths. unwrap file:// first, anything else is a network source
    // Theora cant open
    private static string ResolvePath(string source)
    {
        if (string.IsNullOrEmpty(source))
            return string.Empty;

        if (source.StartsWith("res://", StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
            return source;

        if (source.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(source, UriKind.Absolute, out var uri))
            return uri.LocalPath;

        if (source.Contains("://", StringComparison.Ordinal))
            return string.Empty;

        return source;
    }

    private void Fail(string reason)
    {
        if (_failed) return;
        _failed = true;
        LumoraLogger.Warn($"TheoraBackend: {reason} ({_source})");
        Failed?.Invoke(reason);
    }
}
