// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

public sealed record ArtNetSearchResult(WebOutcome Outcome, IReadOnlyList<ArtNetNodeInfo> Nodes, string Error)
{
    // full replies, one per bind, for fields the rows don't carry
    public IReadOnlyList<ArtNetFoundNode> Replies { get; init; } = Array.Empty<ArtNetFoundNode>();

    public static ArtNetSearchResult Failed(string error) => new(WebOutcome.Failed, Array.Empty<ArtNetNodeInfo>(), error);

    public static ArtNetSearchResult Denied(string error) => new(WebOutcome.Denied, Array.Empty<ArtNetNodeInfo>(), error);
}
