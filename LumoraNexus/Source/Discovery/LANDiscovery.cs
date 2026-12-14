// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Discovery;

public class LANDiscovery : IDisposable
{
    public const int ListenPort = LANAnnouncer.BroadcastPort;

    public const int SessionTimeoutSeconds = 15;

    public const int CleanupIntervalMs = 10000;

    private UdpClient _listener = null!;
    private CancellationTokenSource _cts = null!;
    private readonly Dictionary<string, DiscoveredSession> _sessions = new();
    private readonly object _sessionsLock = new();

    // pictures fetched from each announcer, the last one stays shown while a newer one is on its way
    private sealed class Picture
    {
        public string Tag = "";
        public string? Base64;
        public bool Fetching;
        public DateTime RetryAt;
    }

    private static readonly TimeSpan PictureRetry = TimeSpan.FromSeconds(15);
    private readonly Dictionary<string, Picture> _pictures = new();
    private Guid _localAnnouncerId;
    private bool _isRunning;
    private bool _isDisposed;

    public event Action<DiscoveredSession> SessionFound = null!;

    public event Action<string> SessionLost = null!;

    public event Action<DiscoveredSession> SessionUpdated = null!;

    public IReadOnlyCollection<DiscoveredSession> Sessions
    {
        get
        {
            lock (_sessionsLock)
            {
                return _sessions.Values.ToList();
            }
        }
    }

    public int SessionCount
    {
        get
        {
            lock (_sessionsLock)
            {
                return _sessions.Count;
            }
        }
    }

    public bool IsRunning => _isRunning;

