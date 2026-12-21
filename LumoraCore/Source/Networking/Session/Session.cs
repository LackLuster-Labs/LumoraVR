// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Nexus.Discovery;
using Lumora.Nexus.Transport.LNL;
using Lumora.Core.Networking.Streams;
using Lumora.Nexus.Cloud;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

public class Session : IDisposable
{
    public World World { get; private set; }
    public SessionConnectionManager Connections { get; private set; }
    public SessionSyncManager Sync { get; private set; } = null!;
    public SessionAssetTransferer AssetTransferer { get; private set; } = null!;

    public SessionMetadata Metadata { get; private set; } = null!;

    public bool IsDisposed { get; private set; }
    public TimeSpan Latency { get; set; }

    // directory id, the hosts own, for a joiner the one its join address carried
    // else, punched or typed address, the one the host seeds into world settings
    public string? SessionId => Metadata?.SessionId ?? _joinedSessionId ?? SeededId();

    private string? SeededId()
    {
        var id = World?.Configuration?.SessionId.Value;
        return id != null && SessionIdentifier.IsValid(id) ? id : null;
    }

    private string? _joinedSessionId;

    private LANAnnouncer _lanAnnouncer = null!;
    private BackendSessionDirectoryClient? _directoryClient;
    private LNLListener? _natListener;

    // listener keeping this session on a NAT node while listed, else null
    public LNLListener? NatListener => _natListener;

    public event Action OnDisconnected = null!;

    // who takes each stream's raw frames on this machine, read on the network decode thread
    public RawFrameRouter RawFrames { get; } = new();

    // Guid.Empty when not hosting or announcing
    public Guid LANAnnouncerId => _lanAnnouncer?.AnnouncerId ?? Guid.Empty;

    // endpoint order = explicit setter from host bootstrap, config store Settings, then ServiceConfig -xlinka
    private const string KeyBackendUrl = "Network.BackendDirectory.Url";

    private static string? _backendSessionDirectoryUrl;

    public static string BackendSessionDirectoryUrl
    {
        get => _backendSessionDirectoryUrl ??= Settings.ReadValue(KeyBackendUrl,
            Lumora.Nexus.Cloud.Cdn.ServiceConfig.Current.ApiBase.TrimEnd('/') + "/api");
        set => _backendSessionDirectoryUrl = value;
    }

    public static Func<string?> BackendAuthTokenProvider { get; set; } = DefaultBackendAuthToken;

    private static string? DefaultBackendAuthToken()
        => Engine.Current?.CDNClient?.CurrentSession?.Token;

    private Session(World world)
    {
        World = world;
        Connections = new SessionConnectionManager(this);
        Connections.OnHostDisconnected += () => OnDisconnected?.Invoke();
    }

    public static Session NewSession(World world, ushort port = 7777)
    {
        var metadata = new SessionMetadata
        {
            Name = world.Name,
            Visibility = SessionVisibility.Private,
            MaxUsers = 16
        };

        return NewSession(world, port, metadata);
    }

