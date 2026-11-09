// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

// enabling mature mode rechecks current non-host users; guests and accounts without a proved session login leave
// proved accounts leave only on the explicit age refusal; service failures and expired keys keep them in - xlinka
public partial class SessionConnectionManager
{
    // login each account proved with, the service reads the age flag by it
    private readonly Dictionary<IConnection, (string Account, string Login)> _logins = new();

    private void RememberLogin(IConnection connection, string accountId, string loginSessionId)
    {
        if (connection == null || string.IsNullOrEmpty(accountId) || string.IsNullOrEmpty(loginSessionId))
            return;
        lock (_lock)
            _logins[connection] = (accountId, loginSessionId);
    }

    private void ForgetLogin(IConnection connection)
    {
        if (connection == null)
            return;
        lock (_lock)
            _logins.Remove(connection);
    }

    // host side
    internal void RecheckAge()
    {
        var world = World;
        if (world == null || !world.IsAuthority)
            return;

        var present = new List<(User User, string Account, string? Login)>();
        lock (_lock)
        {
            foreach (var (connection, user) in _connectionToUser)
            {
                if (user == null || user.IsDestroyed || user.IsHost)
                    continue;
                string account = user.AccountId.Value ?? string.Empty;
                string? login = _logins.TryGetValue(connection, out var proved) && proved.Account == account ? proved.Login : null;
                present.Add((user, account, login));
            }
        }
        if (present.Count == 0)
            return;

        var cdn = Engine.Current?.CDNClient;
        string? sessionId = world.Session?.Metadata?.SessionId;
        foreach (var (user, account, login) in present)
        {
            var held = user;
            if (account.Length == 0)
            {
                world.RunSynchronously(() => SendOutIfStillMature(held, AgeJoinGate.GuestRefusal));
                continue;
            }
            if (cdn == null)
                continue;
            if (string.IsNullOrEmpty(login))
            {
                // never proved a login here so nothing to put through the door, out like the door would do
                world.RunSynchronously(() => SendOutIfStillMature(held, AgeJoinGate.Refusal));
                continue;
            }
            string loginId = login!;
            _ = Task.Run(async () =>
            {
                string? refusal;
                try
                {
                    (_, refusal) = await cdn.GetSessionPublicKeyAsync(account, loginId, sessionId, mature: true).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"[lnl] Age recheck for {account} failed ({ex.GetBaseException().Message}), kept in");
                    return;
                }
                if (refusal == AgeJoinGate.ServiceCode)
                    world.RunSynchronously(() => SendOutIfStillMature(held, AgeJoinGate.Refusal));
            });
        }
    }

    // turned off again while the answer was on its way so they stay
    private void SendOutIfStillMature(User user, string reason)
    {
        if (user == null || user.IsDestroyed || World?.Session?.Metadata?.Mature != true)
            return;
        LumoraLogger.Warn($"[lnl] '{user.UserName.Value}' leaves the session now marked 18+");
        DisconnectUser(user, reason);
    }
}
