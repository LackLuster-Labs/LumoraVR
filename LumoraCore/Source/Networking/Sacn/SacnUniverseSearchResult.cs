// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.Sacn;

public sealed record SacnUniverseSearchResult(WebOutcome Outcome, IReadOnlyList<SacnUniverseInfo> Universes, string Error)
{
    public static SacnUniverseSearchResult Failed(string error) => new(WebOutcome.Failed, Array.Empty<SacnUniverseInfo>(), error);

    public static SacnUniverseSearchResult Denied(string error) => new(WebOutcome.Denied, Array.Empty<SacnUniverseInfo>(), error);
}
