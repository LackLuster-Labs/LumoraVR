// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// Text is the word, the number as written, a string unescaped, a signature's inside or a node id without its @
public readonly record struct LoomToken(LoomTokenKind Kind, string Text, LoomSpan Span)
{
    public override string ToString() => Kind == LoomTokenKind.End ? "the end" : $"'{Text}'";
}
