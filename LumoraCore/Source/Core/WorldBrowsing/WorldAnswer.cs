// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// one world record or the service's refusal code -xlinka
public sealed record WorldAnswer(PublishedWorldInfo? World, string? Error)
{
    public bool Ok => World != null && Error == null;
}
