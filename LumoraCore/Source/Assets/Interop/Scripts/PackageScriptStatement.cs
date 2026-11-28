// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptStatement
{
    public PackageScriptStatementKind Kind { get; set; }
    public int Line { get; set; }
    public PackageScriptExpression? Expression { get; set; }
    public PackageScriptTypeName? Type { get; set; }
    public bool IsConst { get; set; }
    public List<(string Name, PackageScriptExpression? Value)> Declarations { get; } = new();
    public List<PackageScriptStatement> Body { get; } = new();
    public PackageScriptStatement? Then { get; set; }
    public PackageScriptStatement? Else { get; set; }
    public List<PackageScriptStatement> Initializers { get; } = new();
    public List<PackageScriptExpression> Increments { get; } = new();
    public string? Name { get; set; }
    public List<PackageScriptSwitchSection> Sections { get; } = new();
    public string? Unsupported { get; set; }
}
