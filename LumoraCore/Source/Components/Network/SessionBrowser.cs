// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Nexus.Discovery;
using Lumora.Core.Networking.Session;
using Lumora.Nexus.Cloud;
using Lumora.Core.Security.Integrity;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Network;

[ComponentCategory("Network")]
public class SessionBrowser : Component
{
    private LANDiscovery _discovery = null!;
    private BackendSessionDirectoryQuery _backendQuery = null!;

    private readonly Dictionary<string, SessionListEntry> _sessions = new();
    private readonly object _sessionsLock = new();

    private readonly HashSet<string> _backendKeys = new();

    // directory's member names per session key. a session also seen on LAN stays the LAN copy, which has no names
    // and is replaced on every announcement, so names come from here each time
    private readonly Dictionary<string, List<string>> _directoryRosters = new();

    // key of our own hosted session, kept fresh and dropped when hosting stops
    private string? _ownSessionKey;

    // republish our own session on a light timer from live metadata, our own broadcast is filtered out -xlinka
    private float _ownRefreshTimer;
    private const float OwnRefreshInterval = 1f; // seconds

    public readonly Sync<bool> IsScanning;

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

    public event Action<SessionListEntry> OnSessionFound = null!;

    public event Action<string> OnSessionLost = null!;

    public event Action<SessionListEntry> OnSessionUpdated = null!;

    public SessionBrowser()
    {
        IsScanning = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        GameIntegrity.Changed += OnBuildChanged;
    }

    public override void OnDestroy()
    {
        GameIntegrity.Changed -= OnBuildChanged;
        StopScanning();
        base.OnDestroy();
    }

    // only list sessions on this exact build, another release or modified game files on either side can't be joined
    // blocks on the startup integrity check, on the feed threads that call it
    private static bool Listable(SessionListEntry entry) => BuildIdentity.Matches(entry.VersionHash);

    private void OnBuildChanged()
    {
        lock (_sessionsLock)
        {
            _sessions.Clear();
            _backendKeys.Clear();
            _directoryRosters.Clear();
        }
        _ownSessionKey = null;
        _backendQuery?.RequestRefresh();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (!IsScanning.Value)
            return;

        // keep our own hosted session live in the list, user count and name, removed as soon as hosting stops. local
        // stand-in for the host re-announcing -xlinka
        _ownRefreshTimer += delta;
        if (_ownRefreshTimer >= OwnRefreshInterval)
        {
            _ownRefreshTimer = 0f;
            RefreshOwnHostedSession();
        }
    }

    public bool DirectoryAnswered { get; private set; }

    // also false when polling never started, check IsScanning alongside it
    public bool BackendUnreachable => _backendQuery?.IsUnreachable ?? true;

    // LAN discovery is already continuous, this only nudges the backend poll off its interval
    public void RequestRefresh() => _backendQuery?.RequestRefresh();

    public void StartScanning()
    {
        if (_discovery != null)
            return;

        _discovery = new LANDiscovery();
        _discovery.SessionFound += OnDiscoveryFound;
        _discovery.SessionLost += OnDiscoveryLost;
        _discovery.SessionUpdated += OnDiscoveryUpdated;
        // LAN discovery off in network settings, only directory listings show
        bool listenLocally = EngineSettings.LanDiscovery;

        // hosting, so ignore our own announcer or discovery lists our broadcast copy, RefreshOwnHostedSession lists
        // it from live metadata -xlinka
        Guid? ignoreId = null;
        if (World?.Session != null)
        {
            var announcerId = World.Session.LANAnnouncerId;
            if (announcerId != Guid.Empty)
            {
                ignoreId = announcerId;
                LumoraLogger.Debug($"SessionBrowser: Filtering out own announcer ID: {announcerId}");
            }
        }

        if (listenLocally)
            _discovery.StartDiscovery(ignoreId);

        // polls on its own thread, reports through the same upsert path
        _backendQuery = new BackendSessionDirectoryQuery(Lumora.Core.Networking.Session.Session.BackendSessionDirectoryUrl,
            () => BuildIdentity.TryGetHash(out var build) ? build : null,
            () => Lumora.Core.Networking.Session.Session.BackendAuthTokenProvider?.Invoke());
        _backendQuery.OnResults += OnBackendResults;
        _backendQuery.Start();

        IsScanning.Value = true;

        // list our own hosted session right away, OnUpdate keeps it fresh
        _ownRefreshTimer = 0f;
        RefreshOwnHostedSession();

        LumoraLogger.Debug("SessionBrowser: Started scanning for sessions");
    }

