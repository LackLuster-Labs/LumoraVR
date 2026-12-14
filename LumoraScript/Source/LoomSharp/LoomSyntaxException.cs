// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script.LoomSharp;

// thrown inside the reader and turned into a diagnostic at its edge, never escapes LoomText
internal sealed class LoomSyntaxException : Exception
{
    public LoomSpan Span { get; }

    public LoomSyntaxException(LoomSpan span, string message) : base(message)
    {
        Span = span;
    }

    // before each step down a recursive walk: refuses when this thread is close to the end of its stack
    public static void Room(LoomSpan span)
    {
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new LoomSyntaxException(span, "nested too deep for the stack this runs on");
    }
}
