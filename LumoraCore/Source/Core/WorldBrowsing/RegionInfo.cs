// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

// one relay region with its nearest node, PingMs null until measured -xlinka
public sealed record RegionInfo(string Region, string NodeId, string NodeName, int? PingMs, bool HasRoom);
