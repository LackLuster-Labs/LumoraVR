// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

public sealed class LoomReturnStatement : LoomStatement
{
    public List<LoomArgument> Arguments { get; } = new();
}
