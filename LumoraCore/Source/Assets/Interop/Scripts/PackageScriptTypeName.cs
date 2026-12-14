// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptTypeName
{
    public string Name { get; set; } = string.Empty;
    public List<PackageScriptTypeName> Arguments { get; } = new();
    public int Rank { get; set; }
    public bool Nullable { get; set; }

    public string Last => Name.Contains('.') ? Name[(Name.LastIndexOf('.') + 1)..] : Name;

    public PackageScriptTypeName Element()
    {
        var element = new PackageScriptTypeName { Name = Name, Rank = Rank - 1, Nullable = Nullable };
        element.Arguments.AddRange(Arguments);
        return element;
    }

    public override string ToString()
        => Name + (Arguments.Count > 0 ? "<" + string.Join(",", Arguments.Select(a => a.ToString())) + ">" : "") + string.Concat(Enumerable.Repeat("[]", Rank));
}
