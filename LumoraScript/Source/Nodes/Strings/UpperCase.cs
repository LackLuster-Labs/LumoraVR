// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// invariant culture, same on every machine. a char with no uppercase form comes back unchanged -xlinka
[Node("Strings/Upper Case", Description = "Converts text, or a single character, to uppercase using the same rules on every machine.",
    Keywords = "uppercase, capitals")]
[FormerName("CharToUpper", Signature = "char")]
public sealed class UpperCase : ValueNode
{
    public static string Run(string? text) => (text ?? string.Empty).ToUpperInvariant();

    public static char Run(char character) => char.ToUpperInvariant(character);
}
