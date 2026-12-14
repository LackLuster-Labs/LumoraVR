// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Shaders;

internal enum HlslTokenKind
{
    Identifier,
    Number,
    String,
    Punct,
}

// hide = macros this token came out of, so a macro never expands inside its own result
internal sealed class HlslToken
{
    public readonly HlslTokenKind Kind;
    public readonly string Text;
    public readonly int Line;
    public readonly bool SpaceBefore;
    public readonly HashSet<string>? Hide;

    public HlslToken(HlslTokenKind kind, string text, int line, bool spaceBefore = false, HashSet<string>? hide = null)
    {
        Kind = kind;
        Text = text;
        Line = line;
        SpaceBefore = spaceBefore;
        Hide = hide;
    }

    public bool Is(string punct) => Kind == HlslTokenKind.Punct && Text == punct;

    public bool IsWord(string word) => Kind == HlslTokenKind.Identifier && Text == word;

    public HlslToken WithHide(HashSet<string>? hide) => new(Kind, Text, Line, SpaceBefore, hide);

    public override string ToString() => Text;
}