    public static Session NewSession(World world, ushort port, SessionMetadata metadata)
    {
        if (world.IsUserspace)
            throw new InvalidOperationException("Private userspace cannot be networked.");
        var session = new Session(world);

        session.Metadata = metadata ?? new SessionMetadata();
        session.Metadata.SessionId = SessionIdentifier.Generate();
        session.Metadata.StartTime = DateTime.UtcNow;
        session.Metadata.LastUpdate = DateTime.UtcNow;
        session.Metadata.HostUsername ??= Environment.UserName;
        // a server's own user is nobody, it never counts as someone in the session - xlinka
        session.Metadata.ActiveUsers = Engine.IsDedicatedServer ? 0 : 1;
        if (Engine.IsDedicatedServer)
            session.Metadata.IsHeadless = true;
        session.Metadata.VersionHash = Lumora.Core.Security.Integrity.BuildIdentity.Hash;

        LumoraLogger.Debug($"[lnl] Creating new session '{metadata!.Name}' on port {port}");
        LumoraLogger.Log($"[lnl] Session ID: {session.Metadata.SessionId}");

        if (!session.Connections.StartListener(port))
        {
            throw new Exception($"Failed to start listener on port {port}");
        }

        // lnl listener's own URI is a 0.0.0.0 wildcard, so LAN URLs come from the builder
        // LAN URLs first: same-subnet joiners use UDP and discovery's source-IP match needs an lnl URL -xlinka
        var urls = new List<Uri>(SessionUrlBuilder.GetLocalSessionUrls(port, session.Metadata.SessionId));
        foreach (var listener in session.Connections.StartedListeners)
        {
            var globalUri = listener.GlobalUri;
            if (globalUri == null)
                continue;
            // LAN IPs are already in, skip the lnl wildcard lnl://0.0.0.0:port
            if (string.Equals(globalUri.Scheme, "lnl", StringComparison.OrdinalIgnoreCase))
                continue;
            urls.Add(globalUri);
        }
        session.Metadata.SessionURLs = urls;

        session.Sync = new SessionSyncManager(session);
        session.AssetTransferer = new SessionAssetTransferer(session);
        session.Sync.Start();
        if (Engine.Current is { } e)
            e.ActiveSessionTransferer = session.AssetTransferer;

        if (session.Announces(metadata.Visibility))
            session.StartLANAnnouncer();

        if (ShouldList(metadata.Visibility))
        {
            // detached on purpose, don't stall host creation on a public-server round-trip
            // it logs its own failures, the continuation catches anything that escapes
            _ = session.StartPublicServerRegistration().ContinueWith(t =>
            {
                if (t.IsFaulted)
                    LumoraLogger.Warn($"[lnl] Session: Public server registration faulted - {t.Exception?.GetBaseException().Message}");
            }, TaskScheduler.Default);
        }

        LumoraLogger.Debug($"[lnl] Session created as host with {session.Metadata.SessionURLs.Count} URLs");
        return session;
    }

    public static Session JoinSession(World world, IEnumerable<Uri> addresses)
    {
        var session = JoinSessionAsync(world, addresses).GetAwaiter().GetResult();
        if (session == null)
        {
            throw new Exception("Failed to connect to session");
        }

        return session;
    }

