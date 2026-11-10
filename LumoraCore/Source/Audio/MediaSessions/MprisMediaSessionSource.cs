// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Text;
using Lumora.Core.Desktop;

namespace Lumora.Core.Audio;

[SupportedOSPlatform("linux")]
internal sealed class MprisMediaSessionSource : IMediaSessionSource
{
    private const string BusName = "org.freedesktop.DBus";
    private const string BusPath = "/org/freedesktop/DBus";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";
    private const string PlayerPrefix = "org.mpris.MediaPlayer2.";
    private const string PlayerPath = "/org/mpris/MediaPlayer2";
    private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
    private const int MaxCoverBytes = 4 << 20;
    private const long ReconnectMs = 30000;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    private DBusConnection? _bus;
    private long _nextConnect;
    private string? _player;

    public static MprisMediaSessionSource? TryCreate()
        => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"))
           || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"))
            ? new MprisMediaSessionSource()
            : null;

    public MediaSessionState? Read()
    {
        var bus = Bus();
        if (bus == null)
            return null;
        var listed = bus.Call(BusName, BusPath, BusName, "ListNames", "");
        if (listed.Body.Length == 0 || listed.Body[0] is not List<object> names)
            return null;

        MediaSessionState? best = null;
        string? bestName = null;
        int bestRank = int.MaxValue;
        foreach (var entry in names)
        {
            // playerctld mirrors whichever player is active, so it would only ever be that player twice
            if (entry is not string name || !name.StartsWith(PlayerPrefix, StringComparison.Ordinal)
                || name.EndsWith(".playerctld", StringComparison.Ordinal))
                continue;
            var reply = bus.TryCall(name, PlayerPath, PropertiesInterface, "GetAll", "s", PlayerInterface);
            if (reply.Type == DBusMessage.Error || reply.Body.Length == 0 || reply.Body[0] is not Dictionary<object, object> properties)
                continue;
            var state = StateOf(properties, out int rank);
            if (state == null)
                continue;
            // the one on show keeps its place on a tie, or two paused players trade places every read
            if (rank < bestRank || (rank == bestRank && string.Equals(name, _player, StringComparison.Ordinal)))
            {
                best = state;
                bestName = name;
                bestRank = rank;
            }
        }
        _player = bestName;
        return best;
    }

    public byte[]? ReadCover(MediaSessionState state)
    {
        string url = state.CoverKey;
        if (url.Length == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        if (uri.IsFile)
        {
            var file = new FileInfo(uri.LocalPath);
            return file.Exists && file.Length > 0 && file.Length <= MaxCoverBytes ? File.ReadAllBytes(file.FullName) : null;
        }
        if (uri.Scheme != Uri.UriSchemeHttps)
            return null;
        using var response = Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxCoverBytes)
            return null;
        using var body = response.Content.ReadAsStream();
        using var bytes = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int got;
        while ((got = body.Read(chunk, 0, chunk.Length)) > 0)
        {
            bytes.Write(chunk, 0, got);
            if (bytes.Length > MaxCoverBytes)
                return null;
        }
        return bytes.Length > 0 ? bytes.ToArray() : null;
    }

    public bool Send(MediaCommand command)
    {
        var bus = Bus();
        string? player = _player;
        if (bus == null || player == null)
            return false;
        string member = command switch
        {
            MediaCommand.Next => "Next",
            MediaCommand.Previous => "Previous",
            _ => "PlayPause",
        };
        return bus.TryCall(player, PlayerPath, PlayerInterface, member, "").Type != DBusMessage.Error;
    }

    public void Dispose()
    {
        _bus?.Dispose();
        _bus = null;
    }

    private DBusConnection? Bus()
    {
        if (_bus != null && _bus.Gone.WaitOne(0))
        {
            _bus.Dispose();
            _bus = null;
        }
        if (_bus != null || Environment.TickCount64 < _nextConnect)
            return _bus;
        _nextConnect = Environment.TickCount64 + ReconnectMs;
        _bus = DBusConnection.OpenSession();
        return _bus;
    }

    // stopped players and ones with no title are left out, playing ranks over paused
    private static MediaSessionState? StateOf(Dictionary<object, object> properties, out int rank)
    {
        rank = int.MaxValue;
        string status = properties.TryGetValue("PlaybackStatus", out var value) && value is string text ? text : string.Empty;
        if (status == "Playing")
            rank = 0;
        else if (status == "Paused")
            rank = 1;
        else
            return null;
        if (!properties.TryGetValue("Metadata", out value) || value is not Dictionary<object, object> metadata)
            return null;

        string title = Text(metadata, "xesam:title");
        if (title.Length == 0)
            return null;
        bool control = Flag(properties, "CanControl");
        return new MediaSessionState
        {
            Title = title,
            Artist = Joined(metadata, "xesam:artist"),
            Album = Text(metadata, "xesam:album"),
            Playing = rank == 0,
            CanPlayPause = control && (Flag(properties, "CanPlay") || Flag(properties, "CanPause")),
            CanNext = control && Flag(properties, "CanGoNext"),
            CanPrevious = control && Flag(properties, "CanGoPrevious"),
            CoverKey = Text(metadata, "mpris:artUrl"),
        };
    }

    private static string Text(Dictionary<object, object> map, string key)
        => map.TryGetValue(key, out var value) && value is string text ? text : string.Empty;

    // a missing Can property counts as yes, theyre all required and some players skip them anyway, for fucks sake
    private static bool Flag(Dictionary<object, object> map, string key)
        => !map.TryGetValue(key, out var value) || value is not bool flag || flag;

    private static string Joined(Dictionary<object, object> map, string key)
    {
        if (!map.TryGetValue(key, out var value))
            return string.Empty;
        if (value is string single)
            return single;
        if (value is not List<object> list)
            return string.Empty;
        var names = new StringBuilder();
        foreach (var item in list)
        {
            if (item is not string name || name.Length == 0)
                continue;
            if (names.Length > 0)
                names.Append(", ");
            names.Append(name);
        }
        return names.ToString();
    }
}
