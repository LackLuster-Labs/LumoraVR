// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

public sealed record LoomDiagnostic(LoomSpan Span, string Message, bool IsError = true)
{
    public override string ToString() => $"{Span}: {Message}";
}
