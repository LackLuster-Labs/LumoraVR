// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptFile
{
    public string Path { get; set; } = string.Empty;
    public List<string> Usings { get; } = new();
    public Dictionary<string, string> Aliases { get; } = new();
    public List<PackageScriptTypeDeclaration> Types { get; } = new();
    public int DroppedLines { get; set; }
}
