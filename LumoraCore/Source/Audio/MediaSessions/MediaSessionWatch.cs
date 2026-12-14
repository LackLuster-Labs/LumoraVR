// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading;
using Lumora.Core.Assets;
using Lumora.Core.Photos;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Audio;

// keep blocking COM/D-Bus calls and cover resizing off the world thread - xlinka
public sealed class MediaSessionWatch : IDisposable
{
    public const int CoverSize = 128;

    // apps hand the new title over before the new cover, cheers, so a changed track gets read a few more times -xlinka
    private const int SettleReads = 3;
    private const float CoverQuality = 0.85f;
    private const int DecodeCap = CoverSize * 4;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan AfterCommand = TimeSpan.FromSeconds(0.3);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(5);

    private readonly IMediaSessionSource _source;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<MediaCommand> _commands = new();
    private volatile bool _stopped;
    private volatile NowPlaying? _latest;
    private bool _warned;

    private MediaSessionWatch(IMediaSessionSource source)
    {
        _source = source;
        new Thread(Run) { IsBackground = true, Name = "Media session watch" }.Start();
    }

    // null on Android, under Wine, or with no session bus
    public static MediaSessionWatch? Start()
    {
        var source = MediaSessions.Open();
        return source == null ? null : new MediaSessionWatch(source);
    }

    public NowPlaying? Latest => _latest;

    public void Send(MediaCommand command)
    {
        if (_stopped)
            return;
        _commands.Enqueue(command);
        _wake.Set();
    }

    public void Dispose()
    {
        if (_stopped)
            return;
        _stopped = true;
        _latest = null;
        _wake.Set();
    }

    private void Run()
    {
        string? coverKey = null;
        string? rawHash = null;
        byte[]? cover = null;
        string? coverHash = null;
        var encoding = ImageEncoding.Png;
        int settle = 0;
        try
        {
            while (!_stopped)
            {
                var wait = Interval;
                bool commanded = false;
                while (_commands.TryDequeue(out var command))
                {
                    commanded = true;
                    try
                    {
                        _source.Send(command);
                    }
                    catch (Exception ex)
                    {
                        Warn($"a media command failed: {ex.Message}");
                    }
                }

                try
                {
                    var state = _source.Read();
                    if (state == null || state.Title.Length == 0)
                    {
                        coverKey = rawHash = coverHash = null;
                        cover = null;
                        settle = 0;
                        _latest = null;
                    }
                    else
                    {
                        if (!string.Equals(state.CoverKey, coverKey, StringComparison.Ordinal))
                        {
                            coverKey = state.CoverKey;
                            settle = SettleReads + 1;
                        }
                        if (settle > 0)
                        {
                            settle--;
                            var raw = _source.ReadCover(state);
                            string? hash = raw == null ? null : Hash(raw);
                            if (!string.Equals(hash, rawHash, StringComparison.Ordinal))
                            {
                                rawHash = hash;
                                (cover, encoding) = raw == null ? (null, ImageEncoding.Png) : Shrink(raw);
                                coverHash = cover == null ? null : Hash(cover);
                            }
                        }
                        var next = new NowPlaying(state, cover, encoding, coverHash);
                        if (!_stopped && !next.SameAs(_latest))
                            _latest = next;
                    }
                    _warned = false;
                }
                catch (Exception ex)
                {
                    Warn($"could not read the media session: {ex.Message}");
                    _latest = null;
                    coverKey = rawHash = coverHash = null;
                    cover = null;
                    wait = AfterFailure;
                }

                if (_stopped)
                    break;
                if (commanded)
                    wait = AfterCommand;
                _wake.WaitOne(wait);
            }
        }
        finally
        {
            _latest = null;
            try
            {
                _source.Dispose();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"MediaSessionWatch: closing the media session reader failed: {ex.Message}");
            }
        }
    }

    private void Warn(string message)
    {
        if (_warned)
            return;
        _warned = true;
        LumoraLogger.Warn("MediaSessionWatch: " + message);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    // the middle square averaged down and laid on black, a video thumbnail is wide and a JPEG keeps no alpha -xlinka
    private static (byte[]? Bytes, ImageEncoding Encoding) Shrink(byte[] raw)
    {
        byte[]? rgba;
        int width, height;
        try
        {
            rgba = CappedImageDecoder.DecodeRgba(raw, DecodeCap, out width, out height, out _, out _);
        }
        catch (Exception)
        {
            return (null, ImageEncoding.Png);
        }
        if (rgba == null || width <= 0 || height <= 0 || rgba.Length < width * height * 4)
            return (null, ImageEncoding.Png);

        int side = System.Math.Min(width, height);
        int left = (width - side) / 2;
        int top = (height - side) / 2;
        int size = System.Math.Min(CoverSize, side);
        var square = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            int y0 = top + y * side / size;
            int y1 = System.Math.Max(y0 + 1, top + (y + 1) * side / size);
            for (int x = 0; x < size; x++)
            {
                int x0 = left + x * side / size;
                int x1 = System.Math.Max(x0 + 1, left + (x + 1) * side / size);
                long r = 0, g = 0, b = 0;
                int count = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int i = (sy * width + sx) * 4;
                        int a = rgba[i + 3];
                        r += rgba[i] * a;
                        g += rgba[i + 1] * a;
                        b += rgba[i + 2] * a;
                        count++;
                    }
                }
                int o = (y * size + x) * 4;
                long scale = count * 255L;
                square[o] = (byte)((r + scale / 2) / scale);
                square[o + 1] = (byte)((g + scale / 2) / scale);
                square[o + 2] = (byte)((b + scale / 2) / scale);
                square[o + 3] = 255;
            }
        }
        var (bytes, written) = PhotoEncoder.Encode(square, size, size, ImageEncoding.Jpg, CoverQuality);
        return bytes is { Length: > 0 } ? (bytes, written) : (null, ImageEncoding.Png);
    }
}
