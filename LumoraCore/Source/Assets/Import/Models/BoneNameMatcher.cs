// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Assets;

// a miss collapses to bone 0
// strictest rule first, refuses ambiguity since two candidates would bind the mesh to the wrong joint -xlinka
public sealed class BoneNameMatcher
{
    public enum MatchKind
    {
        None,
        Exact,
        // same after stripping decoration, separators and case, "mixamorig:Left_Arm" -> "leftarm"
        Normalized,
        // one is the other plus trailing characters, the typo case
        Prefix,
    }

    private readonly Dictionary<string, int> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _normalized = new(StringComparer.Ordinal);
    private readonly List<(string Normalized, int Value)> _all = new();

    public void Add(string? name, int value)
    {
        if (string.IsNullOrEmpty(name))
            return;

        _exact.TryAdd(name, value);

        var normalized = Normalize(name);
        if (normalized.Length == 0)
            return;

        if (!_normalized.TryGetValue(normalized, out var bucket))
            _normalized[normalized] = bucket = new List<int>(1);
        bucket.Add(value);
        _all.Add((normalized, value));
    }

    public bool TryResolve(string? name, out int value, out MatchKind kind)
    {
        value = -1;
        kind = MatchKind.None;
        if (string.IsNullOrEmpty(name))
            return false;

        if (_exact.TryGetValue(name, out value))
        {
            kind = MatchKind.Exact;
            return true;
        }

        var normalized = Normalize(name);
        if (normalized.Length == 0)
            return false;

        if (_normalized.TryGetValue(normalized, out var bucket))
        {
            // several joints normalize the same, refuse, don't guess
            if (bucket.Count != 1)
                return false;
            value = bucket[0];
            kind = MatchKind.Normalized;
            return true;
        }

        const int maxExtra = 2;
        int found = -1;
        int matches = 0;
        foreach (var (candidate, candidateValue) in _all)
        {
            bool isPrefix =
                (candidate.Length > normalized.Length
                 && candidate.Length - normalized.Length <= maxExtra
                 && candidate.StartsWith(normalized, StringComparison.Ordinal))
                || (normalized.Length > candidate.Length
                    && normalized.Length - candidate.Length <= maxExtra
                    && normalized.StartsWith(candidate, StringComparison.Ordinal));

            if (!isPrefix)
                continue;

            matches++;
            if (matches > 1)
                return false;
            found = candidateValue;
        }

        if (matches != 1)
            return false;

        value = found;
        kind = MatchKind.Prefix;
        return true;
    }

    // strip up to the last namespace separator, drop a trailing dup suffix like ".001", keep letters and digits
    // lowercased
    // "mixamorig:LeftArm", "Armature|Left Arm" and "left_arm.001" all become "leftarm"
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var span = name.AsSpan().Trim();

        int cut = -1;
        for (int i = span.Length - 1; i >= 0; i--)
        {
            char c = span[i];
            if (c == ':' || c == '|' || c == '/')
            {
                cut = i;
                break;
            }
        }
        if (cut >= 0)
            span = span[(cut + 1)..];

        int dot = span.LastIndexOf('.');
        if (dot > 0 && dot < span.Length - 1)
        {
            bool digits = true;
            for (int i = dot + 1; i < span.Length; i++)
            {
                if (!char.IsDigit(span[i])) { digits = false; break; }
            }
            if (digits)
                span = span[..dot];
        }

        var builder = new StringBuilder(span.Length);
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (char.IsLetterOrDigit(c))
                builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }
}
