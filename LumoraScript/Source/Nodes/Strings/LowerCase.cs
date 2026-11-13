// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// invariant culture, same on every machine. a char with no lowercase form comes back unchanged -xlinka
[Node("Strings/Lower Case", Description = "Converts text, or a single character, to lowercase using the same rules on every machine.",
    Keywords = "lowercase, small letters")]
[FormerName("CharToLower", Signature = "char")]
public sealed class LowerCase : ValueNode
{
    public static string Run(string? text) => (text ?? string.Empty).ToLowerInvariant();

    public static char Run(char character) => char.ToLowerInvariant(character);
}
