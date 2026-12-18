// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

// Signing in requires a fresh host nonce verified against the service-published login key; signing out requires no proof.
// Apply changes only to the connection's own user. - xlinka
public partial class SessionConnectionManager
{
    private const string AccountClaimContext = "lumora-session-account-claim";
    private static readonly TimeSpan AccountClaimLifetime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AccountClaimSpacing = TimeSpan.FromSeconds(2);
    private const int MaxAccountFieldLength = 128;
    private static readonly TimeSpan AccountChangeMargin = TimeSpan.FromMilliseconds(250);

    private sealed class PendingClaim
    {
        public string AccountId = string.Empty;
        public string SessionId = string.Empty;
        public byte[] Nonce = null!;
        public DateTime CreatedAt = DateTime.UtcNow;
    }

    private readonly Dictionary<IConnection, PendingClaim> _pendingClaims = new();
    private readonly Dictionary<IConnection, DateTime> _settling = new();
    private readonly Dictionary<IConnection, DateTime> _lastClaimAt = new();
    private DateTime _accountChangeSent = DateTime.MinValue;
    private int _accountChangeWaiting;

    public void SendAccountChange()
    {
        var world = World;
        var host = HostConnection;
        if (world == null || world.IsAuthority || host == null)
            return;

        // the host drops a claim that lands inside its spacing, so a second save that quick waits the spacing out
        // instead of the room keeping the first look -xlinka
        var wait = _accountChangeSent + AccountClaimSpacing + AccountChangeMargin - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            if (System.Threading.Interlocked.Exchange(ref _accountChangeWaiting, 1) == 0)
            {
                _ = Task.Delay(wait).ContinueWith(_ =>
                {
                    System.Threading.Interlocked.Exchange(ref _accountChangeWaiting, 0);
                    if (!world.IsDestroyed)
                        world.RunSynchronously(SendAccountChange);
                }, TaskScheduler.Default);
            }
            return;
        }
        _accountChangeSent = DateTime.UtcNow;

