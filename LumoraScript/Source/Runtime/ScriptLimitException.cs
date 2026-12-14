// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// thrown out of a host call so the engine turns it into a trap and the current call ends there
public class ScriptLimitException : Exception
{
    public ScriptLimitException(string message) : base(message)
    {
    }
}

// JSON built past MaxDepth. nodes with a way to report it catch this, otherwise it's the trap above
public sealed class ScriptJsonTooDeepException : ScriptLimitException
{
    public ScriptJsonTooDeepException(string message) : base(message)
    {
    }
}
