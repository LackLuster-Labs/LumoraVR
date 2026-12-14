// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Network/URLs/Unescape URL Text", Description = "Text with its %XX codes read back into the characters they stand for.",
    Keywords = "uri, url decode, urldecode, percent decode")]
public sealed class UnescapeUrlText : ValueNode
{
    public static string Run(string? text) => string.IsNullOrEmpty(text) ? string.Empty : Uri.UnescapeDataString(text);
}
