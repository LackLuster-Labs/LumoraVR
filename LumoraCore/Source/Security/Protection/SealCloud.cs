// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Security;

// cache per signed-in client; a new client starts with an empty cache - xlinka
public static class SealCloud
{
    private static readonly object Gate = new();
    private static IProtectionRoutes? _routes;
    private static ProtectionDirectory? _directory;

    public static IProtectionRoutes? Routes => Engine.Current?.CDNClient;

    public static ProtectionDirectory? Directory
    {
        get
        {
            var routes = Routes;
            if (routes == null)
                return null;
            lock (Gate)
            {
                if (!ReferenceEquals(routes, _routes) || _directory == null)
                {
                    _routes = routes;
                    _directory = new ProtectionDirectory(routes);
                }
                return _directory;
            }
        }
    }

    public static string? SignedInAccount
    {
        get
        {
            var client = Engine.Current?.CDNClient;
            return client is { IsAuthenticated: true } && !string.IsNullOrEmpty(client.AccountUserId) ? client.AccountUserId : null;
        }
    }

    public static Task<ApiResponse<SealGrant>> RequestAsync(string itemId)
    {
        var routes = Routes;
        return routes == null
            ? Task.FromResult(ApiResponse<SealGrant>.Fail(System.Net.HttpStatusCode.ServiceUnavailable, "Offline"))
            : routes.RequestSeal(itemId, ProtectionRules.All);
    }
}
