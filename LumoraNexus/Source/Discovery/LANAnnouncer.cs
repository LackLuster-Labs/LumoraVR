// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Discovery;

public class LANAnnouncer : IDisposable
{
    public const int BroadcastPort = 12101;

    public const int BroadcastIntervalMs = 5000;

    // one broadcast socket BOUND to each local interface IP so a 255.255.255.255 broadcast actually egresses that
    // interface not just the default route, plus one unbound catch-all -xlinka
    private readonly List<UdpClient> _announcers = new();
    private CancellationTokenSource _cts = null!;
    private SessionMetadata _metadata = null!;
    private Guid _announcerId;
    private bool _isRunning;
    private bool _isDisposed;
    private LANThumbnailServer? _pictures;
    private readonly object _pictureGate = new();
    private string? _pictureSource;
    private byte[]? _picture;
    private string _pictureTag = "";

    public Guid AnnouncerId => _announcerId;

    public bool IsRunning => _isRunning;

    public void StartAnnouncing(SessionMetadata metadata)
    {
        if (_isRunning || _isDisposed)
            return;

        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        _announcerId = Guid.NewGuid();
        _cts = new CancellationTokenSource();

        try
        {
            RebuildAnnouncers();
            _pictures = LANThumbnailServer.TryStart(PictureFor);
            _isRunning = true;

            Task.Run(() => BroadcastLoop(_cts.Token));

            LumoraLogger.Log($"[lnl] LAN announcer started for session: {metadata.Name} ({_announcers.Count} broadcast sockets)");
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] Failed to start LAN announcer: {ex.Message}");
            _isRunning = false;
        }
    }

    // one broadcast socket per up, non-loopback IPv4 interface plus an unbound catch-all
    // rebuilt periodically so wifi connecting or ethernet unplugging mid-session gets picked up -xlinka
    private void RebuildAnnouncers()
    {
        foreach (var a in _announcers)
        {
            try { a.Close(); a.Dispose(); } catch { }
        }
        _announcers.Clear();

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    try
                    {
                        _announcers.Add(new UdpClient(new IPEndPoint(ua.Address, 0)) { EnableBroadcast = true });
                    }
                    catch (Exception ex)
                    {
                        LumoraLogger.Debug($"[lnl] LAN announcer bind to {ua.Address} failed: {ex.Message}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"[lnl] LAN announcer interface enumeration failed: {ex.Message}");
        }

        // unbound catch-all on the default route, for when enumeration found nothing usable
        try { _announcers.Add(new UdpClient { EnableBroadcast = true }); }
        catch (Exception ex) { LumoraLogger.Warn($"[lnl] LAN announcer fallback socket failed: {ex.Message}"); }
    }

    private async Task BroadcastLoop(CancellationToken token)
    {
        int ticks = 0;
        while (!token.IsCancellationRequested && _isRunning)
        {
            try
            {
                // refresh sockets every ~30s (6 ticks) so network changes land without a session restart. cheap, a
                // handful of sockets
                if (_announcers.Count == 0 || (++ticks % 6) == 0)
                {
                    RebuildAnnouncers();
                }

                var packet = CreateAnnouncementPacket();
                var targets = GetBroadcastEndpoints();

                // send from every interface-bound socket, limited and directed broadcast
                // unbound socket only egresses the default route, often some shitty Hyper-V / WSL / VPN adapter,
                // never the real LAN -xlinka
                foreach (var socket in _announcers)
                {
                    foreach (var endpoint in targets)
                    {
                        try
                        {
                            await socket.SendAsync(packet, packet.Length, endpoint);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (ObjectDisposedException) { throw; }
                        catch (Exception sendEx)
                        {
                            // one bad socket/interface shouldnt stop the others
                            LumoraLogger.Debug($"[lnl] LAN broadcast to {endpoint} failed: {sendEx.Message}");
                        }
                    }
                }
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
                LumoraLogger.Warn($"[lnl] LAN broadcast error: {ex.Message}");
            }

            try
            {
                await Task.Delay(BroadcastIntervalMs, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    // limited broadcast (255.255.255.255) plus each up, non-loopback IPv4 interface's directed subnet broadcast,
    // deduped
    // this is how discovery reaches every LAN the host is on, whatever interface owns the default route -xlinka
    private static List<IPEndPoint> GetBroadcastEndpoints()
    {
        var seen = new HashSet<string>();
        var endpoints = new List<IPEndPoint>();

        void Add(IPAddress address)
        {
            if (address == null) return;
            var key = address.ToString();
            if (seen.Add(key))
                endpoints.Add(new IPEndPoint(address, BroadcastPort));
        }

        Add(IPAddress.Broadcast);

        // a broadcast isnt guaranteed to reach another local socket on bloody Windows, 127.0.0.1 is
        // only the unbound catch-all socket reaches loopback, interface-bound sends fail and log harmlessly -xlinka
        Add(IPAddress.Loopback);

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var directed = ComputeDirectedBroadcast(ua.Address, ua.IPv4Mask);
                    if (directed != null) Add(directed);
                }
            }
        }
        catch (Exception ex)
        {
            // fall back to the limited broadcast already added
            LumoraLogger.Debug($"[lnl] LAN broadcast: interface enumeration failed: {ex.Message}");
        }

        return endpoints;
    }

    // host IP OR inverted mask (192.168.1.42 / 255.255.255.0 -> 192.168.1.255). null for a missing or empty mask -xlinka
    private static IPAddress? ComputeDirectedBroadcast(IPAddress address, IPAddress mask)
    {
        if (mask == null) return null;
        var ipBytes = address.GetAddressBytes();
        var maskBytes = mask.GetAddressBytes();
        if (ipBytes.Length != 4 || maskBytes.Length != 4) return null;

        bool maskUsable = false;
        var broadcast = new byte[4];
        for (int i = 0; i < 4; i++)
        {
            broadcast[i] = (byte)(ipBytes[i] | (~maskBytes[i] & 0xFF));
            if (maskBytes[i] != 0) maskUsable = true;
        }

        return maskUsable ? new IPAddress(broadcast) : null;
    }

    // the picture stays out of the beacon, browsers ask the picture server for it when the tag changes
    private byte[] CreateAnnouncementPacket()
    {
        var metadata = _metadata;
        var shown = metadata.Clone();
        shown.ThumbnailBase64 = null;
        RefreshPicture(metadata.ThumbnailBase64);
        string tag;
        lock (_pictureGate)
            tag = _picture != null ? _pictureTag : "";
        var announcement = new LANAnnouncement
        {
            AnnouncerId = _announcerId,
            Metadata = shown,
            ThumbnailPort = _pictures != null && tag.Length > 0 ? _pictures.Port : 0,
            ThumbnailTag = tag
        };

        string json = JsonSerializer.Serialize(announcement, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        byte[] data = Encoding.UTF8.GetBytes(json);
        return CompressData(data);
    }

    // decoded once per new picture, the capture swaps the whole string so checking it is the same object is enough
    private void RefreshPicture(string? base64)
    {
        lock (_pictureGate)
        {
            if (ReferenceEquals(base64, _pictureSource))
                return;
            _pictureSource = base64;
            _picture = null;
            _pictureTag = "";
            if (string.IsNullOrEmpty(base64))
                return;
            try
            {
                var bytes = Convert.FromBase64String(base64);
                if (bytes.Length == 0 || bytes.Length > LANThumbnailServer.MaxPictureBytes)
                    return;
                _picture = bytes;
                _pictureTag = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes), 0, 8);
            }
            catch (FormatException)
            {
            }
        }
    }

    private byte[]? PictureFor(string sessionId)
    {
        var metadata = _metadata;
        if (metadata == null || !string.Equals(metadata.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
            return null;
        RefreshPicture(metadata.ThumbnailBase64);
        lock (_pictureGate)
            return _picture;
    }

    private static byte[] CompressData(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest))
        {
            gzip.Write(data, 0, data.Length);
        }
        return output.ToArray();
    }

    public void UpdateMetadata(SessionMetadata metadata)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public void StopAnnouncing()
    {
        if (!_isRunning)
            return;

        _isRunning = false;

        try
        {
            _cts?.Cancel();
        }
        catch { }

        foreach (var a in _announcers)
        {
            try { a.Close(); a.Dispose(); } catch { }
        }
        _announcers.Clear();

        _pictures?.Dispose();
        _pictures = null;

        _cts = null!;

        LumoraLogger.Log("[lnl] LAN announcer stopped");
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        StopAnnouncing();
    }
}

public class LANAnnouncement
{
    public Guid AnnouncerId { get; set; }

    public SessionMetadata Metadata { get; set; } = null!;

    public int ProtocolVersion { get; set; } = 1;

    // TCP port on the announcing machine that hands out the session picture, 0 = no picture
    public int ThumbnailPort { get; set; }

    // changes with the picture so browsers only fetch a new one
    public string ThumbnailTag { get; set; } = "";
}

