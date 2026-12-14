// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// Parts describes structs split into multiple values and null Loom means static use only - xlinka
public sealed class PackageScriptApiType
{
    public string Name { get; init; } = string.Empty;
    public string Extern { get; init; } = string.Empty;
    public string? Loom { get; init; }
    public string? BaseName { get; init; }
    public PackageScriptApiType? Base { get; set; }
    public IReadOnlyDictionary<string, int>? EnumValues { get; init; }
    public List<(string Name, string Type)>? Parts { get; init; }

    // a part that reads as one of the table's types rather than its Loom type's own, a contact's sender
    public Dictionary<string, string>? PartTypes { get; init; }

    public Dictionary<string, List<PackageScriptApiMember>> Members { get; } = new();

    public string Short => Name.Contains('.') ? Name[(Name.LastIndexOf('.') + 1)..] : Name;

    public string? DisplayName { get; init; }

    public string Display => DisplayName ?? Short;

    // the component the import builds for one of these, as Find Component names it, for a lookup by type
    public string? Component { get; init; }

    public string? ComponentHere
    {
        get
        {
            for (var at = this; at != null; at = at.Base)
            {
                if (at.Component != null)
                    return at.Component;
            }
            return null;
        }
    }

    // held as a handle to something in the world, not a value copied around
    public bool IsObject => Loom is "slot" or "user" or "component" or "audioclip" or "material" or "texture" or "mesh" or null;

    public bool IsA(PackageScriptApiType other)
    {
        for (var at = this; at != null; at = at.Base)
        {
            if (ReferenceEquals(at, other))
                return true;
        }
        return false;
    }

    public override string ToString() => Name;
}
