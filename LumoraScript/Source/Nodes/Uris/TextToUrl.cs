// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// only absolute urls that name their scheme, like https://example.com/page
// valid false and null url for partial addresses, bare file paths or non-urls. trimmed first
[Node("Network/URLs/Text To URL", Description = "Reads an absolute URL from text, including its scheme, and reports whether it is valid.",
    Keywords = "uri, parse url, link, string to uri")]
public sealed class TextToUrl : ValueNode
{
    [return: Port("url")]
    public static Uri? Run(string? text, out bool valid)
    {
        valid = false;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        // a bare path parses as a file url on some machines and not others, a named scheme reads the same everywhere
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || !text.StartsWith(url.Scheme + ":", StringComparison.OrdinalIgnoreCase))
            return null;
        valid = true;
        return url;
    }
}
