// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public enum PackageScriptExpressionKind : byte
{
    Literal,
    Name,
    This,
    Base,
    Member,
    Invoke,
    Index,
    Unary,
    Postfix,
    Binary,
    Assign,
    Conditional,
    Cast,
    New,
    NewArray,
    ArrayInitializer,
    TypeOf,
    NameOf,
    Default,
    Interpolated,
    Is,
    As,
    Lambda,
    Declaration,
    PredefinedType
}
