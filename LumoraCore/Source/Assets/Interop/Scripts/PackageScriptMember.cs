// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptMember
{
    public PackageScriptMemberKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Line { get; set; }
    public PackageScriptTypeName Type { get; set; } = null!;
    public HashSet<string> Modifiers { get; } = new();
    public List<PackageScriptAttribute> Attributes { get; } = new();
    public List<PackageScriptParameter> Parameters { get; } = new();
    public List<string> TypeParameters { get; } = new();
    public PackageScriptStatement? Body { get; set; }
    public PackageScriptExpression? ExpressionBody { get; set; }
    public PackageScriptExpression? Initializer { get; set; }
    public PackageScriptStatement? Getter { get; set; }
    public PackageScriptExpression? GetterExpression { get; set; }
    public PackageScriptStatement? Setter { get; set; }
    public PackageScriptExpression? SetterExpression { get; set; }
    public bool HasGetter { get; set; }
    public bool HasSetter { get; set; }
    public PackageScriptTypeDeclaration? Owner { get; set; }

    public bool Is(string modifier) => Modifiers.Contains(modifier);

    public bool HasAttribute(string name)
    {
        foreach (var attribute in Attributes)
        {
            if (attribute.Name == name || attribute.Name == name + "Attribute" || attribute.Name.EndsWith("." + name, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
