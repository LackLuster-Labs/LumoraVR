// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class VrcFaceTrackingDiscovery : IDisposable
{
    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    private static readonly IPEndPoint Multicast = new(Group, 5353);
    private readonly UdpClient _socket;
    private readonly IPAddress[] _interfaces;
    private readonly HashSet<IPAddress> _local;
    private readonly string _instance;
    private readonly byte[] _answer;
    private readonly byte[] _goodbye;
    private readonly Action<string, int, bool> _found;
    private readonly SemaphoreSlim _send = new(1);
    private long _lastAnswer;

    internal VrcFaceTrackingDiscovery(string id, int httpPort, Action<string, int, bool> found)
    {
        // VRCFT only takes these client prefixes, HOST_INFO still says Lumora - xlinka
        _instance = "VRChat-Client-Lumora-" + id + "." + VrcFaceTrackingDns.Service;
        string host = "lumora-face-" + id + ".local";
        _answer = VrcFaceTrackingDns.Answer(_instance, host, httpPort, 120);
        _goodbye = VrcFaceTrackingDns.Answer(_instance, host, httpPort, 0);
        _found = found;
        _interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .Distinct().ToArray();
        _local = _interfaces.ToHashSet();
        _local.Add(IPAddress.Loopback);
        _socket = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            _socket.ExclusiveAddressUse = false;
            _socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _socket.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
            _socket.MulticastLoopback = true;
            _socket.Ttl = 255;
            int joined = 0;
            foreach (var address in _interfaces)
            {
                try { _socket.JoinMulticastGroup(Group, address); joined++; }
                catch (SocketException) { }
            }
            if (joined == 0)
                throw new SocketException((int)SocketError.NetworkUnreachable);
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
    }

    internal async Task Listen(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var packet = await _socket.ReceiveAsync(stop).ConfigureAwait(false);
            if (!_local.Contains(packet.RemoteEndPoint.Address))
                continue;
            if (!VrcFaceTrackingDns.Read(packet.Buffer, _instance, out bool question, out string? peer, out int port, out bool goodbye))
                continue;
            if (peer != null)
                _found(peer, port, goodbye);
            if (question && Environment.TickCount64 - _lastAnswer >= 100)
            {
                _lastAnswer = Environment.TickCount64;
                await Send(_answer, stop).ConfigureAwait(false);
            }
        }
    }

    internal async Task Announce(CancellationToken stop)
    {
        await Send(_answer, stop).ConfigureAwait(false);
        await Send(VrcFaceTrackingDns.Query(), stop).ConfigureAwait(false);
    }

    internal Task Goodbye(CancellationToken stop) => Send(_goodbye, stop);

    private async Task Send(byte[] bytes, CancellationToken stop)
    {
        await _send.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            bool sent = false;
            SocketException? failure = null;
            foreach (var address in _interfaces)
            {
                try
                {
                    _socket.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                    await _socket.SendAsync(bytes, Multicast, stop).ConfigureAwait(false);
                    sent = true;
                }
                catch (SocketException ex) { failure = ex; }
            }
            if (!sent && failure != null)
                throw failure;
        }
        finally { _send.Release(); }
    }

    public void Dispose() => _socket.Dispose();
}
