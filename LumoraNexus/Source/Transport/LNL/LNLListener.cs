// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Net;
using LiteNetLib;
using LiteNetLib.Utils;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Transport.LNL;

public class LNLListener : IListener, INetEventListener, INatPunchListener
{
    private readonly NetManager _server;
    private readonly string _appId;
    private readonly ushort _port;
    private readonly IPAddress _bindIP;
    private readonly Dictionary<NetPeer, LNLPeer> _peers = new();
    // every peer on this socket shares the one upload
    private readonly LNLUplink _uplink = new();
    private readonly string _sessionId;
    private static readonly TimeSpan CryptoHandshakeTimeout = TimeSpan.FromSeconds(10);
    private LNLNodeLink? _nodeLink;

    public bool IsInitialized { get; private set; }
    public bool IsActive => IsInitialized && _server != null && _server.IsRunning;
    public int PeerCount => _peers.Count;

    public Uri LocalUri { get; }
    public Uri GlobalUri { get; }

    public event Action<IConnection> PeerConnected = null!;
    public event Action<IConnection> PeerDisconnected = null!;

    // lnl-nat addresses for outside joiners once a NAT node holds the session, IPv4 plus IPv6 when node and machine
    // both have it
    // empty till then
    public IReadOnlyList<Uri> NatUris => _nodeLink?.Uris ?? Array.Empty<Uri>();

    // node holding the session and the last round trip to it in ms, -1 before the first
    public Lumora.Nexus.Cloud.NetworkNode? NatNode => _nodeLink?.Node;

    public double NatRoundTripMs => _nodeLink?.RoundTripMs ?? -1;

    // raised off the main thread
    public event Action<IReadOnlyList<Uri>>? NatUrisChanged;

    public PortMapping.PortMapper? PortMapper => _portMapper;

    // raised off the main thread when the forward is made, renewed elsewhere, refused or revoked
    public event Action? PortMappingChanged;

    private PortMapping.PortMapper? _portMapper;

    public LNLListener(string appId, ushort port, IPAddress bindIP, string sessionId = null!)
    {
        _appId = appId;
        _port = port;
        _bindIP = bindIP;
        _sessionId = sessionId ?? string.Empty;

        // local URI dials this exact bind address. global URI uses the wildcard host so the directory listing can
        // swap in the host's external address at publish -xlinka
        var bindHost = bindIP.Equals(IPAddress.Any) ? "0.0.0.0" : bindIP.ToString();
        LocalUri = new Uri($"lnl://{bindHost}:{port}/{_sessionId}");
        GlobalUri = new Uri($"lnl://0.0.0.0:{port}/{_sessionId}");

        // tally counts each outgoing datagram, LNL doesn't count its own resends
        _server = new NetManager(this, LNLSendTally.Layer);
        LNLLanes.Configure(_server);
        _server.UseNativeSockets = false;
        _server.UnsyncedEvents = true;
        _server.DisconnectTimeout = LNLLanes.SilenceTimeoutMs;
        _server.AutoRecycle = false;
        _server.UnconnectedMessagesEnabled = true;
        _server.EnableStatistics = true;
        // NAT node introductions go through this socket, so the hole a joiner or relay punches is the session's own
        _server.NatPunchEnabled = true;
        _server.NatPunchModule.Init(this);
        _server.NatPunchModule.UnsyncedEvents = true;

        try
        {
            IsInitialized = _server.Start(bindIP, IPAddress.IPv6Any, port);

            if (IsInitialized)
            {
                LumoraLogger.Debug($"[lnl] LNL Listener started on {bindIP}:{port}");
            }
            else
            {
                LumoraLogger.Error($"[lnl] could not listen on {bindIP}:{port}");
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] Exception starting LNL Listener: {ex.Message}");
            IsInitialized = false;
        }
    }

    // call every frame
    public void Poll()
    {
        _server?.PollEvents();
        foreach (var peer in _pumpList)
            peer.PumpOutbox();
        ReapCryptoHandshakeTimeouts();
    }

    // peers whose outboxes the poll pumps. swapped whole on join and leave since the poll runs on the main thread and
    // peers arrive on LNL's
    private volatile LNLPeer[] _pumpList = Array.Empty<LNLPeer>();

    private void RefreshPumpList()
    {
        lock (_peers)
        {
            var list = new LNLPeer[_peers.Count];
            _peers.Values.CopyTo(list, 0);
            _pumpList = list;
        }
    }

    // holds the session on the nearest NAT node while listed, safe to call again
    public void StartNodeLink()
    {
        if (_nodeLink != null || !IsActive || string.IsNullOrEmpty(_sessionId))
            return;
        var link = new LNLNodeLink(_server, _sessionId);
        link.UrisChanged += uris => NatUrisChanged?.Invoke(uris);
        _nodeLink = link;
        link.Start();
    }

    public void StopNodeLink()
    {
        var link = _nodeLink;
        _nodeLink = null;
        link?.Stop();
    }

    // safe to call again
    public void StartPortMapping()
    {
        if (_portMapper != null || !IsActive)
            return;
        var mapper = new PortMapping.PortMapper(_server.LocalPort);
        mapper.Changed += () => PortMappingChanged?.Invoke();
        _portMapper = mapper;
        mapper.Start();
    }

