// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public enum PackageScriptStatementKind : byte
{
    Block,
    Expression,
    Local,
    If,
    While,
    Do,
    For,
    Foreach,
    Switch,
    Break,
    Continue,
    Return,
    Empty,
    Throw,
    Unsupported
}
