// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Localization;

namespace Lumora.Core.Networking.Web;

// stored key = bare host for Web, else id@host:port or id@port, plus @world for a per-world scope
// WebAccess.NormalizeHost refuses '@' so a script-named host cant reach another scopes or worlds key
public readonly record struct AccessTarget(AccessScope Scope, string Host, int Port, string WorldId = "")
{
    public const int MaxPort = 65535;

    public static AccessTarget ToHost(AccessScope scope, string host, int port = 0) => new(scope, host, port);

    public static AccessTarget OnLocalPort(AccessScope scope, int port) => new(scope, string.Empty, port);

    public static AccessTarget OnLocalNetwork(AccessScope scope, int port) => new(scope, string.Empty, port);

    public AccessTarget In(AccessWorld world) => this with { WorldId = world.Id };

    // memory only, gone with the world
    public bool IsSessionOnly => WorldId.StartsWith(AccessWorld.SessionPrefix, StringComparison.Ordinal);

    // null when host or port isn't usable, or a per-world scope has no world
    public string? Key
    {
        get
        {
            string? key = BareKey;
            if (key == null || !Scope.PerWorld)
                return key;
            return AccessWorld.IsValidId(WorldId) ? key + "@" + WorldId : null;
        }
    }

    private string? BareKey
    {
        get
        {
            switch (Scope.Shape)
            {
                case AccessTargetShape.Host:
                    return WebAccess.NormalizeHost(Host);
                case AccessTargetShape.HostAndPort:
                    return Port is >= 1 and <= MaxPort && WebAccess.NormalizeHost(Host) is { } host
                        ? $"{Scope.Id}@{host}:{Port.ToString(CultureInfo.InvariantCulture)}"
                        : null;
                default:
                    return Port is >= 1 and <= MaxPort ? $"{Scope.Id}@{Port.ToString(CultureInfo.InvariantCulture)}" : null;
            }
        }
    }

    public string Shown => Scope.Shape switch
    {
        AccessTargetShape.Host => Host,
        AccessTargetShape.HostAndPort => $"{Host}:{Port.ToString(CultureInfo.InvariantCulture)}",
        AccessTargetShape.LocalNetwork => "WebAccess.Target.LocalNetwork".AsLocale("Your local network").Resolve(),
        _ => "WebAccess.Target.LocalPort".AsLocale("Port {0} on this computer", Port).Resolve(),
    };

    internal static bool TryParse(string? key, out AccessTarget target)
    {
        target = default;
        if (string.IsNullOrEmpty(key))
            return false;
        int at = key.IndexOf('@');
        if (at < 0)
        {
            if (WebAccess.NormalizeHost(key) is not { } host)
                return false;
            target = ToHost(AccessScope.Web, host);
            return true;
        }
        if (at == 0 || !AccessScope.TryFind(key.Substring(0, at), out var scope))
            return false;
        string rest = key.Substring(at + 1);
        string world = string.Empty;
        if (scope.PerWorld)
        {
            int last = rest.LastIndexOf('@');
            if (last <= 0)
                return false;
            world = rest.Substring(last + 1);
            rest = rest.Substring(0, last);
        }
        if (scope.Shape is AccessTargetShape.LocalPort or AccessTargetShape.LocalNetwork)
        {
            if (!TryPort(rest, out int port))
                return false;
            target = OnLocalPort(scope, port) with { WorldId = world };
        }
        else
        {
            int colon = rest.LastIndexOf(':');
            if (colon <= 0 || !TryPort(rest.Substring(colon + 1), out int port)
                || WebAccess.NormalizeHost(rest.Substring(0, colon)) is not { } host)
                return false;
            target = ToHost(scope, host, port) with { WorldId = world };
        }
        return target.Key == key;
    }

    private static bool TryPort(string text, out int port)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= MaxPort;
}