        var cdn = Engine.Current?.CDNClient;
        bool hasAccount = cdn != null && cdn.HasAccountIdentity;
        SendControl(host, ControlMessage.Message.AccountChange,
            EncodeClaim(hasAccount ? cdn!.AccountUserId! : string.Empty, hasAccount ? cdn!.AccountSessionId! : string.Empty));
        LumoraLogger.Log($"[lnl] Account change sent to host ({(hasAccount ? "signed in" : "signed out")})");
    }

    // host side
    internal void HandleAccountChange(IConnection connection, byte[]? payload)
    {
        if (connection == null || World == null || !World.IsAuthority)
            return;
        if (!TryGetUser(connection, out var user) || user == null || user.IsDestroyed)
            return;
        if (!TryDecodeClaim(payload, out var accountId, out var sessionId))
        {
            LumoraLogger.Warn($"[lnl] Account change from {connection.Identifier}: unreadable, ignored");
            return;
        }

        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (_lastClaimAt.TryGetValue(connection, out var last) && now - last < AccountClaimSpacing)
            {
                LumoraLogger.Warn($"[lnl] Account change from '{user.UserName.Value}' too soon after the last one, ignored");
                return;
            }
            _lastClaimAt[connection] = now;
            _pendingClaims.Remove(connection);
        }

        if (accountId.Length == 0 || sessionId.Length == 0)
        {
            // guests can't be in a mature world and signing out makes you a guest
            if (IsMature)
            {
                DisconnectUser(user, AgeJoinGate.GuestRefusal);
                return;
            }
            // nor anywhere off the local network
            if (!GuestDoor.IsLocalConnection(connection))
            {
                DisconnectUser(user, GuestDoor.Refusal);
                return;
            }
            user.ApplyAccount(null, user.MachineID.Value);
            ForgetLogin(connection);
            if (accountId.Length == 0)
                LumoraLogger.Log($"[lnl] {connection.Identifier} signed out, now '{user.UserName.Value}'");
            return;
        }

        var nonce = RandomNumberGenerator.GetBytes(32);
        lock (_lock)
        {
            _pendingClaims[connection] = new PendingClaim { AccountId = accountId, SessionId = sessionId, Nonce = nonce, CreatedAt = now };
            _settling[connection] = now;
        }
        SendControl(connection, ControlMessage.Message.AccountChallenge, nonce);
    }

    internal bool IsAccountSettling(User user)
    {
        if (user == null)
            return false;
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            foreach (var (connection, since) in _settling)
            {
                if (now - since > AccountClaimLifetime + AccountClaimLifetime)
                    continue;
                if (TryGetUser(connection, out var claimant) && ReferenceEquals(claimant, user))
                    return true;
            }
        }
        return false;
    }

    // peer side, signs the host's nonce with this login's account key
    internal void HandleAccountChallenge(IConnection connection, byte[]? nonce)
    {
        if (World == null || World.IsAuthority || nonce == null || nonce.Length != 32)
            return;
        var cdn = Engine.Current?.CDNClient;
        if (cdn == null || !cdn.HasAccountIdentity)
            return;

        byte[]? signature;
        try
        {
            signature = cdn.SignWithAccountKey(Lumora.Core.Security.MachineIdentity.BuildJoinPayload(nonce, AccountClaimContext,
                (connection ?? HostConnection)?.LinkBinding));
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[lnl] Account challenge: signing failed ({ex.Message})");
            return;
        }
        if (signature == null || signature.Length == 0)
            return;

        var target = connection ?? HostConnection;
        if (target != null)
            SendControl(target, ControlMessage.Message.AccountProof, signature);
    }

    internal async Task HandleAccountProof(IConnection connection, byte[]? signature)
    {
        if (connection == null || World == null || !World.IsAuthority)
            return;

        PendingClaim? claim;
        lock (_lock)
        {
            _pendingClaims.TryGetValue(connection, out claim);
            if (claim != null)
                _pendingClaims.Remove(connection);
        }
        if (claim == null || DateTime.UtcNow - claim.CreatedAt > AccountClaimLifetime)
        {
            lock (_lock)
                _settling.Remove(connection);
            LumoraLogger.Warn($"[lnl] Account proof from {connection.Identifier} with no open claim, ignored");
            return;
        }

        (AccountCard card, bool forceSilenced, IReadOnlyList<string> devices)? verified = null;
        try
        {
            verified = await VerifyAccountAsync(claim.AccountId, claim.SessionId, claim.Nonce,
                signature ?? Array.Empty<byte>(), AccountClaimContext, connection.LinkBinding);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[lnl] Account proof: verification threw ({ex.GetBaseException().Message})");
        }

        var world = World;
        if (world == null || world.IsDestroyed)
            return;

        world.RunSynchronously(() =>
        {
            lock (_lock)
                _settling.Remove(connection);
            if (!TryGetUser(connection, out var user) || user == null || user.IsDestroyed)
                return;

            if (verified == null)
            {
                if (IsMature)
                {
                    DisconnectUser(user, AgeJoinGate.Refusal);
                    return;
                }
                if (!GuestDoor.IsLocalConnection(connection))
                {
                    DisconnectUser(user, GuestDoor.Refusal);
                    return;
                }
                user.ApplyAccount(null, user.MachineID.Value);
                ForgetLogin(connection);
                LumoraLogger.Warn($"[lnl] {connection.Identifier} claimed account '{claim.AccountId}' and could not prove it; shown as '{user.UserName.Value}'");
                return;
            }

            var (card, forceSilenced, devices) = verified.Value;
            if (Lumora.Core.Security.BanManager.IsBanned(card.AccountId, user.MachineID.Value, world, devices))
            {
                DisconnectUser(user, "signed in as an account banned from this world");
                return;
            }
            var refusal = CheckGroupDoor(card.AccountId) ?? CheckFriendsDoor(card.AccountId);
            if (refusal != null)
            {
                DisconnectUser(user, refusal);
                return;
            }

            user.ApplyAccount(card, user.MachineID.Value);
            Lumora.Core.Security.BanManager.RememberDevices(user, devices);
            RememberLogin(connection, card.AccountId, claim.SessionId);
            if (forceSilenced)
                user.IsSilenced.Value = true;
            LumoraLogger.Log($"[lnl] {connection.Identifier} proved account {card.AccountId}, now '{user.UserName.Value}'");
        });
    }

    private void SendControl(IConnection connection, ControlMessage.Message type, byte[] payload)
    {
        var message = new ControlMessage(type) { Payload = payload };
        var encoded = message.Encode();
        connection.Send(encoded, encoded.Length, reliable: true, background: false);
    }

    private static byte[] EncodeClaim(string accountId, string sessionId)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(accountId ?? string.Empty);
            writer.Write(sessionId ?? string.Empty);
        }
        return stream.ToArray();
    }

    private static bool TryDecodeClaim(byte[]? payload, out string accountId, out string sessionId)
    {
        accountId = string.Empty;
        sessionId = string.Empty;
        if (payload == null || payload.Length == 0)
            return false;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(payload));
            accountId = reader.ReadString();
            sessionId = reader.ReadString();
        }
        catch (Exception)
        {
            return false;
        }
        return accountId.Length <= MaxAccountFieldLength && sessionId.Length <= MaxAccountFieldLength;
    }
}
