// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Security.Integrity;

// join identity combines release, component schema and managed-code state and matches across platforms.
// this is self-reported compatibility data, not proof against a modified client - xlinka
public static class BuildIdentity
{
    private const string Label = "lumora-build/1";
    private const string DevRelease = "dev";

    private static readonly object Gate = new();
    private static int _revision = -1;
    private static byte[] _bytes = Array.Empty<byte>();
    private static string _hash = string.Empty;

    public static bool IsRelease => !BuildInfo.Version.StartsWith("0.0.0", StringComparison.Ordinal);

    public static string Release => IsRelease ? BuildInfo.Version : DevRelease;

    // lower hex SHA-256, blocks on the startup check the first time
    public static string Hash
    {
        get
        {
            Refresh();
            lock (Gate) return _hash;
        }
    }

    public static byte[] Bytes
    {
        get
        {
            Refresh();
            lock (Gate) return _bytes;
        }
    }

    public static bool IsModified => GameIntegrity.IsModified;

    // non-blocking, false until the startup check is done
    public static bool TryGetHash(out string hash)
    {
        if (!GameIntegrity.IsReady)
        {
            hash = string.Empty;
            return false;
        }
        hash = Hash;
        return true;
    }

    public static string Short(string? hash)
        => string.IsNullOrEmpty(hash) ? "none" : hash.Length > 12 ? hash.Substring(0, 12) : hash;

    public static bool Matches(string? other)
        => !string.IsNullOrEmpty(other) && string.Equals(other, Hash, StringComparison.OrdinalIgnoreCase);

    private static void Refresh()
    {
        GameIntegrity.WaitReady();
        int revision = GameIntegrity.Revision;
        lock (Gate)
        {
            if (revision == _revision)
                return;
        }

        string verdict = GameIntegrity.Verdict;
        string text = $"{Label}\n{Release}\n{Convert.ToHexString(ProtocolCompatibility.BaseHash)}\n{verdict}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        lock (Gate)
        {
            _bytes = bytes;
            _hash = Convert.ToHexString(bytes).ToLowerInvariant();
            _revision = revision;
        }
    }
}
