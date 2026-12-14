// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// share one machine cache for the signed-in account
// world access accepts anyone and _unsafe modes; plain modes require userspace
// the service checks the account while this code checks the calling world - xlinka
public static class CloudVariables
{
    private static LumoraClient? _client;
    private static CloudVariableCache? _cache;

    public static CloudVariableCache? Cache => _cache;

    // this machines account, what a script means when it names no owner. null signed out
    public static string? Account => _cache?.Account;

    public static void Attach(LumoraClient client)
    {
        if (_client != null)
            return;
        _client = client;
        var cache = new CloudVariableCache(client);
        _cache = cache;
        client.Authenticated += _ => Task.Run(KnowAccountAsync);
        client.AccountIdentityChanged += () => Task.Run(KnowAccountAsync);
        client.SignedOut += () => cache.UseAccount(null);
        client.BeforeSignOut = () => cache.FlushAsync(TimeSpan.FromSeconds(3));
        if (client.IsAuthenticated)
            Task.Run(KnowAccountAsync);
    }

    // engine shutdown, whatever was set here and not stored yet goes now
    public static void Flush(TimeSpan timeout)
    {
        var cache = _cache;
        if (cache == null || !cache.HasUnsent)
            return;
        try
        {
            if (!Task.Run(() => cache.FlushAsync(timeout)).Wait(timeout + TimeSpan.FromSeconds(1)))
                LumoraLogger.Warn("CloudVariables: the last values were not all stored in time");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"CloudVariables: last store failed: {ex.Message}");
        }
    }

    public static bool PrivateSpace(World? world) => ComponentExecutionPolicy.IsUserspace(world);

    public static bool CanRead(in CloudVariableView view, bool privateSpace)
        => view.Known && (view.Access.WorldRead || (privateSpace && view.Access.Read));

    public static bool CanWrite(in CloudVariableView view, bool privateSpace)
        => view.Known && (view.Access.WorldWrite || (privateSpace && view.Access.Write));

    private static async Task KnowAccountAsync()
    {
        var client = _client;
        var cache = _cache;
        if (client == null || cache == null)
            return;
        if (!client.IsAuthenticated)
        {
            cache.UseAccount(null);
            return;
        }
        string? id = client.AccountUserId;
        if (string.IsNullOrEmpty(id))
        {
            var resolved = await client.ResolveAccountUserId().ConfigureAwait(false);
            id = resolved.Success ? resolved.Data : null;
        }
        if (!string.IsNullOrEmpty(id) && client.IsAuthenticated)
            cache.UseAccount(id);
    }
}
