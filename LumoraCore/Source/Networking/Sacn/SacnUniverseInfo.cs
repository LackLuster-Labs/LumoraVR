// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Sacn;

// universe a source claims to carry, unverified. SourceName is untrusted text
public readonly record struct SacnUniverseInfo(int Universe, string SourceName, string SourceId);
