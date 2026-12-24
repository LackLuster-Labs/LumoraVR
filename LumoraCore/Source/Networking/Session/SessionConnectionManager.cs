// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Transport;
using Lumora.Nexus.Protocol;
using Lumora.Nexus.Transport.LNL;
using Lumora.Core.Security.Integrity;
using LegacyJoinGrantData = Lumora.Core.Networking.Messages.JoinGrantData;
using LegacyJoinRequestData = Lumora.Core.Networking.Messages.JoinRequestData;
using LegacyJoinRejectData = Lumora.Core.Networking.Messages.JoinRejectData;
using LegacyJoinChallengeData = Lumora.Core.Networking.Messages.JoinChallengeData;
using LegacyJoinAuthenticateData = Lumora.Core.Networking.Messages.JoinAuthenticateData;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

public partial class SessionConnectionManager : IDisposable
{
    private readonly object _lock = new();
    private readonly Dictionary<IConnection, User> _connectionToUser = new();
    private readonly Dictionary<User, IConnection> _userToConnection = new();
    private readonly HashSet<IConnection> _pendingConnections = new(); // Connections waiting for JoinRequest
    private readonly Dictionary<string, int> _pendingByIp = new();     // IP -> count of pending connections

    private readonly Dictionary<IConnection, PendingJoin> _pendingAuth = new();

    private sealed class PendingJoin
    {
        public LegacyJoinRequestData Request;
        public byte[] Nonce = null!;
        public DateTime CreatedAt = DateTime.UtcNow;
    }

    // domain separation so a signature from one handshake step cant be replayed as another, host vs joiner vs account
    // proof
    // both sides build payloads with these -xlinka
    private const string JoinContextHost = "lumora-join-host";
    private const string JoinContextHostAccount = "lumora-join-host-account";
    private const string JoinContextUserMachine = "lumora-join-user-machine";
    private const string JoinContextUserAccount = "lumora-join-user-account";

    // client side, nonce from our JoinRequest for the host to sign. verify the host before sending our own signature -xlinka
    private byte[]? _hostVerificationToken;

    public Session Session { get; private set; }
    public World World => (Session?.World) ?? null!;

    private readonly List<IListener> _listeners = new();
    public IListener Listener => _listeners.Count > 0 ? _listeners[0] : null!;
    public IReadOnlyList<IListener> StartedListeners => _listeners;
    public IConnection HostConnection { get; private set; } = null!;

    public (ulong Received, ulong Sent) TrafficTotals()
    {
        lock (_lock)
        {
            if (HostConnection != null)
                return (HostConnection.ReceivedBytes, HostConnection.SentBytes);
            ulong received = 0, sent = 0;
            foreach (var connection in _connectionToUser.Keys)
            {
                received += connection.ReceivedBytes;
                sent += connection.SentBytes;
            }
            return (received, sent);
        }
    }

    // ms round trip to the host, 0 on the host, -1 until a guest's is known
    public int PingToHost => HostConnection?.Ping ?? 0;

    public event Action OnHostDisconnected = null!;

    public SessionConnectionManager(Session session)
    {
        Session = session;
    }

    public bool StartListener(ushort port, string preferredScheme = null!)
    {
        if (_listeners.Count > 0)
        {
            throw new InvalidOperationException("Listeners already started");
        }

        var sessionId = Session?.Metadata?.SessionId;

        // listen on EVERY registered transport, each one advertises a URL. listen on just one and an advertised
        // lnl:// URL
        // is a dead port. a transport that cant start gets skipped, never fatal. preferredScheme restricts to that one -xlinka
        IEnumerable<INetworkManager> managers;
        if (preferredScheme != null)
        {
            var only = NetworkManagerRegistry.FindForScheme(preferredScheme);
            managers = only != null ? new[] { only } : System.Array.Empty<INetworkManager>();
        }
        else
        {
            managers = NetworkManagerRegistry.Managers;
        }

        foreach (var manager in managers)
        {
            IListener listener;
            try
            {
                listener = manager.CreateListener(port, sessionId!);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"[lnl] StartListener: {manager.GetType().Name} could not start a listener - skipping ({ex.Message})");
                continue;
            }

            if (listener == null || !listener.IsActive)
            {
                LumoraLogger.Warn($"[lnl] StartListener: {manager.GetType().Name} listener not active on port {port} - skipping");
                continue;
            }

            listener.PeerConnected += OnPeerConnected;
            listener.PeerDisconnected += OnPeerDisconnected;
            _listeners.Add(listener);

            LumoraLogger.Log($"[lnl] Listener started ({manager.GetType().Name}, port {port}, sessionId={sessionId ?? "(none)"})");
        }

        if (_listeners.Count == 0)
        {
            // none registered is the quit path, the transports stop before the worlds go, not a taken port - xlinka
            LumoraLogger.Error(NetworkManagerRegistry.Managers.Count == 0
                ? $"[lnl] StartListener: no transports are running (the game is shutting down), nothing listens on port {port}"
                : $"[lnl] StartListener: no transport could open a listener on port {port}");
            return false;
        }

