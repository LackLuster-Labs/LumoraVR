// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Social;

// store voice files by content hash with a shared duration-bearing name for older clients - xlinka
public static class VoiceMessages
{
    public const string Kind = "Voice";
    public const string Extension = ".opus";
    public const double MaxSeconds = 120.0;
    // nothing is kept until the voice goes over this, the silence before the first word is left out -xlinka
    public const float StartThreshold = 0.05f;
    // the end of the last word is still in the chain when the button is let go -xlinka
    public const double TailSeconds = 0.1;

    private const string NamePrefix = "Voice message ";

    public static bool Is(ChatMessageInfo? message) => message?.Item is { } item && Is(item);

    public static bool Is(ChatItemInfo? item) => item != null && string.Equals(item.Kind, Kind, StringComparison.OrdinalIgnoreCase);

    public static string NameFor(double seconds) => NamePrefix + Length(seconds);

    // m:ss to the nearest second, a sound shorter than one still reading as one -xlinka
    public static string Length(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0.0)
            return Format(0);
        return Format(System.Math.Max(1, (int)System.Math.Round(seconds, MidpointRounding.AwayFromZero)));
    }

    // a running count of whole seconds gone by -xlinka
    public static string Elapsed(double seconds) => Format(double.IsFinite(seconds) && seconds > 0.0 ? (int)seconds : 0);

    private static string Format(int whole) => $"{whole / 60}:{whole % 60:00}";

    // the length the name carries, 0 when it carries none -xlinka
    public static double SecondsIn(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return 0.0;
        int space = name.LastIndexOf(' ');
        string tail = space >= 0 ? name[(space + 1)..] : name;
        int colon = tail.IndexOf(':');
        if (colon <= 0 || colon != tail.Length - 3)
            return 0.0;
        if (!int.TryParse(tail.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
            || !int.TryParse(tail.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int rest) || rest >= 60)
            return 0.0;
        return minutes * 60.0 + rest;
    }

    public static bool IsContentHash(string? hash)
    {
        if (hash == null || hash.Length != 64)
            return false;
        foreach (char c in hash)
        {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                return false;
        }
        return true;
    }

    public static string HashOf(ReadOnlySpan<byte> bytes)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
}