    public void StopPortMapping()
    {
        var mapper = _portMapper;
        _portMapper = null;
        mapper?.Stop();
        if (mapper != null)
            PortMappingChanged?.Invoke();
    }

    public void Stop()
    {
        StopNodeLink();
        StopPortMapping();
        if (_server != null && _server.IsRunning)
        {
            foreach (var peer in _peers.Values)
            {
                peer.Close();
            }
            lock (_peers)
                _peers.Clear();
            RefreshPumpList();

            _server.Stop();
            LumoraLogger.Debug($"[lnl] LNL Listener stopped on {_bindIP}:{_port}");
        }
    }

    public void Close() => Stop();

    public void Dispose()
    {
        Stop();
    }

    public void OnPeerConnected(NetPeer peer)
    {
        LumoraLogger.Debug($"[lnl] Peer connected: {peer.Address}:{peer.Port}");

        var lnlPeer = new LNLPeer(_server, peer, _nodeLink?.IsNodeAddress(peer.Address) == true, _uplink);
        lnlPeer.CryptoEstablished += OnPeerCryptoEstablished;
        lock (_peers)
            _peers[peer] = lnlPeer;
        RefreshPumpList();
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
    {
        LumoraLogger.Log($"[lnl] Peer disconnected: {peer.Address}:{peer.Port} - {disconnectInfo.Reason}");

        if (_peers.TryGetValue(peer, out var lnlPeer))
        {
            lock (_peers)
                _peers.Remove(peer);
            RefreshPumpList();
            lnlPeer.CryptoEstablished -= OnPeerCryptoEstablished;
            lnlPeer.InformClosed();
            PeerDisconnected?.Invoke(lnlPeer);
        }
    }

    public void OnNetworkError(IPEndPoint endPoint, System.Net.Sockets.SocketError socketError)
    {
        LumoraLogger.Error($"[lnl] Network error: {socketError} at {endPoint}");
    }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod deliveryMethod)
    {
        if (deliveryMethod is DeliveryMethod.ReliableOrdered or DeliveryMethod.ReliableUnordered)
            _server.TriggerUpdate();

        // A PACKET OFF THE WIRE IS ONE POOLED ARRAY
        // it was a fresh copy plus a fresh plain text array, two 32 KB arrays for every file piece, about 600 MB a run
        // on a host taking an avatar. the copy is pooled, opened in place, and the session hands it back once the
        // message is read -xlinka
        if (_peers.TryGetValue(peer, out var lnlPeer))
        {
            int length = reader.AvailableBytes;
            byte[] data = ArrayPool<byte>.Shared.Rent(length);
            reader.GetBytes(data, length);

            lnlPeer.InformOfNewData(data, length);
        }

        reader.Recycle();
    }

    public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
    {
        var fields = LNLNodeWire.ReadFields(reader);
        if (fields != null)
            _nodeLink?.HandleUnconnected(remoteEndPoint, fields, reader);
        reader.Recycle();
    }

    public void OnNatIntroductionRequest(IPEndPoint localEndPoint, IPEndPoint remoteEndPoint, string token)
    {
    }

    // reply from this socket so a joiner whose copy of this punch was lost still connects. relay port needs no reply
    public void OnNatIntroductionSuccess(IPEndPoint targetEndPoint, NatAddressType type, string token)
    {
        LumoraLogger.Debug($"[lnl] Punched through to {targetEndPoint} ({type}, '{token}')");
        if (token == null || !string.Equals(token, _sessionId, StringComparison.OrdinalIgnoreCase))
            return;
        LNLNodeWire.SendText(_server, targetEndPoint, $"{LNLNodeWire.Punched};{_sessionId}");
    }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
    {
    }

    public void OnMessageDelivered(NetPeer peer, object userData) => LNLOutbox.Delivered(userData);

    public void OnConnectionRequest(ConnectionRequest request)
    {
        // GetString eats the reader so read it once
        // no log here for a client reporting ConnectionFailed, the connect packet never arrived so its reachability
        // not app-id -xlinka
        string received;
        try { received = request.Data.GetString(); }
        catch { received = "<unreadable>"; }

        if (received == _appId)
        {
            request.Accept();
            LumoraLogger.Debug($"[lnl] Accepted connection request from {request.RemoteEndPoint}");
        }
        else
        {
            request.Reject();
            // log BOTH sides so an app-id/version mismatch between different builds is obvious -xlinka
            LumoraLogger.Warn($"[lnl] Rejected connection request from {request.RemoteEndPoint} - app ID mismatch (got '{received}', expected '{_appId}')");
        }
    }

    private void OnPeerCryptoEstablished(LNLPeer peer)
    {
        peer.CryptoEstablished -= OnPeerCryptoEstablished;
        PeerConnected?.Invoke(peer);
    }

    private void ReapCryptoHandshakeTimeouts()
    {
        List<LNLPeer>? expired = null;
        var now = DateTime.UtcNow;
        foreach (var peer in _peers.Values)
        {
            if (!peer.IsCryptoEstablished && now - peer.CreatedUtc > CryptoHandshakeTimeout)
            {
                expired ??= new List<LNLPeer>();
                expired.Add(peer);
            }
        }

        if (expired == null) return;
        foreach (var peer in expired)
        {
            LumoraLogger.Warn($"[lnl] Closing {peer.Identifier}: LNL crypto handshake timed out");
            peer.Close();
        }
    }
}
