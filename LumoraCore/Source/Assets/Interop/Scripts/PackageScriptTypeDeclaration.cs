// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptTypeDeclaration
{
    public string Kind { get; set; } = "class";
    public string Name { get; set; } = string.Empty;
    public string Namespace { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public int Line { get; set; }
    public HashSet<string> Modifiers { get; } = new();
    public List<PackageScriptAttribute> Attributes { get; } = new();
    public List<PackageScriptTypeName> BaseTypes { get; } = new();
    public List<PackageScriptMember> Members { get; } = new();
    public List<(string Name, PackageScriptExpression? Value)> EnumValues { get; } = new();
    public List<PackageScriptTypeDeclaration> Nested { get; } = new();
    public PackageScriptTypeDeclaration? Outer { get; set; }
    public PackageScriptFile? Source { get; set; }

    public string FullName => (Outer != null ? Outer.FullName + "." : Namespace.Length > 0 ? Namespace + "." : "") + Name;

    public bool Is(string modifier) => Modifiers.Contains(modifier);
}
