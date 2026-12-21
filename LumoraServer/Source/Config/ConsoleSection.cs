// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Server.Logging;

namespace Lumora.Server.Config;

// mode auto = prompt on a terminal, plain when anything is redirected or there is no terminal - xlinka
public sealed record ConsoleSection(string Mode, ServerLogLevel Level, bool Colour, IReadOnlyDictionary<string, ServerLogLevel> Levels)
{
    public static readonly ConsoleSection Default = new("auto", ServerLogLevel.Info, true, new Dictionary<string, ServerLogLevel>());
}
