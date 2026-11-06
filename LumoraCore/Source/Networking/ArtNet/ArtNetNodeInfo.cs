// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// one output port from a search reply. Address is where the reply came from, not what it claims
// Universe -1 = replied but has no output port
public readonly record struct ArtNetNodeInfo(string Address, string Name, int Universe);
