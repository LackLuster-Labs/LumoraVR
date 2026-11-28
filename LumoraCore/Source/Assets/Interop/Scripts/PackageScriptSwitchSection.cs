// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// a null label represents default - xlinka
public sealed class PackageScriptSwitchSection
{
    public List<PackageScriptExpression?> Labels { get; } = new();
    public List<PackageScriptStatement> Statements { get; } = new();
}
