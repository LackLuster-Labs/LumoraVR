// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Scripting;

// bare host or any URL on it to the web access key, host only, lowercased, IDN in punycode
// scheme, port and path ignored. null when the text has no host
internal static class ScriptWebHosts
{
    public static string? KeyOf(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (text.Contains("://", StringComparison.Ordinal))
            return Uri.TryCreate(text, UriKind.Absolute, out var address) ? WebAccess.HostKey(address) : null;
        return Uri.TryCreate("http://" + text, UriKind.Absolute, out var bare) ? WebAccess.HostKey(bare) : null;
    }

    public static string? KeyOf(Uri? url) => url is { IsAbsoluteUri: true } ? WebAccess.HostKey(url) : null;
}