    // ignoreAnnouncerId filters out our own broadcasts
    public void StartDiscovery(Guid? ignoreAnnouncerId = null)
    {
        if (_isRunning || _isDisposed)
            return;

        _localAnnouncerId = ignoreAnnouncerId ?? Guid.Empty;
        _cts = new CancellationTokenSource();

        try
        {
            _listener = new UdpClient();
            _listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Client.Bind(new IPEndPoint(IPAddress.Any, ListenPort));
            _isRunning = true;

            Task.Run(() => ListenLoop(_cts.Token));
            Task.Run(() => CleanupLoop(_cts.Token));

            LumoraLogger.Debug("[lnl] LAN discovery started");
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] Failed to start LAN discovery: {ex.Message}");
            _isRunning = false;
        }
    }

    private async Task ListenLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _isRunning)
        {
            try
            {
                var result = await _listener.ReceiveAsync(token);
                ProcessAnnouncement(result.Buffer, result.RemoteEndPoint);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (_isRunning)
                {
                    LumoraLogger.Warn($"[lnl] LAN discovery receive error: {ex.Message}");
                }
            }
        }
    }

    private void ProcessAnnouncement(byte[] data, IPEndPoint source)
    {
        // ignore non-GZip packets, other apps can broadcast any old binary format on the same UDP discovery port
        if (data.Length < 2 || data[0] != 0x1F || data[1] != 0x8B)
            return;

        try
        {
            byte[] decompressed = DecompressData(data);
            string json = Encoding.UTF8.GetString(decompressed);

            var announcement = JsonSerializer.Deserialize<LANAnnouncement>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (announcement?.Metadata == null)
                return;

            if (announcement.AnnouncerId == _localAnnouncerId)
                return;

            var session = new DiscoveredSession
            {
                Metadata = announcement.Metadata,
                SourceIP = source.Address,
                LastSeen = DateTime.UtcNow,
                AnnouncerId = announcement.AnnouncerId
            };

            string key = announcement.Metadata.SessionId;
            if (string.IsNullOrEmpty(key))
                return;

            bool isNew;
            bool fetch = false;
            lock (_sessionsLock)
            {
                isNew = !_sessions.ContainsKey(key);
                _sessions[key] = session;
                if (string.IsNullOrEmpty(session.Metadata.ThumbnailBase64) && announcement.ThumbnailPort > 0
                    && !string.IsNullOrEmpty(announcement.ThumbnailTag))
                {
                    if (!_pictures.TryGetValue(key, out var picture))
                        _pictures[key] = picture = new Picture();
                    session.Metadata.ThumbnailBase64 = picture.Base64;
                    if (picture.Tag != announcement.ThumbnailTag && !picture.Fetching && DateTime.UtcNow >= picture.RetryAt)
                    {
                        picture.Fetching = true;
                        fetch = true;
                    }
                }
            }
            if (fetch)
                _ = FetchPictureAsync(key, source.Address, announcement.ThumbnailPort, announcement.ThumbnailTag);

            if (isNew)
            {
                LumoraLogger.Debug($"[lnl] Discovered session: {session.Metadata.Name} at {source.Address}");
                SessionFound?.Invoke(session);
            }
            else
            {
                SessionUpdated?.Invoke(session);
            }
        }
        catch (Exception ex)
        {
            var preview = data.Length > 8
                ? BitConverter.ToString(data, 0, 8) + "..."
                : BitConverter.ToString(data);
            LumoraLogger.Warn($"[lnl] Failed to process announcement from {source}: {ex.Message} (first bytes={preview}, len={data.Length})");
        }
    }

    private async Task FetchPictureAsync(string key, IPAddress host, int port, string tag)
    {
        byte[]? bytes = null;
        try
        {
            bytes = await LANThumbnailServer.FetchAsync(host, port, key, _cts?.Token ?? CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"[lnl] LAN picture fetch from {host}:{port} failed: {ex.Message}");
        }

        DiscoveredSession? updated = null;
        lock (_sessionsLock)
        {
            if (!_pictures.TryGetValue(key, out var picture))
                return;
            picture.Fetching = false;
            if (bytes == null)
            {
                picture.RetryAt = DateTime.UtcNow + PictureRetry;
                return;
            }
            picture.Tag = tag;
            picture.Base64 = Convert.ToBase64String(bytes);
            if (_sessions.TryGetValue(key, out var session))
            {
                session.Metadata.ThumbnailBase64 = picture.Base64;
                updated = session;
            }
        }
        if (updated != null)
            SessionUpdated?.Invoke(updated);
    }

    private static byte[] DecompressData(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();

        // bound the decompressed size, one crafted GZip packet on the LAN discovery port can otherwise OOM every listener
        var buffer = new byte[8192];
        int read;
        long total = 0;
        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > NetworkLimits.MaxLanAnnouncementBytes)
                throw new InvalidDataException($"LAN announcement decompressed past cap {NetworkLimits.MaxLanAnnouncementBytes} bytes.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private async Task CleanupLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _isRunning)
        {
            try
            {
                await Task.Delay(CleanupIntervalMs, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            var cutoff = DateTime.UtcNow.AddSeconds(-SessionTimeoutSeconds);
            List<string> expired;

            lock (_sessionsLock)
            {
                expired = _sessions
                    .Where(kv => kv.Value.LastSeen < cutoff)
                    .Select(kv => kv.Key)
                    .ToList();

                foreach (var key in expired)
                {
                    _sessions.Remove(key);
                    _pictures.Remove(key);
                }
            }

            foreach (var key in expired)
            {
                LumoraLogger.Debug($"[lnl] Session lost: {key}");
                SessionLost?.Invoke(key);
            }
        }
    }

    public DiscoveredSession GetSession(string sessionId)
    {
        lock (_sessionsLock)
        {
            return (_sessions.TryGetValue(sessionId, out var session) ? session : null) ?? null!;
        }
    }

    public void ClearSessions()
    {
        lock (_sessionsLock)
        {
            _sessions.Clear();
            _pictures.Clear();
        }
    }

    public void StopDiscovery()
    {
        if (!_isRunning)
            return;

        _isRunning = false;

        try
        {
            _cts?.Cancel();
        }
        catch { }

        try
        {
            _listener?.Close();
            _listener?.Dispose();
        }
        catch { }

        _listener = null!;
        _cts = null!;

        LumoraLogger.Debug("[lnl] LAN discovery stopped");
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        StopDiscovery();

        lock (_sessionsLock)
        {
            _sessions.Clear();
        }
    }
}

public class DiscoveredSession
{
    public SessionMetadata Metadata { get; set; } = null!;

    public IPAddress SourceIP { get; set; } = null!;

    public DateTime LastSeen { get; set; }

    public Guid AnnouncerId { get; set; }

    // falls back to the source IP when the announced URLs don't include it
    public Uri GetConnectionUrl()
    {
        var matchingUrl = Metadata?.SessionURLs?.FirstOrDefault(u =>
            u.Host == SourceIP?.ToString());

        if (matchingUrl != null)
            return matchingUrl;

        if (Metadata?.SessionURLs?.Count > 0)
            return Metadata.SessionURLs[0];

        if (SourceIP != null && !string.IsNullOrEmpty(Metadata?.SessionId))
        {
            return SessionUrlBuilder.BuildLNLUrl(
                SourceIP.ToString(),
                SessionUrlBuilder.DefaultPort,
                Metadata.SessionId);
        }

        return null!;
    }
}

