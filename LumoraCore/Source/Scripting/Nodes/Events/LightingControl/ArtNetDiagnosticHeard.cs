// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Text comes from a device, only guaranteed bounded and printable
public readonly record struct ArtNetDiagnosticHeard(string Text, int Priority, int LogicalPort, string From);
