// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Server.Config;

// Config is null whenever there is an error, warnings alone still load - xlinka
public sealed record ConfigLoad(ServerConfig? Config, IReadOnlyList<ConfigProblem> Problems)
{
    public bool Ok => Config != null;

    public IEnumerable<ConfigProblem> Errors => Problems.Where(p => !p.Warning);

    public IEnumerable<ConfigProblem> Warnings => Problems.Where(p => p.Warning);
}