    public void StopScanning()
    {
        if (_backendQuery != null)
        {
            _backendQuery.OnResults -= OnBackendResults;
            _backendQuery.Dispose();
            _backendQuery = null!;
        }

        if (_discovery == null)
        {
            IsScanning.Value = false;
            return;
        }

        _discovery.SessionFound -= OnDiscoveryFound;
        _discovery.SessionLost -= OnDiscoveryLost;
        _discovery.SessionUpdated -= OnDiscoveryUpdated;
        _discovery.StopDiscovery();
        _discovery.Dispose();
        _discovery = null!;

        IsScanning.Value = false;

        LumoraLogger.Debug("SessionBrowser: Stopped scanning");
    }

    public void ClearSessions()
    {
        lock (_sessionsLock)
        {
            _sessions.Clear();
            _backendKeys.Clear();
            _directoryRosters.Clear();
        }
        _ownSessionKey = null;
        _discovery?.ClearSessions();
    }

    public List<SessionListEntry> GetSessions()
    {
        lock (_sessionsLock)
        {
            return _sessions.Values.ToList();
        }
    }

    public SessionListEntry GetSession(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
            return null!;

        lock (_sessionsLock)
        {
            return _sessions.TryGetValue(sessionId.ToLowerInvariant(), out var entry) ? entry : null!;
        }
    }

    // a friend's Friends session is only found by id, under this machine's sign-in, and stays unlisted
    // completes off the update -xlinka
    public async System.Threading.Tasks.Task<SessionListEntry?> FindSessionAsync(string sessionId)
    {
        var listed = GetSession(sessionId);
        if (listed != null)
            return listed;
        var query = _backendQuery;
        if (query == null || string.IsNullOrEmpty(sessionId))
            return null;
        var dto = await query.GetSessionAsync(sessionId, Lumora.Core.Networking.Session.Session.BackendAuthTokenProvider?.Invoke())
            .ConfigureAwait(false);
        return dto == null ? null : BuildEntry(dto);
    }

    // --- Single choke point every source funnels through -------------------------------------------------

