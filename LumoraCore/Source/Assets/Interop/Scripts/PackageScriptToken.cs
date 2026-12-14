// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

// Glued distinguishes >> from two separated closing generic brackets - xlinka
public readonly record struct PackageScriptToken(PackageScriptTokenKind Kind, string Text, int Line, bool Glued)
{
    public bool Is(string symbol) => Kind == PackageScriptTokenKind.Symbol && Text == symbol;

    public bool IsWord(string word) => Kind == PackageScriptTokenKind.Word && Text == word;

    public override string ToString() => Kind == PackageScriptTokenKind.End ? "the end" : $"'{Text}'";
}
