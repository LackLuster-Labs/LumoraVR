// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

public enum LoomTokenKind : byte
{
    End,
    Word,
    Number,
    String,

    // <...> straight after a word, its text kept as written, or <"..."> for one with any other characters
    Signature,
    QuotedSignature,

    // @id, a node by its id
    NodeId,
    Directive,
    LeftParen,
    RightParen,
    LeftBrace,
    RightBrace,
    LeftBracket,
    RightBracket,
    Comma,
    Semicolon,
    Colon,
    Dot,
    Equals,
    PlusEquals,
    MinusEquals,
    PlusPlus,
    MinusMinus,
    Arrow,
    Minus,
    Ampersand,

    // || && == != < > <= >= + * / % !, the minus is its own kind since it also starts a number
    Operator
}