    // keyed by SessionId. OnSessionFound for new, OnSessionUpdated for known, so a session never lists twice however
    // many sources report it -xlinka
    private void Upsert(SessionListEntry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.SessionId))
            return;

        string key = entry.SessionId.ToLowerInvariant();
        bool isNew;
        lock (_sessionsLock)
        {
            if (entry.Source == SessionSource.Local && entry.UserList.Count == 0 && _directoryRosters.TryGetValue(key, out var roster))
                entry.UserList = roster;
            // LAN announcements carry no world so keep the directorys
            if (entry.Source == SessionSource.Local && string.IsNullOrEmpty(entry.WorldId) && _sessions.TryGetValue(key, out var known))
                entry.WorldId = known.WorldId;
            isNew = !_sessions.ContainsKey(key);
            _sessions[key] = entry;

            // seen locally so not the directorys to remove, its listing lags by up to a poll
            if (entry.Source == SessionSource.Local)
                _backendKeys.Remove(key);
        }

        if (isNew)
        {
            LumoraLogger.Debug($"SessionBrowser: Found session '{entry.Name}' ({entry.ActiveUsers}/{entry.MaxUsers} users)");
            OnSessionFound?.Invoke(entry);
        }
        else
        {
            OnSessionUpdated?.Invoke(entry);
        }
    }

    private void Remove(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
            return;

        string key = sessionId.ToLowerInvariant();
        SessionListEntry? removed = null;
        lock (_sessionsLock)
        {
            if (_sessions.TryGetValue(key, out removed))
                _sessions.Remove(key);
            _backendKeys.Remove(key);
        }

        if (removed != null)
        {
            LumoraLogger.Debug($"SessionBrowser: Lost session '{removed.Name}'");
            OnSessionLost?.Invoke(sessionId);
        }
    }

    // --- LAN discovery feed ------------------------------------------------------------------------------

    private void OnDiscoveryFound(DiscoveredSession discovered) => UpsertLocal(CreateEntry(discovered));

    private void OnDiscoveryUpdated(DiscoveredSession discovered) => UpsertLocal(CreateEntry(discovered));

    private void UpsertLocal(SessionListEntry entry)
    {
        if (Listable(entry))
            Upsert(entry);
        else
            Remove(entry.SessionId);
    }

    private void OnDiscoveryLost(string sessionId) => Remove(sessionId);

    // --- Backend directory feed --------------------------------------------------------------------------

    // prefer live local and LAN records over directory snapshots
    // missing directory rows expire even when the returned snapshot is empty - xlinka
    private void OnBackendResults(IReadOnlyList<SessionListingDto> listings)
    {
        DirectoryAnswered = true;
        var seen = new HashSet<string>();
        var fresh = new List<SessionListEntry>(listings.Count);

        for (int i = 0; i < listings.Count; i++)
        {
            var entry = BuildEntry(listings[i]);
            if (entry == null)
                continue;   // no session id or dialable URL, nothing we could join
            if (!Listable(entry))
                continue;   // another build, unjoinable, dropped like a vanished listing

            string key = entry.SessionId.ToLowerInvariant();
            if (key == _ownSessionKey)
                continue;

            if (!seen.Add(key))
                continue;   // duplicate id in one snapshot

            fresh.Add(entry);
        }

        var stale = new List<string>();
        var updates = new List<SessionListEntry>(fresh.Count);

        lock (_sessionsLock)
        {
            foreach (var key in _backendKeys)
            {
                if (!seen.Contains(key))
                    stale.Add(key);
            }

            _directoryRosters.Clear();
            for (int i = 0; i < fresh.Count; i++)
            {
                string key = fresh[i].SessionId.ToLowerInvariant();
                _directoryRosters[key] = fresh[i].UserList;
                if (_sessions.TryGetValue(key, out var existing) && existing.Source == SessionSource.Local)
                {
                    // LAN copy wins, except user list and world id, which only the directory has
                    existing.UserList = fresh[i].UserList;
                    existing.WorldId = fresh[i].WorldId;
                    existing.HostIsWorldOwner = fresh[i].HostIsWorldOwner;
                    existing.Region = fresh[i].Region;
                    existing.StartedUtc = fresh[i].StartedUtc;
                    continue;
                }
                updates.Add(fresh[i]);
            }
        }

        // Upsert/Remove take the lock and raise events, call them outside it
        for (int i = 0; i < stale.Count; i++)
            Remove(stale[i]);

        for (int i = 0; i < updates.Count; i++)
        {
            Upsert(updates[i]);
            lock (_sessionsLock)
            {
                _backendKeys.Add(updates[i].SessionId.ToLowerInvariant());
            }
        }
    }

    // --- Own hosted session feed -------------------------------------------------------------------------

    private void RefreshOwnHostedSession()
    {
        var session = World?.Session;
        var m = session?.Metadata;

        if (session == null || session.LANAnnouncerId == Guid.Empty || m == null || string.IsNullOrEmpty(m.SessionId))
        {
            if (_ownSessionKey != null)
            {
                Remove(_ownSessionKey);
                _ownSessionKey = null;
            }
            return;
        }

        var entry = BuildEntry(m);
        _ownSessionKey = entry.SessionId.ToLowerInvariant();
        Upsert(entry);
    }

    // --- Entry builders ----------------------------------------------------------------------------------

    private static SessionListEntry CreateEntry(DiscoveredSession discovered)
    {
        var entry = BuildEntry(discovered.Metadata);
        entry.JoinUrl = discovered.GetConnectionUrl();
        if (entry.JoinUrl != null && !entry.JoinUrls.Contains(entry.JoinUrl))
            entry.JoinUrls.Insert(0, entry.JoinUrl);
        return entry;
    }

    private static SessionListEntry BuildEntry(SessionMetadata m)
    {
        return new SessionListEntry
        {
            SessionId = m.SessionId,
            Name = m.Name,
            Description = m.Description,
            HostUsername = m.HostUsername,
            HostUserId = m.HostUserId ?? "",
            ActiveUsers = m.ActiveUsers,
            MaxUsers = m.MaxUsers,
            Visibility = m.Visibility,
            JoinUrl = (m.SessionURLs != null && m.SessionURLs.Count > 0) ? m.SessionURLs[0] : null!,
            JoinUrls = m.SessionURLs != null ? m.SessionURLs.Where(u => u != null).ToList() : new List<Uri>(),
            ThumbnailUrl = m.ThumbnailUrl,
            ThumbnailBase64 = m.ThumbnailBase64,
            Tags = m.Tags != null ? new List<string>(m.Tags) : new List<string>(),
            VersionHash = m.VersionHash ?? "",
            WorldId = m.WorldId ?? "",
            Mature = m.Mature,
            Region = m.Region ?? "",
            Source = SessionSource.Local
        };
    }

    // the directory names its own picture route without a host, it lives wherever the directory does
    private static string DirectoryPicture(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "";
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp))
            return absolute.AbsoluteUri;
        if (!url.StartsWith("/", StringComparison.Ordinal) || url.StartsWith("//", StringComparison.Ordinal)
            || !Uri.TryCreate(Lumora.Core.Networking.Session.Session.BackendSessionDirectoryUrl, UriKind.Absolute, out var directory))
            return "";
        return Uri.TryCreate(directory, url, out var resolved) ? resolved.AbsoluteUri : "";
    }

    private static SessionListEntry? BuildEntry(SessionListingDto dto)
    {
        if (dto == null || string.IsNullOrEmpty(dto.SessionId))
            return null;

        var joinUrls = new List<Uri>();
        if (dto.SessionUrls != null)
        {
            foreach (var raw in dto.SessionUrls)
            {
                if (Uri.TryCreate(raw, UriKind.Absolute, out var parsed))
                    joinUrls.Add(parsed);
            }
        }

        if (joinUrls.Count == 0)
            return null;
        var joinUrl = joinUrls[0];

        return new SessionListEntry
        {
            SessionId = dto.SessionId,
            // older directories return the session id here, not a world id
            WorldId = dto.WorldIdentifier == dto.SessionId ? "" : dto.WorldIdentifier ?? "",
            Mature = dto.Mature,
            HostIsWorldOwner = dto.HostIsWorldOwner,
            Name = dto.Name ?? "",
            Description = dto.Description ?? "",
            HostUsername = dto.HostUsername ?? "",
            HostUserId = dto.HostUserId ?? "",
            ActiveUsers = dto.ActiveUsers,
            MaxUsers = dto.MaxUsers,
            Visibility = dto.AccessLevel,
            JoinUrl = joinUrl,
            JoinUrls = joinUrls,
            ThumbnailUrl = DirectoryPicture(dto.ThumbnailUrl),
            ThumbnailBase64 = null,
            Tags = dto.Tags != null ? new List<string>(dto.Tags) : new List<string>(),
            UserList = dto.UserList != null ? new List<string>(dto.UserList) : new List<string>(),
            VersionHash = dto.CompatibilityHash ?? "",
            // the directory says "default" for a host that named no region
            Region = string.IsNullOrWhiteSpace(dto.Region) || string.Equals(dto.Region, "default", StringComparison.OrdinalIgnoreCase) ? "" : dto.Region.Trim(),
            StartedUtc = dto.CreatedUtc == default ? null : dto.CreatedUtc,
            Source = SessionSource.Internet
        };
    }
}