        return true;
    }

    public async Task<bool> ConnectToAsync(IEnumerable<Uri> addresses)
    {
        // every advertised address nearest first, see SessionAddressOrder. falls through on failure, returns on the
        // first that connects -xlinka
        int attempts = 0;
        foreach (var address in SessionAddressOrder.Order(addresses))
        {
            if (address == null)
                continue;
            attempts++;
            LumoraLogger.Log($"[lnl] Connect attempt {attempts}: {address}");
            if (await TryConnectAsync(address))
                return true;
            LumoraLogger.Warn($"[lnl] Address failed, trying next: {address}");
        }

        LumoraLogger.Error(attempts == 0
            ? "[lnl] No addresses provided"
            : $"[lnl] All {attempts} address(es) failed to connect");
        return false;
    }

    private async Task<bool> TryConnectAsync(Uri uri)
    {
        // same-machine join, host address is one of this machines IPs so dial 127.0.0.1. the LAN IP goes out the
        // default-route interface, often some bloody Hyper-V/WSL/VPN adapter, and misses the local host process -xlinka
        if (IsLocalAddress(uri.Host))
        {
            var loopback = new UriBuilder(uri) { Host = "127.0.0.1" }.Uri;
            LumoraLogger.Log($"[lnl] ConnectToAsync: '{uri.Host}' is this machine - dialing same-PC host over loopback {loopback}");
            uri = loopback;
        }

        LumoraLogger.Debug($"[lnl] Connecting to {uri}");

        var manager = NetworkManagerRegistry.FindForUri(uri);
        if (manager == null)
        {
            LumoraLogger.Error($"[lnl] ConnectToAsync: no registered network manager handles scheme '{uri.Scheme}'");
            return false;
        }

        var connection = manager.CreateConnection(uri);

        // callbacks fire inside PollEvents on the MAIN thread, inline awaiters would run the join handshake and the
        // Sync.Start() blocking init wait right in the poll and the joining client freezes solid -xlinka
        var taskCompletionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        connection.Connected += (c) =>
        {
            LumoraLogger.Log($"[lnl] Connected to {c.Address}");
            taskCompletionSource.TrySetResult(true);
        };

        connection.ConnectionFailed += (c) =>
        {
            LumoraLogger.Error($"[lnl] Connection failed: {c.FailReason}");
            taskCompletionSource.TrySetResult(false);
        };

        connection.Closed += (c) =>
        {
            LumoraLogger.Warn($"[lnl] Connection closed: {c.FailReason}");
            taskCompletionSource.TrySetResult(false);
            
            if (HostConnection == c)
            {
                OnHostDisconnected?.Invoke();
            }
        };

        connection.DataReceived += (data, length) => OnConnectionDataReceived(connection, data, length);
        connection.Connect(null!);

        var timeoutTask = Task.Delay(SessionAddressOrder.ConnectTimeoutMs(uri));
        var completedTask = await Task.WhenAny(taskCompletionSource.Task, timeoutTask);
        bool success = completedTask == taskCompletionSource.Task && taskCompletionSource.Task.Result;

        if (success)
        {
            HostConnection = connection;

            SendJoinRequest();
            return true;
        }

        if (completedTask == timeoutTask)
        {
            LumoraLogger.Warn($"[lnl] Connection timed out: {uri}");
        }

        connection.Close();
        return false;
    }

    // true if host is an IPv4 address of THIS machine, loopback or own interfaces, so the join target is a session on
    // the same PC -xlinka
    private static bool IsLocalAddress(string host)
    {
        // IPv4 only, IPv6 is dialled as is so an IPv6 join stays IPv6
        if (string.IsNullOrEmpty(host) || !IPAddress.TryParse(host, out var target) || target.AddressFamily != AddressFamily.InterNetwork)
            return false;

        if (IPAddress.IsLoopback(target))
            return true;

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && ua.Address.Equals(target))
                        return true;
                }
            }
        }
        catch
        {
            // enumeration failing means no redirect, the normal LAN-IP dial still runs
        }

        return false;
    }

    private void SendJoinRequest()
    {
        if (HostConnection == null)
        {
            LumoraLogger.Error("[lnl] SendJoinRequest: No host connection");
            return;
        }

        var identity = Lumora.Core.Security.MachineIdentity.Local;
        var cdn = Engine.Current?.CDNClient;
        bool hasAccount = cdn != null && cdn.HasAccountIdentity;

        var hostVerificationToken = RandomNumberGenerator.GetBytes(32);
        _hostVerificationToken = hostVerificationToken;

        var requestData = new LegacyJoinRequestData
        {
            // host log only, the host names us from what we prove, never this
            UserName = Engine.Current?.LocalUserName ?? Environment.MachineName,
            MachineID = identity.MachineId,
            MachinePublicKey = identity.PublicKey,
            UserID = "",
            HeadDevice = (byte)(Engine.Current?.InputInterface?.CurrentHeadOutputDevice ?? HeadOutputDevice.Screen),
            // signed in = account + login session so the host can fetch our cloud-published key and verify it
            // empty = guest, machine key only -xlinka
            AccountUserId = hasAccount ? cdn!.AccountUserId! : "",
            AccountSessionId = hasAccount ? cdn!.AccountSessionId! : "",
            HostVerificationToken = hostVerificationToken
        };

        var controlMessage = new ControlMessage(ControlMessage.Message.JoinRequest)
        {
            Payload = requestData.Encode()
        };

        byte[] encoded = controlMessage.Encode();
        HostConnection.Send(encoded, encoded.Length, reliable: true, background: false);

        LumoraLogger.Debug($"[lnl] Sent JoinRequest to host - UserName='{requestData.UserName}'");
    }

    private void OnPeerConnected(IConnection peer)
    {
        if (World?.SyncController is { } sync)
            sync.DropFieldDeltas = false;
        var ip = GetIpKey(peer);

        // cap total pending and pending per IP so connections that never send a JoinRequest cant exhaust host memory/sockets
        bool admit;
        List<IConnection>? reclaimed;
        lock (_lock)
        {
            // known peer, a second handler would run every message twice and a second address count would never get
            // paid back -xlinka
            if (_pendingConnections.Contains(peer) || _pendingAuth.ContainsKey(peer) || _connectionToUser.ContainsKey(peer))
            {
                LumoraLogger.Debug($"[lnl] Peer {peer.Identifier} announced again; already known");
                return;
            }

            reclaimed = ReclaimStalePendingAuthLocked();

            // mid-handshake connections count too, or a freed pending slot could be reused to slip past the cap -xlinka
            if (_pendingConnections.Count + _pendingAuth.Count >= NetworkLimits.MaxPendingConnections)
            {
                admit = false;
            }
            else if (_pendingByIp.TryGetValue(ip, out var perIp) && perIp >= NetworkLimits.MaxPendingPerIP)
            {
                admit = false;
            }
            else
            {
                admit = true;
                _pendingConnections.Add(peer);
                _pendingByIp[ip] = _pendingByIp.TryGetValue(ip, out var n) ? n + 1 : 1;
            }
        }

        RejectStalePendingAuth(reclaimed);

        if (!admit)
        {
            LumoraLogger.Warn($"[lnl] Peer {peer.Identifier} from {ip} rejected: pending-connection limit reached.");
            peer.Close();
            return;
        }

        LumoraLogger.Log($"[lnl] Peer connected: {peer.Identifier}");
        peer.DataReceived += (data, length) => OnConnectionDataReceived(peer, data, length);
        LumoraLogger.Debug($"[lnl] Peer {peer.Identifier} added to pending - waiting for JoinRequest");
    }

    private void OnPeerDisconnected(IConnection peer)
    {
        LumoraLogger.Log($"[lnl] Peer disconnected: {peer.Identifier}");

        Session.AssetTransferer?.ConnectionClosed(peer);
        // drops this links delta cursor. a reconnect is a new IConnection with a new cursor
        // so it cant resume a delta run across the gap, it starts from the tagged full batch the join path sends -xlinka
        Session.Sync?.OnConnectionClosed(peer);

        lock (_lock)
        {
            RemovePendingLocked(peer);
            _pendingAuth.Remove(peer); // drop half-finished handshakes so they can't leak -xlinka
            _pendingClaims.Remove(peer);
            _lastClaimAt.Remove(peer);
            _logins.Remove(peer);
            if (_connectionToUser.TryGetValue(peer, out var user))
            {
                _connectionToUser.Remove(peer);
                _userToConnection.Remove(user);
                RemoveUser(user);
            }
        }
    }

    // caller holds _lock
    private bool RemovePendingLocked(IConnection connection)
    {
        if (!_pendingConnections.Remove(connection))
            return false;

        var ip = GetIpKey(connection);
        if (_pendingByIp.TryGetValue(ip, out var n))
        {
            if (n <= 1) _pendingByIp.Remove(ip);
            else _pendingByIp[ip] = n - 1;
        }
        return true;
    }

    private static readonly TimeSpan PendingAuthTtl = TimeSpan.FromSeconds(20);

    // caller holds _lock and rejects and closes the returned connections AFTER releasing it
    // unsigned challenges count against MaxPendingConnections, without this one source can park every slot -xlinka
    private List<IConnection>? ReclaimStalePendingAuthLocked()
    {
        var cutoff = DateTime.UtcNow - PendingAuthTtl;
        List<IConnection>? stale = null;
        foreach (var kvp in _pendingAuth)
        {
            if (kvp.Value.CreatedAt < cutoff)
                (stale ??= new List<IConnection>()).Add(kvp.Key);
        }
        if (stale != null)
        {
            foreach (var c in stale)
                _pendingAuth.Remove(c);
        }
        return stale;
    }

    private void RejectStalePendingAuth(List<IConnection>? stale)
    {
        if (stale == null)
            return;
        foreach (var c in stale)
        {
            LumoraLogger.Warn($"[lnl] PendingAuth: dropping {c.Identifier} - never answered the join challenge in time");
            SendJoinReject(c, "Join challenge timed out");
        }
    }

    // relayed peers all share the nodes address so count them by their own endpoint
    private static string GetIpKey(IConnection connection)
        => (connection?.ViaRelay == true ? connection.Identifier : connection?.IP?.ToString())
           ?? connection?.Identifier ?? "<unknown>";

    public void HandleJoinRequest(IConnection connection, LegacyJoinRequestData requestData)
    {
        bool isPending;
        lock (_lock)
        {
            isPending = RemovePendingLocked(connection);
        }

        if (!isPending)
        {
            LumoraLogger.Warn($"[lnl] HandleJoinRequest: Connection {connection.Identifier} was not pending");
            SendJoinReject(connection, "Duplicate or stale join request");
            return;
        }

        LumoraLogger.Debug($"[lnl] HandleJoinRequest: Received from {connection.Identifier} - UserName='{requestData.UserName}'");
        var rejectReason = ValidateJoinRequest(connection, requestData);
        if (rejectReason != null)
        {
            LumoraLogger.Warn($"[lnl] HandleJoinRequest: Rejected {connection.Identifier} - {rejectReason}");
            SendJoinReject(connection, rejectReason);
            return;
        }

        // request valid, id matches key, not banned, room left. no grant yet, joiner signs a fresh nonce to prove the
        // key
        // User only minted after it verifies, otherwise an id could just be claimed -xlinka
        var nonce = RandomNumberGenerator.GetBytes(32);
        lock (_lock)
        {
            _pendingAuth[connection] = new PendingJoin { Request = requestData, Nonce = nonce };
        }
        SendJoinChallenge(connection, nonce, requestData.HostVerificationToken);
    }

    private string? ValidateJoinRequest(IConnection connection, LegacyJoinRequestData requestData)
    {
        if (connection == null || !connection.IsOpen)
            return "Connection is not open";

        if (World == null || World.IsDisposed || World.IsDestroyed)
            return "World is not available";

        if (!World.IsAuthority)
            return "Only the authority can approve joins";

        if (!(World.Configuration?.AllowJoin.Value ?? true))
            return "This world is not accepting joins";

        var maxUsers = GetEffectiveMaxUsers();
        // a server's own user takes no place, max users is the people who can join it - xlinka
        int present = Engine.IsDedicatedServer ? System.Math.Max(0, World.UserCount - 1) : World.UserCount;
        if (present >= maxUsers)
            return $"Session is full ({present}/{maxUsers})";

        if (!World.RefIDAllocator.CanAllocateMoreUsers)
            return "Session has no remaining user allocation slots";

        if (!string.IsNullOrWhiteSpace(requestData.UserName) && requestData.UserName.Length > 32)
            return "Username is too long";

        if (!string.IsNullOrWhiteSpace(requestData.MachineID) && requestData.MachineID.Length > 128)
            return "Machine identifier is too long";

        // MachineID has to be the self-certifying hash of the sent public key. owning the private key gets proven a
        // step
        // later by the signed challenge
        // this bins forged ids up front so the ban check below keys on something that cant be faked -xlinka
        if (requestData.MachinePublicKey == null || requestData.MachinePublicKey.Length == 0)
            return "Missing machine public key";
        if (!Lumora.Core.Security.MachineIdentity.IsMachineIdForKey(requestData.MachineID, requestData.MachinePublicKey))
            return "Machine identity does not match its key";

        // before any User exists, any later and a banned user is already half-joined and synced
        // only as strong as its keys, MachineID is client-supplied and account UserID is unverified here -xlinka
        if (Lumora.Core.Security.BanManager.IsHeldOut(World, requestData.UserID, requestData.MachineID))
            return SessionModeration.KickedRefusal;
        if (Lumora.Core.Security.BanManager.IsBanned(requestData.UserID, requestData.MachineID, World))
            return SessionModeration.BannedRefusal;

        if (!string.IsNullOrWhiteSpace(requestData.UserID))
        {
            lock (_lock)
            {
                if (_connectionToUser.Values.Any(u => u.UserID?.Value == requestData.UserID))
                    return "User is already connected";
            }
        }

        return null;
    }

    private int GetEffectiveMaxUsers()
    {
        var metadataMax = Session?.Metadata?.MaxUsers ?? 0;
        var configMax = World?.Configuration?.MaxUsers.Value ?? 0;
        var allocatorMax = World?.RefIDAllocator?.MaxUserCount ?? 1;
        var requestedMax = metadataMax > 0 ? metadataMax : configMax;
        return global::System.Math.Clamp(requestedMax > 0 ? requestedMax : allocatorMax, 1, allocatorMax);
    }

    private void SendJoinReject(IConnection connection, string reason)
    {
        if (connection == null)
            return;

        var rejectData = new LegacyJoinRejectData
        {
            Reason = string.IsNullOrWhiteSpace(reason) ? "Join rejected" : reason
        };

        var controlMessage = new ControlMessage(ControlMessage.Message.JoinReject)
        {
            Payload = rejectData.Encode()
        };

        var encoded = controlMessage.Encode();
        connection.Send(encoded, encoded.Length, reliable: true, background: false);

        // let the reject message flush before teardown. detached, faults logged, Close() can bloody throw on a
        // disposed peer -xlinka
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(250);
                connection.Close();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"[lnl] SendJoinReject: deferred close failed: {ex.Message}");
            }
        });
    }

    private void SendJoinGrant(IConnection connection, AccountCard? account, string machineId, bool forceSilenced = false, string? joinRole = null)
    {
        var userName = account?.Username ?? AccountCard.GuestName(machineId);
        if (!World.IsAuthority)
        {
            LumoraLogger.Error("[lnl] Only authority can send JoinGrant");
            return;
        }

        // a byte follows its holder for the session, a rejoin gets its own back and never another holders -xlinka
        var holder = RefIDAllocator.HolderKey(account?.AccountId, machineId);
        RefIDRange granted;
        try
        {
            granted = World.RefIDAllocator.AllocateUserIDRange(null, holder);
        }
        catch (InvalidOperationException ex)
        {
            LumoraLogger.Warn($"[lnl] SendJoinGrant: no user byte left for '{userName}' - rejecting ({ex.Message})");
            SendJoinReject(connection, OutOfRoomRefusal);
            return;
        }
        var (allocStart, allocEnd) = granted;

        // purge this byte before building the user, a missed disconnect or fast rejoin leaves shit behind that
        // collides
        // during user init and rejects the join -xlinka
        World.ReferenceController?.PurgeUserByte(allocStart.GetUserByte());
        World.ReferenceController?.SetScriptFence(allocStart.GetUserByte(), RefIDConstants.ScriptRangeStart(allocStart.GetPosition()));

        RefID userRefID = allocStart;
        ulong userID = (ulong)userRefID;

        var grantData = new LegacyJoinGrantData
        {
            AssignedUserID = userID,
            AllocationIDStart = (ulong)allocStart,
            AllocationIDEnd = (ulong)allocEnd,
            MaxUsers = GetEffectiveMaxUsers(),
            WorldTime = World.TotalTime,
            StateVersion = World.StateVersion
        };

        var controlMessage = new ControlMessage(ControlMessage.Message.JoinGrant)
        {
            Payload = grantData.Encode()
        };

        byte[] encoded = controlMessage.Encode();
        connection.Send(encoded, encoded.Length, reliable: true, background: false);

        LumoraLogger.Debug($"[lnl] Sent JoinGrant to {connection.Identifier} - UserID: {userID}, UserName: '{userName}'");

        // init throws, like a RefID collision, tear down the half-built user so the byte recycles clean then rethrow
        // otherwise the bytes objects stay registered and the next attempt collides -xlinka
        var user = new User();
        user.UserID.Value = userID.ToString();
        user.MachineID.Value = machineId ?? "";
        // name, colour, supporter and staff marks, group card all from the proven account or the proven machine key
        // for a guest
        // joiner claims are never read -xlinka
        user.ApplyAccount(account, machineId);
        user.IsSilenced.Value = forceSilenced; // platform mute/spectator ban forces silence on entry -xlinka
        user.AllocationIDStart.Value = (ulong)allocStart;
        user.AllocationIDEnd.Value = (ulong)allocEnd;
        user.AllocationID.Value = userRefID.GetUserByte();
        // a second byte this holder had earlier in the session stays theirs too as the item byte
        byte spare = World.RefIDAllocator.TakeSpareOf(holder);
        if (spare != 0)
        {
            World.ReferenceController?.PurgeUserByte(spare);
            user.ItemAllocationID.Value = spare;
        }
        user.IsPresent.Value = true;
        user.PresentInWorld.Value = true;

        lock (_lock)
        {
            // gone while the grant waited, its disconnect found no user so a user made here would stick around for good
            if (!connection.IsOpen)
            {
                LumoraLogger.Log($"[lnl] SendJoinGrant: {connection.Identifier} left before its grant - not adding '{userName}'");
                World.RefIDAllocator?.ReleaseUserAllocation(userRefID.GetUserByte());
                if (spare != 0)
                    World.RefIDAllocator?.ReleaseUserAllocation(spare);
                return;
            }
            _connectionToUser[connection] = user;
            _userToConnection[user] = connection;
        }
        LumoraLogger.Debug($"[lnl] SendJoinGrant: Added connection-user mapping for '{userName}'");

        try
        {
            World.AddUserToCollection(user, userRefID, isNewlyCreated: true);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] SendJoinGrant: failed to initialize user '{userName}' on byte {userRefID.GetUserByte()} - cleaning up and rejecting ({ex.Message})");
            lock (_lock)
            {
                _connectionToUser.Remove(connection);
                _userToConnection.Remove(user);
            }
            try { World.RemoveUser(user); } catch { /* best-effort teardown */ }
            // purge + release directly too, the user might never have reached the lists RemoveUser cleans. both
            // idempotent -xlinka
            World.ReferenceController?.PurgeUserByte(userRefID.GetUserByte());
            World.RefIDAllocator?.ReleaseUserAllocation(userRefID.GetUserByte());
            if (spare != 0)
                World.RefIDAllocator?.ReleaseUserAllocation(spare);
            throw;
        }
        LumoraLogger.Log($"[lnl] SendJoinGrant: User '{userName}' added to world");
        if (joinRole != null)
            Lumora.Core.Scripting.ScriptJoinChecks.GiveRole(World, user, joinRole);

        if (Session.Sync != null)
        {
            LumoraLogger.Debug($"[lnl] SendJoinGrant: Calling QueueUserForInitialization for '{userName}'");
            Session.Sync.QueueUserForInitialization(user);
        }
        else
        {
            LumoraLogger.Error("[lnl] SendJoinGrant: Session.Sync is NULL - cannot queue user for initialization!");
        }
    }

    private void SendJoinChallenge(IConnection connection, byte[] nonce, byte[] hostVerificationToken)
    {
        var hostIdentity = Lumora.Core.Security.MachineIdentity.Local;
        var binding = connection.LinkBinding;

        // prove WE are the host, sign the joiners token over this links binding with our machine key and our account
        // key when signed in. a relay reading the link has a different binding on each leg so it cant pass ours on -xlinka
        byte[] hostSignature = Array.Empty<byte>();
        byte[] accountSignature = Array.Empty<byte>();
        string accountUserId = "", accountSessionId = "";
        if (hostVerificationToken != null && hostVerificationToken.Length > 0)
        {
            try
            {
                hostSignature = hostIdentity.SignChallenge(
                    Lumora.Core.Security.MachineIdentity.BuildJoinPayload(hostVerificationToken, JoinContextHost, binding));
            }
            catch (Exception ex) { LumoraLogger.Warn($"[lnl] SendJoinChallenge: host self-sign failed ({ex.Message})"); }

            var cdn = Engine.Current?.CDNClient;
            if (cdn != null && cdn.HasAccountIdentity)
            {
                try
                {
                    accountSignature = cdn.SignWithAccountKey(
                        Lumora.Core.Security.MachineIdentity.BuildJoinPayload(hostVerificationToken, JoinContextHostAccount, binding)) ?? Array.Empty<byte>();
                    if (accountSignature.Length > 0)
                    {
                        accountUserId = cdn.JoinIdentityId ?? "";
                        accountSessionId = cdn.AccountSessionId ?? "";
                    }
                }
                catch (Exception ex) { LumoraLogger.Warn($"[lnl] SendJoinChallenge: host account sign failed ({ex.Message})"); }
            }
        }

        var challenge = new LegacyJoinChallengeData
        {
            Nonce = nonce,
            HostMachineId = hostIdentity.MachineId,
            HostMachinePublicKey = hostIdentity.PublicKey,
            HostMachineSignature = hostSignature,
            HostBuild = BuildIdentity.Hash,
            HostModified = BuildIdentity.IsModified,
            HostAccountUserId = accountUserId,
            HostAccountSessionId = accountSessionId,
            HostAccountSignature = accountSignature
        };
        var controlMessage = new ControlMessage(ControlMessage.Message.JoinChallenge)
        {
            Payload = challenge.Encode()
        };

        byte[] encoded = controlMessage.Encode();
        connection.Send(encoded, encoded.Length, reliable: true, background: false);
        LumoraLogger.Debug($"[lnl] Sent JoinChallenge to {connection.Identifier}");
    }

    public void HandleJoinChallenge(IConnection connection, LegacyJoinChallengeData challenge)
    {
        if (challenge.Nonce == null || challenge.Nonce.Length == 0)
        {
            LumoraLogger.Warn("[lnl] HandleJoinChallenge: empty nonce, ignoring");
            return;
        }

        var link = connection ?? HostConnection;
        var token = _hostVerificationToken;
        _hostVerificationToken = null; // one-shot, done with this join's host challenge -xlinka

        // other game files on either side, stop here and report which. ahead of the host check so an older build
        // signing the old way still hears which side differs, a refusal either way
        // older host sends no build and gets a reply, its own check rejects this joiner -xlinka
        if (!string.IsNullOrEmpty(challenge.HostBuild) && !BuildIdentity.Matches(challenge.HostBuild))
        {
            string refusal = BuildIdentity.IsModified ? BuildRefusals.Modified
                : challenge.HostModified ? BuildRefusals.HostModified
                : BuildRefusals.OtherVersion;
            LumoraLogger.Warn($"[lnl] HandleJoinChallenge: the host runs build {BuildIdentity.Short(challenge.HostBuild)}{(challenge.HostModified ? " (modified)" : string.Empty)}, "
                + $"this game {BuildIdentity.Short(BuildIdentity.Hash)}{(BuildIdentity.IsModified ? " (modified: " + GameIntegrity.Describe() + ")" : string.Empty)} - not joining");
            World?.InitializationFailed(refusal);
            link?.Close();
            return;
        }

        // verify the HOST first, its MachineId has to hash to the key it sent and it has to have signed our token
        // over this links binding. something reading the link in the middle has a different binding on our leg so the
        // real hosts signature fails here, and its own key cant stand in for a host the directory listed -xlinka
        var binding = link?.LinkBinding;
        bool hostOk =
            token != null && token.Length > 0
            && Lumora.Core.Security.MachineIdentity.IsMachineIdForKey(challenge.HostMachineId, challenge.HostMachinePublicKey)
            && Lumora.Core.Security.MachineIdentity.VerifyRsaSignature(
                challenge.HostMachinePublicKey,
                Lumora.Core.Security.MachineIdentity.BuildJoinPayload(token, JoinContextHost, binding),
                challenge.HostMachineSignature);

        if (!hostOk)
        {
            LumoraLogger.Error("[lnl] HandleJoinChallenge: host identity verification FAILED - aborting join");
            RefuseHost(link);
            return;
        }

        var listed = Lumora.Nexus.Cloud.ListedSessionHosts.HostOf(Session?.SessionId);
        string offered = challenge.HostAccountUserId ?? "";
        // a server never joins on its machine alone: the service has to vouch for its key right now, on a LAN or a typed
        // address too. that read is refused once its owner may no longer host - xlinka
        bool server = JoinProof.IsServerIdentity(offered) || JoinProof.IsServerIdentity(listed);
        if (listed != null && !string.Equals(listed, offered, StringComparison.Ordinal))
        {
            LumoraLogger.Error($"[lnl] HandleJoinChallenge: the directory lists {listed} as host but the link offered '{offered}' - aborting join");
            RefuseHost(link, server);
            return;
        }
        if (offered.Length == 0)
        {
            SendJoinAuthenticate(link!, challenge.Nonce, binding);
            return;
        }
        _ = CheckHostAccountAsync(link!, challenge, token!, binding, required: listed != null || server, server);
    }

    // account the host named has to have signed our token too. a listed host has to prove it, an unlisted one that
    // cant be looked up right now joins on its machine proof alone, a signature that fails is a refusal either way
    private async Task CheckHostAccountAsync(IConnection link, LegacyJoinChallengeData challenge, byte[] token, byte[]? binding, bool required,
        bool server = false)
    {
        try
        {
            var cdn = Engine.Current?.CDNClient;
            byte[]? key = null;
            string? refusal = null;
            if (cdn != null && challenge.HostAccountUserId.Length <= 128 && (challenge.HostAccountSessionId?.Length ?? 0) is > 0 and <= 128)
            {
                // a LAN with no way out shouldnt hold the join for the whole api timeout when the proof is optional
                var lookup = cdn.GetSessionPublicKeyAsync(challenge.HostAccountUserId, challenge.HostAccountSessionId!);
                if (await Task.WhenAny(lookup, Task.Delay(required ? HostKeyWaitListed : HostKeyWait)).ConfigureAwait(false) == lookup)
                    (key, refusal) = await lookup.ConfigureAwait(false);
            }
            if (key == null)
            {
                if (required)
                {
                    LumoraLogger.Error($"[lnl] HandleJoinChallenge: no published key for the {(server ? "server" : "listed host")} {challenge.HostAccountUserId}{(refusal != null ? " (" + refusal + ")" : string.Empty)} - aborting join");
                    RefuseHost(link, server);
                    return;
                }
                LumoraLogger.Warn($"[lnl] HandleJoinChallenge: host account {challenge.HostAccountUserId} could not be looked up, joining on its machine proof");
                SendJoinAuthenticate(link, challenge.Nonce, binding);
                return;
            }
            if (!Lumora.Core.Security.MachineIdentity.VerifyRsaSignature(key,
                    Lumora.Core.Security.MachineIdentity.BuildJoinPayload(token, JoinContextHostAccount, binding), challenge.HostAccountSignature))
            {
                LumoraLogger.Error($"[lnl] HandleJoinChallenge: host account {challenge.HostAccountUserId} did not sign this link - aborting join");
                RefuseHost(link, server);
                return;
            }
            SendJoinAuthenticate(link, challenge.Nonce, binding);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] HandleJoinChallenge: checking the host account threw ({ex.GetBaseException().Message}) - aborting join");
            RefuseHost(link, server);
        }
    }

    private static readonly TimeSpan HostKeyWait = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan HostKeyWaitListed = TimeSpan.FromSeconds(15);

    private void RefuseHost(IConnection? link, bool server = false)
    {
        World?.InitializationFailed(server ? JoinProof.ServerUnproven : JoinProof.HostUnproven);
        link?.Close();
    }

    private void SendJoinAuthenticate(IConnection target, byte[] nonce, byte[]? binding)
    {
        byte[] signature;
        try
        {
            signature = Lumora.Core.Security.MachineIdentity.Local.SignChallenge(
                Lumora.Core.Security.MachineIdentity.BuildJoinPayload(nonce, JoinContextUserMachine, binding));
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] HandleJoinChallenge: failed to sign challenge ({ex.Message})");
            return;
        }

        // signed in, also sign the nonce under the account context with the account key, host checks it against our
        // cloud-published key
        // best-effort, guests skip -xlinka
        byte[] accountSignature = Array.Empty<byte>();
        var cdn = Engine.Current?.CDNClient;
        if (cdn != null && cdn.HasAccountIdentity)
        {
            try
            {
                accountSignature = cdn.SignWithAccountKey(
                    Lumora.Core.Security.MachineIdentity.BuildJoinPayload(nonce, JoinContextUserAccount, binding)) ?? Array.Empty<byte>();
            }
            catch (Exception ex) { LumoraLogger.Warn($"[lnl] HandleJoinChallenge: account sign failed ({ex.Message})"); }
        }

        // build identity hashed with the hosts nonce so the host can confirm the same build, files included, before
        // granting -xlinka
        byte[] compatHash;
        try
        {
            compatHash = Lumora.Core.Networking.Sync.ProtocolCompatibility.ComputeChallengeResponse(nonce);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[lnl] HandleJoinChallenge: failed to compute compatibility hash ({ex.Message})");
            compatHash = Array.Empty<byte>();
        }

        var auth = new LegacyJoinAuthenticateData
        {
            Signature = signature,
            AccountSignature = accountSignature,
            CompatHash = compatHash,
            Modified = BuildIdentity.IsModified
        };
        var controlMessage = new ControlMessage(ControlMessage.Message.JoinAuthenticate)
        {
            Payload = auth.Encode()
        };

        byte[] encoded = controlMessage.Encode();
        target.Send(encoded, encoded.Length, reliable: true, background: false);
        LumoraLogger.Debug("[lnl] Sent JoinAuthenticate to host");
    }

    public async Task HandleJoinAuthenticate(IConnection connection, LegacyJoinAuthenticateData auth)
    {
        if (connection == null || !World.IsAuthority)
            return;

        PendingJoin? pending = null;
        lock (_lock)
        {
            _pendingAuth.TryGetValue(connection, out pending);
            if (pending != null)
                _pendingAuth.Remove(connection);
        }

        if (pending == null)
        {
            LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: no pending auth for {connection.Identifier} - ignoring");
            SendJoinReject(connection, "No pending authentication");
            return;
        }

        try
        {
            // build first so an older joiner signing the old way hears which side differs, a refusal either way
            if (!Lumora.Core.Networking.Sync.ProtocolCompatibility.Verify(pending.Nonce, auth.CompatHash))
            {
                string refusal = auth.Modified ? BuildRefusals.Modified
                    : BuildIdentity.IsModified ? BuildRefusals.HostModified
                    : BuildRefusals.OtherVersion;
                LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: build mismatch for {connection.Identifier}"
                    + $"{(auth.Modified ? " (joiner says its files are modified)" : string.Empty)}{(BuildIdentity.IsModified ? " (this host is modified)" : string.Empty)} - rejecting");
                SendJoinReject(connection, refusal);
                return;
            }

            // machine key always required, proves ownership of the claimed MachineID, signed over this links binding
            // so a signature made for a relay that reads the traffic doesnt count here
            var binding = connection.LinkBinding;
            if (!Lumora.Core.Security.MachineIdentity.VerifyChallenge(
                    pending.Request.MachineID, pending.Request.MachinePublicKey,
                    Lumora.Core.Security.MachineIdentity.BuildJoinPayload(pending.Nonce, JoinContextUserMachine, binding),
                    auth.Signature))
            {
                LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: machine signature FAILED for {connection.Identifier} - rejecting");
                SendJoinReject(connection, "Machine authentication failed");
                return;
            }

            // only runs on a CLAIMED account. fail closed, no key, bad signature, platform ban or backend down all reject -xlinka
            var claimedAccount = pending.Request.AccountUserId;
            if (!string.IsNullOrEmpty(claimedAccount))
            {
                string? refusal = null;
                var verified = await VerifyAccountAsync(
                    claimedAccount, pending.Request.AccountSessionId, pending.Nonce, auth.AccountSignature, JoinContextUserAccount, binding,
                    said => refusal = said);

                if (verified == null)
                {
                    LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: account verification FAILED for {connection.Identifier} (claimed '{claimedAccount}') - rejecting{(refusal != null ? ", the account service held it back (" + refusal + ")" : string.Empty)}");
                    SendJoinReject(connection, refusal ?? EmailJoinGate.Unverifiable);
                    return;
                }

                var (verifiedCard, forceSilenced, verifiedDevices) = verified.Value;
                var verifiedAccountId = verifiedCard.AccountId;

                // threadpool continuation after the HTTP await so the grant, which creates + registers the User, goes
                // back to the worlds sync thread -xlinka
                var world = World;
                if (world == null)
                {
                    SendJoinReject(connection, "World no longer available");
                    return;
                }
                var conn = connection;
                var req = pending.Request;

                // account-scoped bans, ValidateJoinRequest only had the client-supplied machine id -xlinka
                // the pseudonyms catch this host's own ban of the machine under a fresh account
                if (Lumora.Core.Security.BanManager.IsBanned(verifiedAccountId, req.MachineID, world, verifiedDevices))
                {
                    bool held = Lumora.Core.Security.BanManager.IsHeldOut(world, verifiedAccountId, req.MachineID);
                    LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (account '{verifiedAccountId}') is {(held ? "held out after a kick" : "banned from this world")} - rejecting");
                    SendJoinReject(connection, held ? SessionModeration.KickedRefusal : SessionModeration.BannedRefusal);
                    return;
                }

                // group check on the VERIFIED id only. ValidateJoinRequest runs before any proof so a check there
                // keys on a name the joiner typed -xlinka
                var groupRefusal = CheckGroupDoor(verifiedAccountId);
                if (groupRefusal != null)
                {
                    LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (account '{verifiedAccountId}') refused by the group door - {groupRefusal}");
                    SendJoinReject(connection, groupRefusal);
                    return;
                }
                var friendsRefusal = CheckFriendsDoor(verifiedAccountId);
                if (friendsRefusal != null)
                {
                    LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (account '{verifiedAccountId}') refused by the friends door - {friendsRefusal}");
                    SendJoinReject(connection, friendsRefusal);
                    return;
                }
                var privateRefusal = CheckPrivateDoor(verifiedAccountId);
                if (privateRefusal != null)
                {
                    LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (account '{verifiedAccountId}') refused by the private door");
                    SendJoinReject(connection, privateRefusal);
                    return;
                }

                // last, the worlds own join checks if the host turned any on for this session -xlinka
                var verdict = await Lumora.Core.Scripting.ScriptJoinChecks.AskAsync(world, verifiedAccountId, verifiedCard.Username,
                    req.MachineID, Engine.Current?.Social?.IsFriend(verifiedAccountId) == true, forceSilenced);
                if (verdict.Refused)
                {
                    LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (account '{verifiedAccountId}') turned away by a join check - {verdict.Reason}");
                    SendJoinReject(connection, verdict.Reason ?? "Join rejected");
                    return;
                }

                LumoraLogger.Log($"[lnl] HandleJoinAuthenticate: {connection.Identifier} authenticated (account='{verifiedAccountId}', silenced={forceSilenced}) - granting");
                RememberLogin(conn, verifiedAccountId, req.AccountSessionId);
                world.RunSynchronously(() =>
                {
                    SendJoinGrant(conn, verifiedCard, req.MachineID, forceSilenced, verdict.Role);
                    RememberDevicesAfterGrant(conn, verifiedDevices);
                });
                return;
            }

            // no account, local network only. checked here on the address the guest really came from, whatever its
            // own game said up front
            var guestRefusal = (GuestDoor.IsLocalConnection(connection) ? null : GuestDoor.Refusal)
                ?? CheckGroupDoor(string.Empty) ?? CheckFriendsDoor(string.Empty) ?? CheckPrivateDoor(string.Empty)
                ?? (IsMature ? AgeJoinGate.GuestRefusal : null);
            if (guestRefusal != null)
            {
                LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (guest) refused at the door - {guestRefusal}");
                SendJoinReject(connection, guestRefusal);
                return;
            }

            // world join checks run for guests too. those wait so the grant goes back to the world thread like the account path
            var guestWorld = World;
            var guestMachine = pending.Request.MachineID;
            var guestVerdict = await Lumora.Core.Scripting.ScriptJoinChecks.AskAsync(guestWorld, string.Empty,
                AccountCard.GuestName(guestMachine), guestMachine, false, false);
            if (guestVerdict.Refused)
            {
                LumoraLogger.Warn($"[lnl] HandleJoinAuthenticate: {connection.Identifier} (guest) turned away by a join check - {guestVerdict.Reason}");
                SendJoinReject(connection, guestVerdict.Reason ?? "Join rejected");
                return;
            }

            LumoraLogger.Log($"[lnl] HandleJoinAuthenticate: {connection.Identifier} authenticated (guest) - granting");
            var guestConnection = connection;
            guestWorld.RunSynchronously(() => SendJoinGrant(guestConnection, null, guestMachine, joinRole: guestVerdict.Role));
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[lnl] HandleJoinAuthenticate: unexpected error for {connection.Identifier} ({ex.GetBaseException().Message}) - rejecting");
            SendJoinReject(connection, "Authentication error");
        }
    }

    // THE GROUP DOOR
    // reads only host-held facts like HostGroupId and roster, nothing the joiner sent. null = pass, else the refusal
    // text
    // ban beats every tier, membership only on members-only. empty roster refuses, thats why its held empty -xlinka
    private string? CheckGroupDoor(string verifiedAccountId)
    {
        var world = World;
        var config = world?.Configuration;
        string groupId = config?.HostGroupId.Value ?? string.Empty;
        if (world == null || config == null || string.IsNullOrEmpty(groupId))
            return null;

        var permissions = world.DataModelPermissions;
        bool haveAccount = !string.IsNullOrEmpty(verifiedAccountId);

        if (permissions != null && haveAccount && permissions.IsGroupBanned(verifiedAccountId))
            return "You are banned from this group's worlds";

        if (config.AccessLevel.Value != Lumora.Core.World.WorldAccessLevel.GroupMembers)
            return null;

        if (permissions != null && haveAccount && permissions.IsGroupMember(verifiedAccountId))
            return null;
        // on the hosts invite book, only the host writes it, see SessionInvites
        if (haveAccount && SessionInvites.Admits(world, verifiedAccountId))
            return null;

        GroupSessionTags.TryRead(world.Session?.Metadata?.Tags, out _, out var shortTag);
        return $"This world is for members of {(shortTag.Length > 0 ? shortTag : groupId)}";
    }

    // THE FRIENDS DOOR
    // Friends+ takes friends only until friends of friends exist. missing lists or a signed-out host admit none
    // invite book line overrides the lists while it lasts -xlinka
    private string? CheckFriendsDoor(string verifiedAccountId)
    {
        var config = World?.Configuration;
        if (config == null)
            return null;
        // a server's lists are its owner's, read with its host key. the owner counts as the host - xlinka
        var server = HostContacts.Server;
        var social = server == null ? Engine.Current?.Social : null;
        bool haveAccount = !string.IsNullOrEmpty(verifiedAccountId);

        // same wording as any closed door so a refusal never gives away a block
        if (haveAccount && (server != null ? server.IsBlocked(verifiedAccountId) : social != null && social.IsBlocked(verifiedAccountId)))
            return "You can't join this world";

        var level = config.AccessLevel.Value;
        if (level != Lumora.Core.World.WorldAccessLevel.Contacts && level != Lumora.Core.World.WorldAccessLevel.ContactsPlus)
            return null;
        if (!haveAccount)
            return "This world is for the host's friends. Sign in to join";
        if (SessionInvites.Admits(World, verifiedAccountId))
            return null;
        if (server != null)
        {
            if (HostContacts.IsServerOwner(verifiedAccountId))
                return null;
            if (!server.IsReady)
                return HostContacts.NotLoaded;
            if (server.IsFriend(verifiedAccountId))
                return null;
            server.RefusedUnknown(verifiedAccountId);
            return "This world is for the host's friends";
        }
        if (social == null || !social.IsReady)
            return "The host's friends list hasn't loaded yet. Try again in a moment";
        if (verifiedAccountId == social.SelfId || social.IsFriend(verifiedAccountId))
            return null;
        return "This world is for the host's friends";
    }

    // mature world, no age flag read here. account service withholds the key of an account without one
    // and VerifyAccountAsync refuses. a guest has no account to check
    private bool IsMature => World?.Session?.Metadata?.Mature == true;

    public const string PrivateRefusal = "This world is private. Ask the host for an invite.";
    public const string OutOfRoomRefusal = "This session has no room left for someone new. The host can start it again.";
    public const string LocalRefusal = "This is the host's local world. Nobody else can join it.";

    // THE PRIVATE DOOR
    // takes the hosts own account, co-hosts with Admin pinned to account in config, live invite-book lines. no guests
    // an address alone isnt enough. all facts are host-side, own user, config, book. LAN stays open to the network -xlinka
    private string? CheckPrivateDoor(string verifiedAccountId)
    {
        var world = World;
        var config = world?.Configuration;
        bool home = Lumora.Core.Management.WorldManager.IsLocalHome(world);
        if (world == null || config == null || (!home && config.AccessLevel.Value != Lumora.Core.World.WorldAccessLevel.Private))
            return null;
        if (string.IsNullOrEmpty(verifiedAccountId))
            return home ? LocalRefusal : PrivateRefusal;
        string host = world.LocalUser?.AccountId?.Value ?? string.Empty;
        if (verifiedAccountId == host || verifiedAccountId == Engine.Current?.Social?.SelfId || HostContacts.IsServerOwner(verifiedAccountId))
            return null;
        if (home)
            return LocalRefusal;
        // found never made, this runs off the worlds thread and asking World.PermissionConfig would attach one
        var permissions = world.RootSlot?.GetComponent<WorldPermissionConfig>();
        if (permissions?.FindAssignment(null, verifiedAccountId) is { } assigned && permissions.IsCoHostRole(assigned.Role.Value))
            return null;
        return SessionInvites.Admits(world, verifiedAccountId) ? null : PrivateRefusal;
    }

    private async Task<(AccountCard card, bool forceSilenced, IReadOnlyList<string> devices)?> VerifyAccountAsync(string accountUserId, string accountSessionId, byte[] nonce, byte[] accountSignature, string context,
        byte[]? linkBinding, Action<string>? refused = null)
    {
        var cdn = Engine.Current?.CDNClient;
        if (cdn == null)
        {
            LumoraLogger.Warn("[lnl] VerifyAccount: no CDN client available; cannot verify a claimed account.");
            return null;
        }
        if (string.IsNullOrEmpty(accountSessionId) || accountSignature == null || accountSignature.Length == 0)
            return null;

        // session id lets the account service withhold the key from a session registered under a different build than
        // this login reported. an empty answer gets one more ask, see SessionKeyLookup
        var joiner = await LookUpJoinerKeyAsync(cdn, accountUserId, accountSessionId);
        var (publishedKey, keyRefusal, devices) = (joiner.Key, joiner.Refusal, joiner.Devices);
        if (publishedKey == null)
        {
            // a machine under a ban: an account level one, or a public level one in someone else's session
            if (keyRefusal == DeviceBannedCode || keyRefusal == DevicePublicBannedCode)
            {
                LumoraLogger.Warn($"[lnl] VerifyAccount: the account service says {accountUserId} is on a banned machine ({keyRefusal}).");
                refused?.Invoke(SessionModeration.BannedRefusal);
                return null;
            }
            if (keyRefusal == AccountEmail.NotVerifiedCode)
            {
                LumoraLogger.Warn($"[lnl] VerifyAccount: the account service holds {accountUserId} back until its email is verified.");
                refused?.Invoke(EmailJoinGate.Refusal);
            }
            else if (keyRefusal == BuildRefusals.ServiceCode)
            {
                LumoraLogger.Warn($"[lnl] VerifyAccount: the account service says {accountUserId} reported other game files than this session was listed with.");
                refused?.Invoke(BuildRefusals.Modified);
            }
            else if (keyRefusal == AgeJoinGate.ServiceCode)
            {
                LumoraLogger.Warn($"[lnl] VerifyAccount: the account service holds {accountUserId} back from this mature world.");
                refused?.Invoke(AgeJoinGate.Refusal);
            }
            else
            {
                LumoraLogger.Warn($"[lnl] VerifyAccount: no published key for {accountUserId}/{accountSessionId}.");
            }
            return null;
        }

        if (!Lumora.Core.Security.MachineIdentity.VerifyRsaSignature(
                publishedKey,
                Lumora.Core.Security.MachineIdentity.BuildJoinPayload(nonce, context, linkBinding),
                accountSignature))
        {
            LumoraLogger.Warn($"[lnl] VerifyAccount: account signature did not verify for {accountUserId}.");
            return null;
        }

        // public or account ban blocks the join
        // mute ban force-silences. spectator ban, theres no spectator mode yet so silence + flag the gap -xlinka
        bool forceSilenced = false;
        var userInfo = await LookUpPlatformUserAsync(cdn, accountUserId);

        // fail closed, backend unreachable means ban status unknown so refuse the join -xlinka
        if (!userInfo.Success || userInfo.Data == null)
        {
            LumoraLogger.Warn($"[lnl] VerifyAccount: could not fetch platform status for {accountUserId} (backend unreachable?); failing closed and rejecting.");
            return null;
        }

        var info = userInfo.Data;
        if (info.IsPublicBanned || info.IsAccountBanned)
        {
            LumoraLogger.Warn($"[lnl] VerifyAccount: {accountUserId} is platform-banned; rejecting.");
            return null;
        }
        if (info.IsMuteBanned)
            forceSilenced = true;
        if (info.IsSpectatorBanned)
        {
            forceSilenced = true;
            LumoraLogger.Warn($"[lnl] VerifyAccount: {accountUserId} is spectator-banned, but there's no spectator mode yet, so silencing as a partial measure. -xlinka");
        }

        // card from the service record for the keys id, a reply about any other account gets ignored -xlinka
        var card = AccountCard.From(info);
        if (card == null || !string.Equals(card.AccountId, accountUserId, StringComparison.Ordinal))
        {
            LumoraLogger.Warn($"[lnl] VerifyAccount: the service's record for {accountUserId} carries no usable name; rejecting.");
            return null;
        }

        // a machine muted or made a spectator by a ban at that level gets the same as the account would
        if (joiner.Muted || joiner.Spectator)
            forceSilenced = true;
        return (card, forceSilenced, devices);
    }

    // removal runs inside the world update cos transports raise disconnects on network threads
    // and removal writes the user list, reference registry and leave events
    private void RemoveUser(User user)
    {
        var world = World;
        if (world == null || user == null)
            return;
        world.RunSynchronously(() =>
        {
            world.RemoveUser(user);
            user.Dispose();
        });
    }

    public void DisconnectUser(User user, string reason)
    {
        if (user == null || World == null || !World.IsAuthority || user.IsHost)
            return;

        LumoraLogger.Warn($"[lnl] Disconnecting '{user.UserName.Value}': {reason}");

        IConnection? connection = null;
        lock (_lock)
        {
            if (_userToConnection.TryGetValue(user, out var found))
            {
                connection = found;
                _userToConnection.Remove(user);
                _connectionToUser.Remove(found);
            }
        }

        try { connection?.Close(); }
        catch (Exception ex) { LumoraLogger.Debug($"[lnl] DisconnectUser: closing the connection threw ({ex.Message})"); }

        RemoveUser(user);
    }

    // messages that arrive before the sync manager exists, kept in order till it starts
    // a joiner sends its join request as soon as the link is up and starts its sync manager after, a fast hosts
    // challenge in between gets dropped and the join hangs forever, fucking lovely -xlinka
    private readonly Queue<RawInMessage> _early = new();
    private volatile bool _earlyTaken;
    private const int MaxEarlyMessages = 256;

    private void OnConnectionDataReceived(IConnection connection, byte[] data, int length)
    {
        var raw = new RawInMessage
        {
            Data = data,
            Offset = 0,
            Length = length,
            Sender = connection,
            Arrived = System.Diagnostics.Stopwatch.GetTimestamp(),
            Lent = connection.LendsReceived,
        };

        if (!_earlyTaken)
        {
            lock (_early)
            {
                if (!_earlyTaken)
                {
                    if (_early.Count < MaxEarlyMessages)
                        _early.Enqueue(raw);
                    else
                        raw.Release();
                    return;
                }
            }
        }

        // the decode thread releases what it takes
        if (Session?.Sync is { } sync)
            sync.QueueRawIncoming(raw);
        else
            raw.Release();
    }

    // sync manager calls this on start, replays everything held then passes the rest through as it arrives
    internal void TakeEarlyMessages(SessionSyncManager sync)
    {
        lock (_early)
        {
            while (_early.TryDequeue(out var raw))
                sync.QueueRawIncoming(raw);
            _earlyTaken = true;
        }
    }

    public bool TryGetUser(IConnection connection, out User user)
    {
        lock (_lock)
        {
            if (_connectionToUser.TryGetValue(connection, out var found))
            {
                user = found;
                return true;
            }
            user = default!;
            return false;
        }
    }

    public bool TryGetConnection(User user, out IConnection connection)
    {
        lock (_lock)
        {
            if (_userToConnection.TryGetValue(user, out var found))
            {
                connection = found;
                return true;
            }
            connection = default!;
            return false;
        }
    }

    public int ConnectionCount
    {
        get
        {
            lock (_lock)
            {
                return _connectionToUser.Count;
            }
        }
    }

    public void CopyAllConnections(List<IConnection> into)
    {
        into.Clear();
        lock (_lock)
        {
            foreach (var connection in _connectionToUser.Keys)
                into.Add(connection);
        }
    }

    public List<IConnection> GetAllConnections()
    {
        lock (_lock)
        {
            return _connectionToUser.Keys.ToList();
        }
    }

    public void Broadcast(byte[] data, List<IConnection> targets, bool reliable, bool background = false, bool bulk = false)
        => Broadcast(data, data.Length, targets, reliable, background, bulk);

    // sends the first length bytes. every link copies before it returns, so the caller can reuse the buffer for its next frame
    public void Broadcast(byte[] data, int length, List<IConnection> targets, bool reliable, bool background = false, bool bulk = false, bool media = false)
    {
        // one link refusing a send mustnt cost every target after it the message -xlinka
        foreach (var target in targets)
        {
            try
            {
                if (bulk)
                    target.SendBulk(data, length);
                else if (media)
                    target.SendMedia(data, length);
                else
                    target.Send(data, length, reliable, background);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"[lnl] Broadcast: sending {length} bytes to {target?.Identifier} failed: {ex.Message}");
            }
        }
    }

    // call every frame from the world update loop
    public void Poll()
    {
        List<IConnection>? reclaimed;
        lock (_lock)
        {
            reclaimed = ReclaimStalePendingAuthLocked();
        }
        RejectStalePendingAuth(reclaimed);

        // per-session poll. most transports also get a global poll from NetworkManagerRegistry.UpdateAll() in the
        // engine loop, for listeners/connections made outside the session -xlinka
        foreach (var l in _listeners)
        {
            if (l is LNLListener lnlListener) lnlListener.Poll();
        }
        HostConnection?.Poll();
    }

    public void Dispose()
    {
        // close + unsubscribe EVERY listener, LNL, Steam, all of them. unsubscribe first so a disposed listeners
        // callback
        // cant hit the cleared maps and Steam channel sockets dont fucking leak -xlinka
        foreach (var l in _listeners)
        {
            try
            {
                l.PeerConnected -= OnPeerConnected;
                l.PeerDisconnected -= OnPeerDisconnected;
                l.Close();
                l.Dispose();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"[lnl] Dispose: error closing {l.GetType().Name} - {ex.Message}");
            }
        }
        _listeners.Clear();
        HostConnection?.Close();

        lock (_lock)
        {
            _pendingConnections.Clear();
            _pendingByIp.Clear();
            _connectionToUser.Clear();
            _userToConnection.Clear();
        }
    }
}

