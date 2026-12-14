// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

// cache by URL and type; valid local:// hashes and derived suffixes ignore the transfer peer
// this key does not establish ownership - xlinka
public readonly struct AssetID : IEquatable<AssetID>
{
    public readonly Uri Url;
    public readonly Type AssetType;
    private readonly string? _content;

    public AssetID(Uri url, Type assetType)
    {
        Url = url;
        AssetType = assetType;
        _content = ContentOf(url);
    }

    // hash plus any derived suffix, null when it isn't a local:// address
    public static string? ContentOf(Uri? url)
    {
        if (url == null)
            return null;
        string s = url.OriginalString;
        if (!s.StartsWith("local://", StringComparison.Ordinal))
            return null;
        int slash = s.IndexOf('/', 8);
        if (slash < 0 || slash + 1 + 64 > s.Length)
            return null;
        int end = s.IndexOf('~', slash + 1);
        int hashLength = (end < 0 ? s.Length : end) - slash - 1;
        if (hashLength != 64)
            return null;
        for (int i = slash + 1; i < slash + 65; i++)
        {
            char c = s[i];
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return null;
        }
        return s.Substring(slash + 1);
    }

    public bool Equals(AssetID other)
    {
        if (AssetType != other.AssetType)
            return false;
        if (_content != null || other._content != null)
            return string.Equals(_content, other._content, StringComparison.Ordinal);
        return Url == other.Url;
    }

    public override bool Equals(object? obj) => obj is AssetID other && Equals(other);
    public override int GetHashCode() => _content != null ? HashCode.Combine(StringComparer.Ordinal.GetHashCode(_content), AssetType) : HashCode.Combine(Url, AssetType);
    public override string ToString() => $"{AssetType.Name}@{Url}";
}
