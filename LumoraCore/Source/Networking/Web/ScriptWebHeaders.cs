// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Lumora.Core.Networking.Web;

// script header text, one "Name: value" per line
internal static class ScriptWebHeaders
{
    // a script setting framing or connection headers could desync the connection or smuggle a second request
    // User-Agent fixed so script traffic stays identifiable
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Transfer-Encoding", "Connection", "Keep-Alive", "Upgrade", "TE",
        "Trailer", "Expect", "User-Agent",
    };

    private static readonly HashSet<string> ContentHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content-Type", "Content-Language", "Content-Encoding", "Content-Disposition", "Content-MD5",
        "Content-Range", "Expires", "Last-Modified", "Allow",
    };

    public static bool IsRefused(string name)
        => Refused.Contains(name) || name.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase);

    public static bool IsContentHeader(string name) => ContentHeaders.Contains(name);

    // blank lines, no colon, non-token names, values with control or non-ASCII chars and refused names are skipped,
    // the request doesn't fail
    public static List<KeyValuePair<string, string>> Parse(string? text)
    {
        var headers = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrEmpty(text))
            return headers;

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            int colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            var name = line.Substring(0, colon).Trim();
            var value = line.Substring(colon + 1).Trim(' ', '\t');
            if (!IsToken(name) || !IsValue(value) || IsRefused(name))
                continue;
            headers.Add(new KeyValuePair<string, string>(name, value));
        }
        return headers;
    }

    public static string Format(HttpResponseMessage response, int limit)
    {
        var builder = new StringBuilder();
        Append(builder, response.Headers, limit);
        if (builder.Length <= limit)
            Append(builder, response.Content.Headers, limit);
        if (builder.Length > 0 && builder[builder.Length - 1] == '\n')
            builder.Length--;
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, HttpHeaders headers, int limit)
    {
        foreach (var header in headers.NonValidated)
        {
            foreach (var value in header.Value)
            {
                builder.Append(header.Key).Append(": ").Append(value).Append('\n');
                if (builder.Length > limit)
                    return;
            }
        }
    }

    private static bool IsToken(string name)
    {
        if (name.Length == 0)
            return false;
        foreach (char c in name)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9')
                or '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';
            if (!ok)
                return false;
        }
        return true;
    }

    private static bool IsValue(string value)
    {
        foreach (char c in value)
        {
            if (c != '\t' && (c < 0x20 || c > 0x7E))
                return false;
        }
        return true;
    }
}
