// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// Mapping is a LoomSharp expression or statement block
// Reason marks unsupported calls and Dropped marks calls with no runtime effect - xlinka
public sealed class PackageScriptApiMember
{
    public string Signature { get; init; } = string.Empty;
    public PackageScriptApiType Owner { get; init; } = null!;
    public string Name { get; init; } = string.Empty;
    public List<(string Type, bool ByRef)> Parameters { get; } = new();
    public string Return { get; init; } = "SystemVoid";
    public bool IsStatic { get; init; }
    public string? Mapping { get; init; }
    public PackageScriptReason Reason { get; init; }
    public bool Dropped { get; init; }

    // the member as a script names it, Transform.position or Mathf.Clamp
    public string Display => Owner.Display + "." + (Name.StartsWith("get_", System.StringComparison.Ordinal) || Name.StartsWith("set_", System.StringComparison.Ordinal) ? Name[4..] : Name);

    public override string ToString() => Signature;
}