    public static async Task<Session?> JoinSessionAsync(World world, IEnumerable<Uri> addresses)
    {
        if (world.IsUserspace)
            throw new InvalidOperationException("Private userspace cannot join a network session.");
        var session = new Session(world);
        foreach (var address in addresses)
        {
            if (SessionUrlBuilder.TryParseSessionId(address, out var sessionId))
            {
                session._joinedSessionId = sessionId;
                break;
            }
        }

        LumoraLogger.Debug($"[lnl] Joining session at {string.Join(", ", addresses)}");

        return await Task.Run(async () =>
        {
            bool connected;
            try
            {
                connected = await session.Connections.ConnectToAsync(addresses).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"[lnl] Failed to connect to session: {ex.Message}");
                connected = false;
            }

            if (!connected)
            {
                session.Dispose();
                return (Session?)null;
            }

            session.Sync = new SessionSyncManager(session);
            session.AssetTransferer = new SessionAssetTransferer(session);
            session.Sync.Start();
            if (Engine.Current is { } e)
                e.ActiveSessionTransferer = session.AssetTransferer;

            LumoraLogger.Log("[lnl] Session joined as client");
            return (Session?)session;
        }).ConfigureAwait(false);
    }

    private bool Announces(SessionVisibility visibility)
        => (visibility == SessionVisibility.LAN || visibility == SessionVisibility.Public) && !Metadata.HideFromListing;

    internal void RefreshWorldClaim()
    {
        var metadata = Metadata;
        var world = World;
        if (metadata == null || world == null || !world.IsAuthority || IsDisposed)
            return;
        var id = world.ListingWorldId;
        bool mature = world.SessionMature;
        bool turnedMature = mature && !metadata.Mature;
        bool changed = metadata.WorldId != id || metadata.WorldTicket != world.PublishedWorldTicket || metadata.Mature != mature;
        metadata.WorldId = id;
        metadata.WorldTicket = world.PublishedWorldTicket;
        metadata.Mature = mature;
        if (mature)
            StopLANAnnouncer();
        else if (Announces(metadata.Visibility))
            StartLANAnnouncer();
        if (changed)
            _directoryClient?.PushListing();
        // 18+ turned on mid-session, users the door would now refuse get removed -xlinka
        if (turnedMature)
            Connections.RecheckAge();
    }

    private void StartLANAnnouncer()
    {
        // LAN discovery off or the session is 18+, no beacon on this network
        if (_lanAnnouncer != null || !EngineSettings.LanDiscovery || Metadata?.Mature == true)
            return;

        _lanAnnouncer = new LANAnnouncer();
        _lanAnnouncer.StartAnnouncing(Metadata);
    }

    private void StopLANAnnouncer()
    {
        _lanAnnouncer?.StopAnnouncing();
        _lanAnnouncer?.Dispose();
        _lanAnnouncer = null!;
    }

    // Task so callers can observe faults. runs detached, never block session setup on a network round-trip
    private async Task StartPublicServerRegistration()
    {
        await StartDirectoryAsync(StartNatNode());
    }

    private static readonly TimeSpan NatAddressWait = TimeSpan.FromSeconds(3);

    // directory takes Public and Friends, Friends needs a signed-in host. anything listed is also held on a NAT node -xlinka
    private static bool ShouldList(SessionVisibility visibility)
        => visibility == SessionVisibility.Public
           || (visibility == SessionVisibility.Contacts && !string.IsNullOrWhiteSpace(BackendAuthTokenProvider?.Invoke()));

    // Private or LAN, listed only after the first invite, hidden, with its NAT node, and stays so for the session
    // service only carries an invite to a known session, and the node is the way in from outside this network -xlinka
    private volatile bool _listedForInvites;

    private bool CanList(SessionVisibility visibility)
        => ShouldList(visibility)
           || (_listedForInvites && visibility is SessionVisibility.Private or SessionVisibility.LAN
               && !string.IsNullOrWhiteSpace(BackendAuthTokenProvider?.Invoke()));

    public bool IsListed => _directoryClient?.IsRegistered == true;

    public void ListForInvites()
    {
        if (IsDisposed || Metadata == null || World == null || !World.IsAuthority)
            return;
        _listedForInvites = true;
        if (_directoryClient != null || !CanList(Metadata.Visibility))
            return;
        _ = StartPublicServerRegistration().ContinueWith(t =>
        {
            if (t.IsFaulted)
                LumoraLogger.Warn($"[lnl] Session: listing for invites faulted - {t.Exception?.GetBaseException().Message}");
        }, TaskScheduler.Default);
    }

    private LNLListener? StartNatNode()
    {
        var listener = Connections.StartedListeners.OfType<LNLListener>().FirstOrDefault();
        if (listener == null)
            return null;
        if (Interlocked.CompareExchange(ref _natListener, listener, null) != null)
            return _natListener;
        listener.NatUrisChanged += OnNatUrisChanged;
        listener.PortMappingChanged += RebuildReachUrls;
        EngineSettings.Changed += OnNetworkSettingsChanged;
        listener.StartNodeLink();
        if (EngineSettings.PortForwarding)
            listener.StartPortMapping();
        _streamReach = new SessionStreamReach(Connections.StartedListeners, listener, RebuildReachUrls);
        _streamReach.Start(EngineSettings.PortForwarding);
        _ipv6Listed = EngineSettings.Ipv6;
        return listener;
    }

    private void StopNatNode()
    {
        var listener = Interlocked.Exchange(ref _natListener, null);
        if (listener == null)
            return;
        listener.NatUrisChanged -= OnNatUrisChanged;
        listener.PortMappingChanged -= RebuildReachUrls;
        EngineSettings.Changed -= OnNetworkSettingsChanged;
        listener.StopNodeLink();
        listener.StopPortMapping();
        Interlocked.Exchange(ref _streamReach, null)?.Stop();
        RebuildReachUrls(listener);
    }

    private SessionStreamReach? _streamReach;
    private List<Uri> _streamUrls = new();

    internal SessionStreamReach? StreamReach => _streamReach;

    private bool _ipv6Listed;

    // taking a forward back waits on the bloody router so it runs off the settings thread
    private void OnNetworkSettingsChanged()
    {
        var listener = _natListener;
        if (listener == null)
            return;
        if (EngineSettings.PortForwarding && listener.PortMapper == null)
            listener.StartPortMapping();
        else if (!EngineSettings.PortForwarding && listener.PortMapper != null)
            _ = Task.Run(listener.StopPortMapping);
        _streamReach?.Forwarding(EngineSettings.PortForwarding);
        if (_ipv6Listed != EngineSettings.Ipv6)
        {
            _ipv6Listed = EngineSettings.Ipv6;
            RebuildReachUrls();
        }
    }

    private void OnNatUrisChanged(IReadOnlyList<Uri> uris)
    {
        foreach (var uri in uris)
            LumoraLogger.Log($"[lnl] Session reachable from outside at {uri}");
        RebuildReachUrls();
    }

    private void RebuildReachUrls() => RebuildReachUrls(_natListener);

    // off main thread. list swapped whole, never edited in place. node addresses go after direct, ahead of Steam
    private void RebuildReachUrls(LNLListener? listener)
    {
        var metadata = Metadata;
        if (metadata == null || IsDisposed)
            return;
        bool held = listener != null && listener == _natListener;
        var mapped = held && listener!.PortMapper is { State: Lumora.Nexus.Transport.PortMapping.PortMapState.Mapped, External: { } external }
            ? SessionUrlBuilder.BuildLNLUrl(external.Address.ToString(), external.Port, metadata.SessionId)
            : null;
        var direct = new List<Uri>();
        var rest = new List<Uri>();
        foreach (var url in metadata.SessionURLs ?? new List<Uri>())
        {
            if (url == null || string.Equals(url.Scheme, LNLNetworkManager.NAT_SCHEME, StringComparison.OrdinalIgnoreCase)
                || string.Equals(url.Scheme, Lumora.Nexus.Transport.LNT.LNTNetworkManager.NAT_SCHEME, StringComparison.OrdinalIgnoreCase)
                || Equals(url, _mappedUrl) || IsIpv6Direct(url) || _streamUrls.Contains(url))
                continue;
            (string.Equals(url.Scheme, LNLNetworkManager.SCHEME, StringComparison.OrdinalIgnoreCase) ? direct : rest).Add(url);
        }
        int port = listener?.LocalUri?.Port ?? direct.FirstOrDefault()?.Port ?? 0;
        if (EngineSettings.Ipv6 && port > 0)
        {
            foreach (var address in Lumora.Nexus.Transport.HostAddresses.GlobalIpv6)
                direct.Add(SessionUrlBuilder.BuildLNLUrl(address.ToString(), port, metadata.SessionId));
        }
        if (mapped != null)
        {
            direct.Add(mapped);
            if (!Equals(mapped, _mappedUrl))
                LumoraLogger.Log($"[lnl] Session reachable through the router at {mapped}");
        }
        _mappedUrl = mapped;
        if (held)
            direct.AddRange(listener!.NatUris);
        _streamUrls = held && _streamReach != null ? _streamReach.Urls(metadata.SessionId) : new List<Uri>();
        direct.AddRange(_streamUrls);
        // the listing names the region of the node really holding it, browsers ping that region -xlinka
        if (held && listener!.NatNode is { } node && !string.IsNullOrWhiteSpace(node.Region))
            metadata.Region = node.Region.Trim();
        direct.AddRange(rest);
        metadata.SessionURLs = direct;
        metadata.LastUpdate = DateTime.UtcNow;
        _lanAnnouncer?.UpdateMetadata(metadata);
        _directoryClient?.SendHeartbeat(metadata.ActiveUsers, GetUserList(), GetUserIds());
    }

    private Uri? _mappedUrl;

    private static bool IsIpv6Direct(Uri url)
        => string.Equals(url.Scheme, LNLNetworkManager.SCHEME, StringComparison.OrdinalIgnoreCase)
           && url.HostNameType == UriHostNameType.IPv6;

    private async Task StartDirectoryAsync(LNLListener? nat)
    {
        if (_directoryClient != null)
            return;

        BackendSessionDirectoryClient? client = null;
        try
        {
            var backendUrl = BackendSessionDirectoryUrl;
            // auth tokens go over this URL, warn on plain http unless it's loopback
            if (backendUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !backendUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase)
                && !backendUrl.Contains("127.0.0.1", StringComparison.Ordinal))
            {
                LumoraLogger.Warn($"[lnl] Session: backend directory URL '{backendUrl}' is plain http; use https in deployment.");
            }

            // guest listing stays guest for the session, a sign in mid-session presents a different owner for that listing
            bool asGuest = string.IsNullOrWhiteSpace(BackendAuthTokenProvider?.Invoke());
            client = new BackendSessionDirectoryClient(
                backendUrl,
                asGuest ? () => null : () => BackendAuthTokenProvider?.Invoke());
            _directoryClient = client;
            if (asGuest)
                LumoraLogger.Log("[lnl] Session: not signed in, listing the session as a guest");

            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (nat != null && nat.NatUris.Count == 0 && _natListener == nat && waited.Elapsed < NatAddressWait)
                await Task.Delay(100);
            if (_directoryClient != client)
                return;

            RefreshWorldClaim();

            // true = publisher running, not that the first register worked. it retries and re-registers if the
            // directory expires us
            // only a missing token gives up here
            if (await client.StartAsync(Metadata, GetUserList, GetUserIds))
            {
                LumoraLogger.Log($"[lnl] Session publishing to backend directory at {BackendSessionDirectoryUrl}");
                return;
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[lnl] Session: Backend directory registration failed - {ex.Message}");
        }
        if (client == null)
            return;
        // only our own, a flip to Private and back can already have handed the slot to a newer client
        if (Interlocked.CompareExchange(ref _directoryClient, null, client) == client)
            client.Dispose();
    }

    private string[] GetUserList()
    {
        bool server = Engine.IsDedicatedServer;
        if (World == null)
            return server ? Array.Empty<string>() : new[] { Metadata?.HostUsername ?? "Host" };

        var users = World.GetAllUsers();
        if (users == null || users.Count == 0)
            return server ? Array.Empty<string>() : new[] { Metadata?.HostUsername ?? "Host" };

        var usernames = new List<string>();
        foreach (var user in users)
        {
            if (server && user.IsHost)
                continue;
            var name = user.UserName?.Value;
            if (!string.IsNullOrEmpty(name))
                usernames.Add(name);
        }

        if (server)
            return usernames.ToArray();
        return usernames.Count > 0 ? usernames.ToArray() : new[] { Metadata?.HostUsername ?? "Host" };
    }

    private string[] GetUserIds()
    {
        var world = World;
        if (world == null)
            return Array.Empty<string>();

        var ids = new List<string>();
        bool server = Engine.IsDedicatedServer;
        foreach (var user in world.GetAllUsers())
        {
            if (server && user != null && user.IsHost)
                continue;
            var id = user?.AccountId?.Value;
            if (!string.IsNullOrEmpty(id) && !ids.Contains(id))
                ids.Add(id);
        }
        return ids.ToArray();
    }

    private void StopPublicServerRegistration()
    {
        StopNatNode();

        var directory = _directoryClient;
        _directoryClient = null;
        if (directory == null)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await directory.StopAsync();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"[lnl] Session: Backend directory unregister failed - {ex.Message}");
            }
            finally
            {
                directory.Dispose();
            }
        });
    }

    public void Poll()
    {
        Connections.Poll();
    }

    // the owner's frames out through the host to everyone, any thread. the host checks the stream is the sender's
    // sequence is opaque here, the stream counts its own
    // false if the stream isnt local, the payload is over the cap or theres no targets
    public bool SendRawFrame(Stream stream, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (Sync == null || IsDisposed) return false;
        return Sync.EnqueueRawFrame(stream, sequence, payload);
    }

    // a viewer's answer to the stream's owner alone, any thread
    public bool SendRawFrameToOwner(Stream stream, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (Sync == null || IsDisposed) return false;
        return Sync.EnqueueRawFrameToOwner(stream, sequence, payload);
    }

    public void UpdateMetadata(Action<SessionMetadata> update)
    {
        if (Metadata == null)
            return;

        update?.Invoke(Metadata);
        Metadata.LastUpdate = DateTime.UtcNow;

        _lanAnnouncer?.UpdateMetadata(Metadata);
    }

    internal void OnUserCountChanged(int count)
    {
        if (Metadata == null)
            return;
        if (Engine.IsDedicatedServer && World?.IsAuthority == true)
            count = System.Math.Max(0, count - 1);

        Metadata.ActiveUsers = count;
        Metadata.LastUpdate = DateTime.UtcNow;

        _lanAnnouncer?.UpdateMetadata(Metadata);

        _directoryClient?.SendHeartbeat(count, GetUserList(), GetUserIds());
    }

    public void SetVisibility(SessionVisibility visibility)
    {
        if (Metadata == null)
            return;
        if (visibility != SessionVisibility.Private && Lumora.Core.Management.WorldManager.IsLocalHome(World))
        {
            LumoraLogger.Warn($"Session: the local world stays private, visibility {visibility} refused");
            visibility = SessionVisibility.Private;
        }

        var oldVisibility = Metadata.Visibility;
        Metadata.Visibility = visibility;
        Metadata.LastUpdate = DateTime.UtcNow;

        bool shouldAnnounceLAN = Announces(visibility);
        bool wasAnnouncingLAN = Announces(oldVisibility);

        if (shouldAnnounceLAN && !wasAnnouncingLAN)
        {
            StartLANAnnouncer();
        }
        else if (!shouldAnnounceLAN && wasAnnouncingLAN)
        {
            StopLANAnnouncer();
        }
        else if (shouldAnnounceLAN)
        {
            _lanAnnouncer?.UpdateMetadata(Metadata);
        }

        if (!CanList(visibility))
        {
            if (_directoryClient != null || _natListener != null)
                StopPublicServerRegistration();
            return;
        }

        if (_directoryClient == null)
        {
            _ = StartPublicServerRegistration().ContinueWith(t =>
            {
                if (t.IsFaulted)
                    LumoraLogger.Warn($"[lnl] Session: Public server registration faulted - {t.Exception?.GetBaseException().Message}");
            }, TaskScheduler.Default);
            return;
        }

        if (oldVisibility != visibility)
            _directoryClient.PushListing();
        StartNatNode();
    }

    // hidden from lists = no LAN beacon and the directory keeps the session where browsers dont read it
    // invites, orbs and portals still reach it
    public void SetHiddenFromLists(bool hidden)
    {
        if (Metadata == null || Metadata.HideFromListing == hidden)
            return;
        Metadata.HideFromListing = hidden;
        Metadata.LastUpdate = DateTime.UtcNow;
        if (Announces(Metadata.Visibility))
            StartLANAnnouncer();
        else
            StopLANAnnouncer();
        _directoryClient?.PushListing();
    }

    // metadata the directory reads changed without a visibility change, like a group session's access tag - xlinka
    public void RefreshListing()
    {
        if (Metadata == null || IsDisposed)
            return;
        Metadata.LastUpdate = DateTime.UtcNow;
        _lanAnnouncer?.UpdateMetadata(Metadata);
        _directoryClient?.PushListing();
    }

    // build identity changed while hosting cos something got loaded into it, listings take the new one
    // browsers on the old build drop the session, the new build finds it
    public void RefreshBuild()
    {
        if (Metadata == null || IsDisposed)
            return;
        Metadata.VersionHash = Lumora.Core.Security.Integrity.BuildIdentity.Hash;
        Metadata.LastUpdate = DateTime.UtcNow;
        _lanAnnouncer?.UpdateMetadata(Metadata);
        _directoryClient?.PushListing();
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;

        LumoraLogger.Log("[lnl] Disposing session");

        StopLANAnnouncer();

        StopPublicServerRegistration();

        AssetTransferer?.Dispose();
        if (Engine.Current?.ActiveSessionTransferer == AssetTransferer)
            Engine.Current!.ActiveSessionTransferer = null!;

        RawFrames.Clear();
        Sync?.Dispose();
        Connections?.Dispose();

        World = null!;
        Metadata = null!;
    }
}
